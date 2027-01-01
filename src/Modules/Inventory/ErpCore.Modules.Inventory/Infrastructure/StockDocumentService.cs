using ErpCore.Infrastructure.Authorization;
using ErpCore.Infrastructure.Idempotency;
using ErpCore.Infrastructure.Tenancy;
using ErpCore.Modules.Catalog.Contracts;
using ErpCore.Modules.Identity.Contracts;
using ErpCore.Modules.Inventory.Application;
using ErpCore.Modules.Inventory.Contracts;
using ErpCore.Modules.Inventory.Domain;
using ErpCore.Modules.Ledger.Contracts;
using ErpCore.Modules.Parties.Contracts;
using ErpCore.Modules.Payments.Contracts;
using ErpCore.Modules.Sales.Contracts;
using ErpCore.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Wolverine.EntityFrameworkCore;

namespace ErpCore.Modules.Inventory.Infrastructure;

/// <summary>
/// Posts a receipt, issue, transfer or opening stock as a document: the header, the movements, the number, the events and the answer to a keyed request
/// commit together or not at all. Only an opening file (<see cref="OpeningStockImportService"/>) writes headers beside it; the stock itself is posted by <see cref="StockPostingService"/> on
/// this service's transaction.
///
/// Once the number is taken nothing is caught and carried on with: any fault leaves the method, and disposing the transaction gives the
/// number back with everything else.
///
/// The reads take the lines of a document from its movements.
/// </summary>
internal sealed partial class StockDocumentService(
    InventoryDbContext db,
    StockPostingService stock,
    ITenantContext tenant,
    ITenantProfileQuery profiles,
    IClosingDateLock closingDate,
    IOpeningStockReadiness ledger,
    IClock clock,
    IEmployeeDirectory employees,
    IPartyQuery parties,
    IDbContextOutbox<InventoryDbContext> outbox,
    IIdempotencyRecorder idempotency,
    IDataScope dataScope,
    IProductCharacteristics characteristics,
    ISalesOrderNumbers salesOrders,
    ISupplierDebtQuery supplierDebts,
    ILedgerBalanceQuery ledgerBalances,
    IProductQuery products) : IStockDocumentService
{
    public Task<Result<StockDocumentView>> PostAsync(
        StockPosting posting, Guid? employeeId, IReadOnlyList<string?>? typed, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(posting);
        return PostDatedAsync(posting, employeeId, asOf: null, typed, cancellationToken);
    }

    public async Task<Result<StockDocumentView>> PostOpeningAsync(
        StockPosting posting,
        DateOnly? asOf,
        Guid? employeeId,
        IReadOnlyList<string?>? typed,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(posting);

        var date = await OpeningStockRules.CheckAsync(asOf, profiles, ledger, clock, cancellationToken);
        return date.IsSuccess
            ? await PostDatedAsync(posting, employeeId, date.Value, typed, cancellationToken)
            : Result.Failure<StockDocumentView>(date.Error!);
    }

    private async Task<Result<StockDocumentView>> PostDatedAsync(
        StockPosting posting,
        Guid? employeeId,
        DateOnly? asOf,
        IReadOnlyList<string?>? typed,
        CancellationToken cancellationToken,
        (Guid Id, int Version)? draft = null)
    {
        // Asked first: the goods move out of, or into, a location of the member's own; a transfer may go to any other (decision 4).
        var scope = await dataScope.GetAsync(cancellationToken);
        if (!scope.Allows(posting.WarehouseId))
        {
            return Result.Failure<StockDocumentView>(InventoryScope.OutOfScope);
        }

        // Decision 94: a member limited to shops writes a goods receipt on today's date only. Asked before anything is saved.
        if (posting.DocumentDate is { } chosen && scope.IsRestricted
            && await profiles.GetCurrentAsync(cancellationToken) is { } company
            && scope.DateRefusal(
                chosen, CompanyTime.Today(clock.UtcNow, company.TimeZone), "inventory.date_not_today", "/documentDate") is { } backDated)
        {
            return Result.Failure<StockDocumentView>(backDated);
        }

        var supplier = await SupplierNameAsync(posting, cancellationToken);
        if (supplier.IsFailure)
        {
            return Result.Failure<StockDocumentView>(supplier.Error!);
        }

        // The employee is settled before the transaction: the own record is saved on Identity's connection, and a refusal leaves no number taken.
        var employee = await EmployeeStamp.ResolveAsync(employees, employeeId, cancellationToken);
        if (employee.IsFailure)
        {
            return Result.Failure<StockDocumentView>(employee.Error!);
        }

        // Last before the transaction: a new value is saved on Catalog's connection.
        var named = await NameValuesAsync(posting, typed, cancellationToken);
        if (named.IsFailure)
        {
            return Result.Failure<StockDocumentView>(named.Error!);
        }

        posting = named.Value;
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        try
        {
            StockDocument? saved = null;
            if (draft is { } from)
            {
                // The company row first, as in every posting, then the draft's: a second press waits here and then reads that it is posted.
                await closingDate.LockAsync(transaction.GetDbTransaction(), cancellationToken);
                var locked = await LockDraftAsync(from.Id, from.Version, cancellationToken);
                if (locked.IsFailure)
                {
                    db.ChangeTracker.Clear();
                    return Result.Failure<StockDocumentView>(locked.Error!);
                }

                saved = locked.Value;
            }

            var id = saved?.Id ?? StockDocumentId.New();
            var posted = await stock.PostDocumentAsync(
                posting,
                id,
                StockDocumentSeries.Of(posting.Kind),
                asOf,
                transaction.GetDbTransaction(),
                cancellationToken);
            if (posted.IsFailure)
            {
                db.ChangeTracker.Clear();
                return Result.Failure<StockDocumentView>(posted.Error!);
            }

            var (result, number, documentDate, postedAt, onTheWay) = posted.Value;
            var view = new StockDocumentView(
                result,
                number ?? throw new InvalidOperationException("A stock document is posted with a number."),
                documentDate,
                "posted",
                Warnings(posting.Kind, result.Movements),
                employee.Value.Id,
                employee.Value.Name);

            if (saved is null)
            {
                // The posting refused a request without a company, so there is one here.
                db.Documents.Add(StockDocument.CreatePosted(
                    id,
                    tenant.Current!.Value,
                    posting.Kind,
                    view.Number,
                    documentDate,
                    new WarehouseId(posting.WarehouseId),
                    posting.Kind == StockMovementKinds.Transfer ? new WarehouseId(posting.TargetWarehouseId!.Value) : null,
                    tenant.UserId,
                    postedAt,
                    employee.Value.Id,
                    employee.Value.Name,
                    posting.SupplierId,
                    supplier.Value,
                    posting.SupplierDocumentNumber,
                    posting.Comment,
                    onTheWay));
            }
            else
            {
                // The movements are the lines of a posted document.
                saved.Post(
                    view.Number, documentDate, tenant.UserId, postedAt, employee.Value.Id, employee.Value.Name, supplier.Value, onTheWay);
                db.DraftLines.RemoveRange(await db.DraftLines.Where(line => line.DocumentId == id).ToListAsync(cancellationToken));
            }

            foreach (var stockMoved in result.Events)
            {
                await outbox.PublishAsync(stockMoved);
            }

            await idempotency.RecordAsync(db, view);

            // The flush saves the header and the key and commits this transaction.
            await outbox.SaveChangesAndFlushMessagesAsync(cancellationToken);
            return Result.Success(view);
        }
        catch
        {
            // GH #38: a fault rolls the transaction back, so nothing this attempt tracked may stay for the next posting on the scope.
            db.ChangeTracker.Clear();
            throw;
        }
    }

    /// <summary>
    /// The posting with every typed value turned into its id (plan 58, part B): found, or added to the product's list. Only goods
    /// that come in name a value by its text, and only of a product that tracks a characteristic, in a company that has switched them
    /// on. A posting with no typed text asks nothing.
    /// </summary>
    private async Task<Result<StockPosting>> NameValuesAsync(
        StockPosting posting,
        IReadOnlyList<string?>? typed,
        CancellationToken cancellationToken)
    {
        var texts = posting.Lines.Index()
            .Select(line => (line.Index, Line: line.Item, Text: typed?.ElementAtOrDefault(line.Index)))
            .Where(line => line.Text is not null)
            .ToList();
        if (texts.Count == 0)
        {
            return Result.Success(posting);
        }

        static Result<StockPosting> Refused(string code, string message, int index) =>
            Result.Failure<StockPosting>(
                new Error(code, message, new Dictionary<string, IReadOnlyList<string>> { [$"/lines/{index}/characteristic"] = [message] }));

        var first = texts[0].Index;
        if (posting.Kind is not (StockMovementKinds.Receipt or StockMovementKinds.Opening))
        {
            return Refused("inventory.posting_invalid", "Only goods that come in take a new value; name one that is in stock.", first);
        }

        if (texts.Find(line => line.Line.CharacteristicId is not null) is { Text: not null } both)
        {
            return Refused("inventory.posting_invalid", "Name the value by its id or by its text, not by both.", both.Index);
        }

        if (!await db.Settings.AnyAsync(settings => settings.UseCharacteristics, cancellationToken))
        {
            return Refused("inventory.characteristics_off", "Characteristics are not switched on for this company.", first);
        }

        var tracked = await characteristics.TrackedAsync([.. texts.Select(line => line.Line.ProductId)], cancellationToken);
        var lines = posting.Lines.ToList();
        foreach (var (index, line, text) in texts)
        {
            if (!tracked.Contains(line.ProductId))
            {
                return Refused("inventory.characteristic_not_tracked", "This product does not track a characteristic.", index);
            }

            var found = await characteristics.FindOrCreateAsync(line.ProductId, text, cancellationToken);
            if (found.IsFailure)
            {
                return Refused(found.Error!.Code, found.Error.Message, index);
            }

            lines[index] = line with { CharacteristicId = found.Value };
        }

        return Result.Success(posting with { Lines = lines });
    }

    /// <summary>
    /// The name of the receipt's supplier, copied onto the document, or why it cannot be there; no name without a supplier. Another company's party reads as unknown. A supplier sent with any other kind is
    /// refused by the posting itself.
    /// </summary>
    private async Task<Result<string?>> SupplierNameAsync(StockPosting posting, CancellationToken cancellationToken)
    {
        if (posting.Kind != StockMovementKinds.Receipt || posting.SupplierId is not { } supplierId)
        {
            return Result.Success<string?>(null);
        }

        return await parties.GetAsync(supplierId, cancellationToken) switch
        {
            null => SupplierRefused("inventory.supplier_unknown", "No supplier has that id."),
            { IsSupplier: false } => SupplierRefused("inventory.not_a_supplier", "This contact is not marked as a supplier."),
            { IsActive: false } => SupplierRefused("inventory.supplier_inactive", "This supplier is not active."),
            { Name: var name } => Result.Success<string?>(name),
        };
    }

    private static Result<string?> SupplierRefused(string code, string message) =>
        Result.Failure<string?>(new Error(code, message, new Dictionary<string, IReadOnlyList<string>> { ["/supplierId"] = [message] }));

    public async Task<Result<StockDocumentDetail>> CancelOpeningAsync(Guid id, Guid? employeeId, CancellationToken cancellationToken)
    {
        // The employee is settled before the transaction, as in a posting: the own record is saved on Identity's connection.
        var employee = await EmployeeStamp.ResolveAsync(employees, employeeId, cancellationToken);
        if (employee.IsFailure)
        {
            return Result.Failure<StockDocumentDetail>(employee.Error!);
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        try
        {
            // The company row first: a closing waits for this cancel, or this cancel sees its date.
            var closing = await closingDate.LockAsync(transaction.GetDbTransaction(), cancellationToken);

            // Then the header's row: a second cancel of this document waits here and then reads what the first one wrote.
            var document = await db.Documents
                .FromSql($"SELECT * FROM inventory.stock_documents WHERE id = {id} FOR UPDATE")
                .SingleOrDefaultAsync(cancellationToken);
            if (document is null)
            {
                return NotFound();
            }

            if (document.Kind != StockMovementKinds.Opening)
            {
                return Result.Failure<StockDocumentDetail>(new Error(
                    "inventory.cancel_not_opening",
                    "Only an opening stock document is cancelled here."));
            }

            if (document.CancelledAt is not null)
            {
                return Result.Failure<StockDocumentDetail>(new Error(
                    "inventory.cancel_already_cancelled",
                    $"{document.Number} of {document.DocumentDate:yyyy-MM-dd} is already cancelled; there is nothing to do."));
            }

            var reversed = await stock.ReverseOpeningAsync(document, closing, cancellationToken);
            if (reversed.IsFailure)
            {
                db.ChangeTracker.Clear();
                return Result.Failure<StockDocumentDetail>(reversed.Error!);
            }

            // The reversal refused a request without a user, so there is one here.
            document.Cancel(tenant.UserId!.Value, clock.UtcNow, reversed.Value.DocumentId, employee.Value.Id, employee.Value.Name);

            foreach (var stockMoved in reversed.Value.Events)
            {
                await outbox.PublishAsync(stockMoved);
            }

            var detail = await DetailAsync(document, await MovementsOfAsync(document, cancellationToken), reversed.Value.Movements, cancellationToken);
            await idempotency.RecordAsync(db, detail);

            // The flush saves the movements, the balances, the header and the key and commits this transaction.
            await outbox.SaveChangesAndFlushMessagesAsync(cancellationToken);
            return Result.Success(detail);
        }
        catch
        {
            // GH #38: a fault rolls the transaction back, so nothing this attempt tracked may stay on the scope.
            db.ChangeTracker.Clear();
            throw;
        }
    }

    public async Task<Result<StockDocumentDetail>> CancelReceiptAsync(Guid id, string? reason, CancellationToken cancellationToken)
    {
        var text = reason?.Trim();
        if (string.IsNullOrEmpty(text) || text.Length > 500)
        {
            return Invalid<StockDocumentDetail>("reason", "Give the reason, 1 to 500 characters.");
        }

        if (StockText.HasHidden(text))
        {
            return Invalid<StockDocumentDetail>("reason", "The reason cannot hold control or invisible characters.");
        }

        var employee = await EmployeeStamp.ResolveAsync(employees, null, cancellationToken);
        if (employee.IsFailure)
        {
            return Result.Failure<StockDocumentDetail>(employee.Error!);
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        try
        {
            // The company row first, as the opening cancel takes it (the Auditor's note N4): a closing waits for this cancel, or this
            // cancel sees its date.
            var closing = await closingDate.LockAsync(transaction.GetDbTransaction(), cancellationToken);

            // Then the header's row: a second cancel of this receipt waits here and then reads what the first one wrote.
            var document = await db.Documents
                .FromSql($"SELECT * FROM inventory.stock_documents WHERE id = {id} FOR UPDATE")
                .SingleOrDefaultAsync(cancellationToken);
            if (document is null || !(await dataScope.GetAsync(cancellationToken)).Sees(document))
            {
                return NotFound();
            }

            if (document.Kind != StockMovementKinds.Receipt || document.Status != StockDocumentStatus.Posted)
            {
                return Result.Failure<StockDocumentDetail>(new Error(
                    "inventory.cancel_not_receipt",
                    "Only a posted goods receipt is cancelled here."));
            }

            if (document.CancelledAt is not null)
            {
                return Result.Failure<StockDocumentDetail>(new Error(
                    "inventory.cancel_already_cancelled",
                    $"{document.Number} of {document.DocumentDate:yyyy-MM-dd} is already cancelled; there is nothing to do."));
            }

            var reversed = await stock.ReverseReceiptAsync(document, closing, supplierDebts, ledgerBalances, cancellationToken);
            if (reversed.IsFailure)
            {
                db.ChangeTracker.Clear();
                return Result.Failure<StockDocumentDetail>(reversed.Error!);
            }

            // The reversal refused a request without a user, so there is one here.
            document.CancelReceipt(tenant.UserId!.Value, clock.UtcNow, reversed.Value.DocumentId, employee.Value.Id, employee.Value.Name, text);

            foreach (var stockMoved in reversed.Value.Events)
            {
                await outbox.PublishAsync(stockMoved);
            }

            var detail = await DetailAsync(document, await MovementsOfAsync(document, cancellationToken), reversed.Value.Movements, cancellationToken);
            await idempotency.RecordAsync(db, detail);

            // The flush saves the movements, the balances, the header and the key and commits this transaction.
            await outbox.SaveChangesAndFlushMessagesAsync(cancellationToken);
            return Result.Success(detail);
        }
        catch
        {
            db.ChangeTracker.Clear();
            throw;
        }
    }

    public Task<Result<StockDocumentDetail>> ReceiveAsync(
        Guid id,
        TransferReceiptInput input,
        Guid? employeeId,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(input);

        // The target receives (decision 124): the source's member reads the transfer and takes nothing into the other location.
        return ActOnTransferAsync(
            id,
            employeeId,
            document => document.TargetWarehouseId?.Value,
            (document, employee, closing) => stock.ReceiveTransferAsync(document, input, employee, closing, cancellationToken),
            cancellationToken);
    }

    public Task<Result<StockDocumentDetail>> ConfirmReturnAsync(
        Guid id,
        TransferReturnInput input,
        Guid? employeeId,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(input);
        return ActOnTransferAsync(
            id,
            employeeId,
            Source,
            (document, employee, closing) => stock.ConfirmTransferReturnAsync(document, input, employee, closing, cancellationToken),
            cancellationToken);
    }

    public Task<Result<StockDocumentDetail>> ReturnUnarrivedAsync(
        Guid id,
        TransferReturnInput input,
        Guid? employeeId,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(input);
        return ActOnTransferAsync(
            id,
            employeeId,
            Source,
            (document, employee, closing) => stock.ReturnUnarrivedTransferAsync(document, input, employee, closing, cancellationToken),
            cancellationToken);
    }

    public Task<Result<StockDocumentDetail>> WriteOffAsync(
        Guid id,
        TransferWriteOffInput input,
        Guid? employeeId,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(input);
        return ActOnTransferAsync(
            id,
            employeeId,
            Source,
            (document, employee, closing) => stock.WriteOffTransferAsync(document, input, employee, closing, cancellationToken),
            cancellationToken);
    }

    /// <summary>The sending warehouse acts on what goes back, on what never arrived and on what is written off.</summary>
    private static Guid? Source(StockDocument document) => document.WarehouseId.Value;

    /// <summary>
    /// One action on a transfer that is on the way, in one transaction: the company's closing date, then the document's header row,
    /// so a second action on the same transfer waits and then reads what the first one wrote. <paramref name="actsAt"/> names the
    /// warehouse of the document whose member may do it.
    /// </summary>
    private async Task<Result<StockDocumentDetail>> ActOnTransferAsync(
        Guid id,
        Guid? employeeId,
        Func<StockDocument, Guid?> actsAt,
        Func<StockDocument, EmployeeSummary, LockedClosingDate, Task<Result<IReadOnlyList<StockMoved>>>> act,
        CancellationToken cancellationToken)
    {
        var scope = await dataScope.GetAsync(cancellationToken);

        // The employee is settled before the transaction, as in a posting: the own record is saved on Identity's connection.
        var employee = await EmployeeStamp.ResolveAsync(employees, employeeId, cancellationToken);
        if (employee.IsFailure)
        {
            return Result.Failure<StockDocumentDetail>(employee.Error!);
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        try
        {
            // The company row first: a closing waits for this action, or this action sees its date.
            var closing = await closingDate.LockAsync(transaction.GetDbTransaction(), cancellationToken);

            var document = await db.Documents
                .FromSql($"SELECT * FROM inventory.stock_documents WHERE id = {id} FOR UPDATE")
                .SingleOrDefaultAsync(cancellationToken);
            if (document is null || !scope.Sees(document))
            {
                return NotFound();
            }

            if (actsAt(document) is { } warehouse && !scope.Allows(warehouse))
            {
                return Result.Failure<StockDocumentDetail>(InventoryScope.OutOfScope);
            }

            if (document.TransitState is not { } state)
            {
                return Result.Failure<StockDocumentDetail>(new Error(
                    "inventory.transfer_not_on_the_way",
                    "Only a transfer that is sent and received in two steps has goods on the way."));
            }

            if (state != StockTransitStates.Open)
            {
                return Result.Failure<StockDocumentDetail>(new Error(
                    "inventory.transfer_closed",
                    $"Transfer {document.Number} of {document.DocumentDate:yyyy-MM-dd}: nothing of it is on the way any more; open it to see what was recorded."));
            }

            var acted = await act(document, employee.Value, closing);
            if (acted.IsFailure)
            {
                db.ChangeTracker.Clear();
                return Result.Failure<StockDocumentDetail>(acted.Error!);
            }

            foreach (var stockMoved in acted.Value)
            {
                await outbox.PublishAsync(stockMoved);
            }

            var detail = await DetailAsync(document, await MovementsOfAsync(document, cancellationToken), [], cancellationToken);
            await idempotency.RecordAsync(db, detail);

            // The flush saves the key and commits this transaction.
            await outbox.SaveChangesAndFlushMessagesAsync(cancellationToken);
            return Result.Success(detail);
        }
        catch
        {
            // GH #38: a fault rolls the transaction back, so nothing this attempt tracked may stay on the scope.
            db.ChangeTracker.Clear();
            throw;
        }
    }

    public async Task<Result<StockDocumentList>> ListAsync(StockDocumentFilter filter, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(filter);
        if (filter.Kind is { } unknown && !StockDocumentKinds.All.Contains(unknown, StringComparer.Ordinal))
        {
            return Invalid<StockDocumentList>("kind", "kind is receipt, issue, transfer, opening or legacy.");
        }

        if (filter.From is { } start && filter.To is { } end && end < start)
        {
            return Invalid<StockDocumentList>("to", "to is before from.");
        }

        // Filtered before the filters, the cursor and the page, so nothing of another location is counted or pointed at.
        var visible = db.Documents.AsNoTracking().Seen(await dataScope.GetAsync(cancellationToken));
        var query = visible;
        if (filter.Kind is { } kind)
        {
            query = query.Where(document => document.Kind == kind);
        }

        if (filter.WarehouseId is { } warehouse)
        {
            var warehouseId = new WarehouseId(warehouse);
            query = query.Where(document => document.WarehouseId == warehouseId || document.TargetWarehouseId == warehouseId);
        }

        if (filter.OnTheWay)
        {
            query = query.Where(document => document.TransitState == StockTransitStates.Open);
        }

        if (filter.From is { } from)
        {
            query = query.Where(document => document.DocumentDate >= from);
        }

        if (filter.To is { } to)
        {
            query = query.Where(document => document.DocumentDate <= to);
        }

        if (filter.Cursor is { } cursor)
        {
            var before = new StockDocumentId(cursor);
            var date = await visible
                .Where(document => document.Id == before)
                .Select(document => (DateOnly?)document.DocumentDate)
                .SingleOrDefaultAsync(cancellationToken);
            if (date is not { } day)
            {
                return Invalid<StockDocumentList>("cursor", "cursor is the nextCursor of an earlier page.");
            }

            query = query.Where(document =>
                document.DocumentDate < day || (document.DocumentDate == day && document.Id < before));
        }

        // The ids are version-7 GUIDs, so within one day the later document comes first; one posted from a draft keeps the draft's id and
        // stands where it was first saved. One row more tells whether a page follows.
        var take = Math.Clamp(filter.Limit ?? StockDocumentFilter.PageDefault, 1, StockDocumentFilter.PageMax);
        var found = await query
            .OrderByDescending(document => document.DocumentDate)
            .ThenByDescending(document => document.Id)
            .Take(take + 1)
            .ToListAsync(cancellationToken);
        var page = found.Take(take).ToList();

        var ids = page.Select(document => document.Id.Value).ToList();
        var totals = await db.Movements.AsNoTracking()
            .Where(movement => ids.Contains(movement.DocumentId))
            .GroupBy(movement => movement.DocumentId)
            .Select(group => new
            {
                group.Key,
                All = group.Count(),
                Cost = group.Sum(movement => movement.TotalCost),
                // A transfer's lines: a later write-off takes goods out under the same document, as an issue.
                Sent = group.Count(movement => movement.Kind == StockMovementKinds.Transfer && movement.Quantity < 0m),
                ZeroUnitCost = group.Count(movement => movement.UnitCost == 0m),
                ZeroOutgoing = group.Count(movement => movement.Kind != StockMovementKinds.Transfer && movement.Quantity < 0m && movement.TotalCost == 0m),
                ZeroSent = group.Count(movement => movement.Kind == StockMovementKinds.Transfer && movement.Quantity < 0m && movement.TotalCost == 0m),
            })
            .ToDictionaryAsync(total => total.Key, cancellationToken);

        var transit = await TransitOfAsync(page, cancellationToken);
        var currency = page.Exists(document => document.Kind == StockMovementKinds.Receipt)
            ? (await profiles.GetCurrentAsync(cancellationToken))?.BaseCurrency ?? new Currency("XXX")
            : default;
        var rows = page.Select(document =>
        {
            var total = totals.GetValueOrDefault(document.Id.Value);
            return new StockDocumentRow(
                Header(document),
                (document.Kind == StockMovementKinds.Transfer ? total?.Sent : total?.All) ?? 0,
                (document.Kind switch
                {
                    StockMovementKinds.Receipt or StockMovementKinds.Opening => total?.ZeroUnitCost,
                    StockMovementKinds.Transfer => total?.ZeroSent,
                    _ => total?.ZeroOutgoing,
                }) > 0,
                transit.GetValueOrDefault(document.Id.Value),
                document.Kind == StockMovementKinds.Receipt ? new Money(total?.Cost ?? 0m, currency) : null);
        }).ToList();
        return Result.Success(new StockDocumentList(rows, found.Count > take ? page[^1].Id.Value : null));
    }

    /// <summary>The progress of the page's transfers sent in two steps, by document id.</summary>
    private async Task<Dictionary<Guid, StockTransitProgress>> TransitOfAsync(
        IReadOnlyList<StockDocument> page, CancellationToken cancellationToken)
    {
        var documents = page.Where(document => document.TransitState is not null).Select(document => document.Id).ToList();
        if (documents.Count == 0)
        {
            return [];
        }

        var ids = documents.ConvertAll(document => document.Value);
        var sent = await db.Movements.AsNoTracking()
            .Where(movement => ids.Contains(movement.DocumentId)
                && movement.Kind == StockMovementKinds.Transfer && movement.Quantity < 0m)
            .OrderBy(movement => movement.LineNo)
            .Select(movement => new { movement.Id, movement.DocumentId, movement.ProductId, movement.Quantity })
            .ToListAsync(cancellationToken);
        var receipts = await db.TransferReceipts.AsNoTracking()
            .Where(receipt => documents.Contains(receipt.DocumentId))
            .Select(receipt => new { receipt.Id, receipt.DocumentId, receipt.Kind })
            .ToListAsync(cancellationToken);
        var receiptIds = receipts.ConvertAll(receipt => receipt.Id);
        var rows = await db.TransferReceiptLines.AsNoTracking()
            .Where(row => receiptIds.Contains(row.ReceiptId))
            .Select(row => new { row.ReceiptId, row.SentMovementId, row.Outcome, row.Quantity })
            .ToListAsync(cancellationToken);

        var documentOf = receipts.ToDictionary(receipt => receipt.Id, receipt => receipt.DocumentId.Value);
        var received = receipts.Where(receipt => receipt.Kind == TransferReceiptKinds.Received)
            .Select(receipt => receipt.DocumentId.Value)
            .ToHashSet();
        // Extra goods and damaged goods taken in leave nothing to decide, so they are not a difference.
        var differed = rows
            .Where(row => row.Outcome is not (TransferOutcomes.Good or TransferOutcomes.DamagedIn or TransferOutcomes.Extra))
            .Select(row => documentOf[row.ReceiptId])
            .ToHashSet();
        var done = rows
            .Where(row => row.SentMovementId is not null)
            .ToLookup(row => row.SentMovementId!.Value, row => (row.Outcome, row.Quantity));

        var open = sent.ToLookup(
            movement => movement.DocumentId,
            movement =>
            {
                var progress = SentLineProgress.Of(done[movement.Id]);
                return new StockOpenLine(movement.ProductId, -movement.Quantity - progress.Closed, progress.GoingBack);
            });
        return ids.ToDictionary(
            id => id,
            id => new StockTransitProgress(
                received.Contains(id), differed.Contains(id), [.. open[id].Where(line => line.Quantity > 0m)]));
    }

    public async Task<Result<StockDocumentDetail>> GetAsync(Guid id, CancellationToken cancellationToken)
    {
        var documentId = new StockDocumentId(id);
        var scope = await dataScope.GetAsync(cancellationToken);
        var document = await db.Documents.AsNoTracking().Seen(scope).SingleOrDefaultAsync(row => row.Id == documentId, cancellationToken);
        if (document is null)
        {
            return NotFound();
        }

        IReadOnlyList<StockMovementDto> reversal = [];
        if (document.ReversalDocumentId is { } reversalId)
        {
            // The reversal has no header of its own: the document that was cancelled shows its movements.
            var written = await db.Movements.AsNoTracking()
                .Where(movement => movement.DocumentId == reversalId)
                .OrderBy(movement => movement.LineNo)
                .ToListAsync(cancellationToken);
            var currency = (await profiles.GetCurrentAsync(cancellationToken))?.BaseCurrency ?? new Currency("XXX");
            reversal = [.. written.Select(movement => StockPostingService.View(movement, currency))];
        }

        return Result.Success(await DetailAsync(document, await MovementsOfAsync(document, cancellationToken), reversal, cancellationToken));
    }

    /// <summary>The movements a document's lines are read from, one per line.</summary>
    private async Task<List<StockMovement>> MovementsOfAsync(StockDocument document, CancellationToken cancellationToken)
    {
        var id = document.Id.Value;
        var movements = db.Movements.AsNoTracking().Where(movement => movement.DocumentId == id);
        if (document.Kind == StockMovementKinds.Transfer)
        {
            // The incoming side repeats the product, the quantity and the cost; a later action on a transfer is not a line either.
            movements = movements.Where(movement => movement.Kind == StockMovementKinds.Transfer && movement.Quantity < 0m);
        }

        return await movements.OrderBy(movement => movement.LineNo).ToListAsync(cancellationToken);
    }

    private async Task<StockDocumentDetail> DetailAsync(
        StockDocument document,
        IReadOnlyList<StockMovement> movements,
        IReadOnlyList<StockMovementDto> reversal,
        CancellationToken cancellationToken)
    {
        var currency = (await profiles.GetCurrentAsync(cancellationToken))?.BaseCurrency ?? new Currency("XXX");
        var sign = document.Kind is StockMovementKinds.Issue or StockMovementKinds.Transfer ? -1m : 1m;

        List<StockTransferReceipt> receipts = [];
        List<StockTransferReceiptLine> rows = [];
        if (document.TransitState is not null)
        {
            var id = document.Id;
            receipts = await db.TransferReceipts.AsNoTracking()
                .Where(receipt => receipt.DocumentId == id)
                .OrderBy(receipt => receipt.RecordedAt)
                .ThenBy(receipt => receipt.Id)
                .ToListAsync(cancellationToken);
            var receiptIds = receipts.Select(receipt => receipt.Id).ToList();
            rows = await db.TransferReceiptLines.AsNoTracking()
                .Where(row => receiptIds.Contains(row.ReceiptId))
                .ToListAsync(cancellationToken);
        }

        var lineNumbers = movements.Select((movement, index) => (movement.Id, LineNo: index + 1))
            .ToDictionary(line => line.Id, line => line.LineNo);
        var done = rows
            .Where(row => row.SentMovementId is not null)
            .ToLookup(row => row.SentMovementId!.Value, row => (row.Outcome, row.Quantity));

        StockDocumentLineView Line(StockMovement movement, int index)
        {
            var view = new StockDocumentLineView(
                index + 1,
                movement.ProductId,
                sign * movement.Quantity,
                movement.UnitCost,
                new Money(sign * movement.TotalCost, currency),
                movement.StateId?.Value,
                CharacteristicId: movement.CharacteristicId);
            if (document.TransitState is null)
            {
                return view;
            }

            var progress = SentLineProgress.Of(done[movement.Id]);
            return view with { Open = view.Quantity - progress.Closed, GoingBack = progress.GoingBack };
        }

        // As the lines of the document, then the wrong items; the outcomes of a line in the order they are listed.
        IReadOnlyList<StockTransferReceiptLineView> Of(StockTransferReceiptId receiptId) =>
        [
            .. rows.Where(row => row.ReceiptId == receiptId)
                .Select(row => new StockTransferReceiptLineView(
                    row.SentMovementId is { } movement ? lineNumbers[movement] : null,
                    row.ProductId,
                    row.Outcome,
                    row.Quantity,
                    new Money(row.Cost, currency),
                    row.Reason,
                    row.Note))
                .OrderBy(row => row.LineNo ?? int.MaxValue)
                .ThenBy(row => TransferOutcomes.All.ToList().IndexOf(row.Outcome))
                .ThenBy(row => row.ProductId),
        ];

        var order = document is { SourceKind: TransferSourceKinds.SalesOrder, SourceId: { } orderId }
            ? new StockDocumentOrder(orderId, await salesOrders.FindAsync(orderId, cancellationToken))
            : null;

        return new StockDocumentDetail(
            Header(document),
            [.. movements.Select(Line)],
            [.. reversal.Select((movement, index) => new StockDocumentLineView(
                index + 1,
                movement.ProductId,
                movement.Quantity,
                movement.UnitCost,
                movement.TotalCost,
                movement.StateId,
                CharacteristicId: movement.CharacteristicId))],
            [.. receipts.Select(receipt => new StockTransferReceiptView(
                receipt.Id.Value,
                receipt.Kind,
                receipt.ReceiptDate,
                receipt.RecordedBy,
                receipt.RecordedAt,
                receipt.EmployeeId,
                receipt.EmployeeName,
                receipt.Note,
                Of(receipt.Id)))],
            order);
    }

    private static Result<StockDocumentDetail> NotFound() =>
        Result.Failure<StockDocumentDetail>(new Error("inventory.not_found", "No stock document has that id."));

    private static StockDocumentHeader Header(StockDocument document) =>
        new(
            document.Id.Value,
            document.Kind,
            document.Number,
            document.DocumentDate,
            document.Status == StockDocumentStatus.Posted ? "posted" : "draft",
            document.WarehouseId.Value,
            document.TargetWarehouseId?.Value,
            document.Comment,
            document.CancelledAt,
            document.CancelledBy,
            document.ReversalDocumentId,
            document.EmployeeId,
            document.EmployeeName,
            document.CancelledEmployeeId,
            document.CancelledEmployeeName,
            document.SupplierName,
            document.SupplierDocumentNumber,
            document.TransitState,
            document.CancelReason);

    private static Result<T> Invalid<T>(string field, string message) =>
        Result.Failure<T>(new Error(
            "inventory.request_invalid",
            message,
            new Dictionary<string, IReadOnlyList<string>> { ["/" + field] = [message] }));

    private static IReadOnlyList<string> Warnings(string kind, IReadOnlyList<StockMovementDto> movements)
    {
        if (kind == StockMovementKinds.Receipt)
        {
            return movements.Any(movement => movement.UnitCost == 0m) ? [StockDocumentWarnings.UnitCostZero] : [];
        }

        // The outgoing side only: a transfer repeats the same cost on its incoming side.
        return movements.Any(movement => movement.Quantity < 0m && movement.TotalCost.Amount == 0m) ? [StockDocumentWarnings.IssueCostZero] : [];
    }
}
