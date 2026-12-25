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
internal sealed class StockDocumentService(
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
    IProductCharacteristics characteristics) : IStockDocumentService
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
        CancellationToken cancellationToken)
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
            var id = StockDocumentId.New();
            var posted = await stock.PostDocumentAsync(
                posting,
                id,
                StockDocumentSeries.Of(posting.Kind),
                asOf,
                transaction.GetDbTransaction(),
                cancellationToken);
            if (posted.IsFailure)
            {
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
                    "The document is already cancelled."));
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

    public async Task<Result<StockDocumentDetail>> ReceiveAsync(
        Guid id,
        TransferReceiptInput input,
        Guid? employeeId,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(input);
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
            // The company row first: a closing waits for this receipt, or this receipt sees its date.
            var closing = await closingDate.LockAsync(transaction.GetDbTransaction(), cancellationToken);

            // Then the header's row: a second action on this transfer waits here and then reads what the first one wrote.
            var document = await db.Documents
                .FromSql($"SELECT * FROM inventory.stock_documents WHERE id = {id} FOR UPDATE")
                .SingleOrDefaultAsync(cancellationToken);
            if (document is null || !scope.Sees(document))
            {
                return NotFound();
            }

            // The target receives (decision 124): the source's member reads the transfer and takes nothing into the other location.
            if (document.TargetWarehouseId is { } target && !scope.Allows(target.Value))
            {
                return Result.Failure<StockDocumentDetail>(InventoryScope.OutOfScope);
            }

            if (document.TransitState is not { } state)
            {
                return Result.Failure<StockDocumentDetail>(new Error(
                    "inventory.transfer_not_on_the_way",
                    "Only a transfer that is sent and received in two steps is received."));
            }

            if (state != StockTransitStates.Open)
            {
                return Result.Failure<StockDocumentDetail>(new Error(
                    "inventory.transfer_closed",
                    "Nothing of this transfer is on the way any more."));
            }

            var received = await stock.ReceiveTransferAsync(document, input, employee.Value, closing, cancellationToken);
            if (received.IsFailure)
            {
                db.ChangeTracker.Clear();
                return Result.Failure<StockDocumentDetail>(received.Error!);
            }

            foreach (var stockMoved in received.Value)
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

        // The ids are version-7 GUIDs, so within one day the later document comes first. One row more tells whether a page follows.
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
                // A transfer's lines: a later write-off takes goods out under the same document, as an issue.
                Sent = group.Count(movement => movement.Kind == StockMovementKinds.Transfer && movement.Quantity < 0m),
                ZeroUnitCost = group.Count(movement => movement.UnitCost == 0m),
                ZeroOutgoing = group.Count(movement => movement.Kind != StockMovementKinds.Transfer && movement.Quantity < 0m && movement.TotalCost == 0m),
                ZeroSent = group.Count(movement => movement.Kind == StockMovementKinds.Transfer && movement.Quantity < 0m && movement.TotalCost == 0m),
            })
            .ToDictionaryAsync(total => total.Key, cancellationToken);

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
                }) > 0);
        }).ToList();
        return Result.Success(new StockDocumentList(rows, found.Count > take ? page[^1].Id.Value : null));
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
                Of(receipt.Id)))]);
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
            document.TransitState);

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
