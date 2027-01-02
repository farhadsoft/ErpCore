using System.Data.Common;
using System.Globalization;
using System.Runtime.ExceptionServices;
using ErpCore.Infrastructure.Idempotency;
using ErpCore.Infrastructure.Tenancy;
using ErpCore.Modules.Catalog.Contracts;
using ErpCore.Modules.Identity.Contracts;
using ErpCore.Modules.Inventory.Application;
using ErpCore.Modules.Inventory.Contracts;
using ErpCore.Modules.Inventory.Domain;
using ErpCore.Modules.Numbering.Contracts;
using ErpCore.Modules.Payments.Contracts;
using ErpCore.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;
using Wolverine.EntityFrameworkCore;

namespace ErpCore.Modules.Inventory.Infrastructure;

/// <summary>
/// Posts stock as one document. Every touched balance is locked in a fixed order (warehouse, then product) so two postings cannot
/// deadlock and cannot both read the same quantity: the second waits, then sees the first one's result. The costing is
/// <see cref="StockCosting"/>; this class only decides which pair of balances a line touches and records the movements.
///
/// A caller that passes its own transaction is joined on a context of its own, moved onto the connection that transaction belongs to (EF
/// refuses a transaction of any other connection) and dropped with the posting: the scope's context never learns the caller's connection
/// or transaction. The whole posting runs under a savepoint in the caller's transaction, so a posting that fails in any way leaves that
/// transaction usable and takes back everything it did there. The caller never gets a commit from here and gets the events back instead.
/// Without a transaction, this service owns one, flushes the events through the Wolverine outbox in it, and commits. Nothing here ever
/// commits a transaction it did not begin.
///
/// A stock document (<see cref="StockDocumentService"/>) and a count also take a number here; a posting through
/// <see cref="IStockService"/> (Sales) has neither a header nor a number of its own.
/// </summary>
internal sealed partial class StockPostingService(
    InventoryDbContext db,
    DbContextOptions<InventoryDbContext> options,
    ITenantContext tenant,
    IClock clock,
    IProductQuery products,
    IProductCharacteristics characteristics,
    ITenantProfileQuery profiles,
    IClosingDateLock closingDate,
    IMoneyStartQuery moneyStart,
    IDbContextOutbox<InventoryDbContext> outbox,
    IIdempotencyRecorder idempotency,
    INumberSeriesService numbers,
    StockMoveDocuments moveDocuments,
    SupplierPaymentAccess paymentAccess) : IStockService
{
    private const string SourceIndex = "ux_stock_movements_source_line";

    private const string PostingSavepoint = "inventory_stock_posting";

    /// <summary>The earliest date a receipt can be given; an earlier one is a mistyped year.</summary>
    private static readonly DateOnly EarliestDate = new(2000, 1, 1);

    private static readonly Error ActorRequired = new(
        "inventory.actor_required",
        "Recording a stock movement needs the user who caused it; the event carries that user to the ledger.");

    internal static readonly Error TenantRequired =
        new("inventory.tenant_required", "Stock is posted inside a company.");

    public async Task<Result<StockPostingResult>> PostAsync(
        StockPosting posting,
        DbTransaction? transaction,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(posting);

        // Opening stock and document cancellations go through their own paths, which ask their own rights and run their own refusals.
        // Refused here, ahead of both branches below, so no caller of the contract can post them with or without a transaction.
        if (posting.Kind is StockMovementKinds.Opening or StockMovementKinds.OpeningCancel or StockMovementKinds.ReceiptCancel)
        {
            return Result.Failure<StockPostingResult>(Invalid($"'{posting.Kind}' is not posted through this service.", "/kind"));
        }

        // These are kept on a header, and a posting from here has none: refused, so nothing a caller sends is lost without a word.
        if (posting.SupplierId is not null || posting.SupplierDocumentNumber is not null || posting.Comment is not null)
        {
            return Result.Failure<StockPostingResult>(Invalid("Only a stock document takes a supplier or a comment.", "/supplierId"));
        }

        var company = await CompanyAsync(cancellationToken);
        if (company.IsFailure)
        {
            return Result.Failure<StockPostingResult>(company.Error!);
        }

        var (tenantId, currency, timeZone) = company.Value;
        if (transaction is not null)
        {
            // Before the posting's savepoint, whose rollback would release the row (see PostOnCallerAsync).
            var closed = await closingDate.LockAsync(transaction, cancellationToken);
            return Unnumbered(await PostOnCallerAsync(posting, transaction, numbering: null, asOf: null, tenantId, currency, timeZone, closed, cancellationToken));
        }

        if (await ValidateAsync(posting, cancellationToken) is { } invalid)
        {
            return Result.Failure<StockPostingResult>(invalid);
        }

        await using var ownedTransaction = await db.Database.BeginTransactionAsync(cancellationToken);
        try
        {
            var closing = await closingDate.LockAsync(ownedTransaction.GetDbTransaction(), cancellationToken);
            var posted = Unnumbered(
                await ExecuteAsync(posting, count: null, numbering: null, asOf: null, tenantId, currency, timeZone, closing, cancellationToken));
            if (posted.IsFailure)
            {
                // Disposing the transaction rolls back the locks and the partially counted balances; what this attempt tracked must not
                // be saved with the next posting on the same scope.
                db.ChangeTracker.Clear();
                return posted;
            }

            foreach (var stockMoved in posted.Value.Events)
            {
                await outbox.PublishAsync(stockMoved);
            }

            // Only the posting that owns its transaction answers a keyed request; on a caller's transaction the caller records its own.
            await idempotency.RecordAsync(db, posted.Value);

            // The outbox flush saves the changes and the key and commits the transaction it found open; committing again here would
            // be refused.
            await outbox.SaveChangesAndFlushMessagesAsync(cancellationToken);
            return posted;
        }
        catch
        {
            // GH #38: a fault (a lock timeout, a cancellation, a failed save) rolls the transaction back too, and leaves the scope as
            // clean as a refusal does, so a retry on the same scope saves only its own posting.
            db.ChangeTracker.Clear();
            throw;
        }
    }

    /// <summary>
    /// Posts a stock document that has a header: the movements carry <paramref name="documentId"/> and the posting takes the next number
    /// of <paramref name="series"/>. Only <see cref="StockDocumentService"/> calls it, on the transaction it owns and in which it writes
    /// the header. <paramref name="asOf"/> is the chosen date of opening stock and null for every other kind.
    /// </summary>
    internal async Task<Result<PostedStock>> PostDocumentAsync(
        StockPosting posting,
        StockDocumentId documentId,
        string series,
        DateOnly? asOf,
        DbTransaction transaction,
        CancellationToken cancellationToken)
    {
        var company = await CompanyAsync(cancellationToken);
        if (company.IsFailure)
        {
            return Result.Failure<PostedStock>(company.Error!);
        }

        // The first lock of the document's transaction, and before the posting's savepoint.
        var closing = await closingDate.LockAsync(transaction, cancellationToken);
        return await PostOnCallerAsync(
            posting,
            transaction,
            new DocumentNumbering(documentId.Value, series),
            asOf,
            company.Value.Tenant,
            company.Value.Currency,
            company.Value.TimeZone,
            closing,
            cancellationToken);
    }

    /// <summary>
    /// The company a posting runs in, its base currency, and its time zone; a posting needs them, and the user who caused it. The closed period
    /// is not here: each path reads it under <see cref="IClosingDateLock"/>, on the transaction it posts in.
    /// </summary>
    internal async Task<Result<(TenantId Tenant, Currency Currency, string TimeZone)>> CompanyAsync(CancellationToken cancellationToken)
    {
        if (tenant.Current is not { } tenantId)
        {
            return Result.Failure<(TenantId, Currency, string)>(TenantRequired);
        }

        // A movement names the user who caused it, and the event carries them to the ledger (Q21 as amended).
        if (tenant.UserId is null)
        {
            return Result.Failure<(TenantId, Currency, string)>(ActorRequired);
        }

        return await profiles.GetCurrentAsync(cancellationToken) is { } profile
            ? Result.Success((tenantId, profile.BaseCurrency, profile.TimeZone))
            : Result.Failure<(TenantId, Currency, string)>(TenantRequired);
    }

    private static Result<StockPostingResult> Unnumbered(Result<PostedStock> posted) =>
        posted.IsSuccess
            ? Result.Success(posted.Value.Posting)
            : Result.Failure<StockPostingResult>(posted.Error!);

    /// <summary>
    /// A posting on the caller's transaction runs on a context of its own. EF joins only a transaction of the connection its context uses,
    /// and a caller's never is the scope's own; so that context is moved onto the caller's connection, as the audit sink does, and dropped
    /// when the posting ends. The scope's context never learns the caller's connection or transaction, so the caller may end either one
    /// whenever it likes, and nothing a refused posting tracked outlives it. The caller's connection already carries the company.
    ///
    /// The statement that creates empty balances and locks them all runs before <c>SaveChanges</c>, outside EF's own savepoint, and
    /// PostgreSQL aborts the whole transaction on any failed statement. So the whole posting, validation included, runs under a savepoint
    /// of its own: a refused <see cref="Result"/>, a lock timeout, a cancellation at release, or any other in-posting fault rolls back to
    /// it, which leaves the caller's transaction usable, keeps the caller's earlier work and leaves no placeholder behind. A refusal is
    /// returned and an exception is rethrown as the original fault.
    ///
    /// The one statement before the savepoint is the callers' lock of the company row: a wait there that times out or is cancelled aborts
    /// the caller's transaction. Sales, the only caller from outside, already holds that lock, so it does not wait again.
    /// </summary>
    private async Task<Result<PostedStock>> PostOnCallerAsync(
        StockPosting posting,
        DbTransaction transaction,
        DocumentNumbering? numbering,
        DateOnly? asOf,
        TenantId tenantId,
        Currency currency,
        string timeZone,
        LockedClosingDate closing,
        CancellationToken cancellationToken)
    {
        var connection = transaction.Connection
            ?? throw new ArgumentException("The transaction is not attached to a connection.", nameof(transaction));

        await using var joined = new InventoryDbContext(options);
        joined.Database.SetDbConnection(connection, contextOwnsConnection: false);
        var joinedTransaction = await joined.Database.UseTransactionAsync(transaction, cancellationToken)
            ?? throw new ArgumentException("The transaction could not be joined.", nameof(transaction));

        var savepointCreated = false;
        try
        {
            // A cancelled token must not fail the CREATE: if it does, there is no savepoint to roll back to.
            await joinedTransaction.CreateSavepointAsync(PostingSavepoint, CancellationToken.None);
            savepointCreated = true;

            var onCaller = new StockPostingService(
                joined, options, tenant, clock, products, characteristics, profiles, closingDate, moneyStart, outbox, idempotency, numbers, moveDocuments, paymentAccess);
            var posted = await onCaller.ValidateAsync(posting, cancellationToken) is { } invalid
                ? Result.Failure<PostedStock>(invalid)
                : await onCaller.ExecuteAsync(posting, count: null, numbering, asOf, tenantId, currency, timeZone, closing, cancellationToken);

            if (posted.IsFailure)
            {
                await RollbackPostingSavepointAsync(joinedTransaction, original: null);
                return posted;
            }

            // Inside the try so a cancellation or fault at release rolls the posting back before it propagates.
            // The caller's token is passed so a cancellation raised at release is observed; CancellationToken.None
            // would let the release succeed and leave the posting in the caller's transaction.
            await joinedTransaction.ReleaseSavepointAsync(PostingSavepoint, cancellationToken);
            return posted;
        }
        catch (Exception exception)
        {
            if (savepointCreated)
            {
                await RollbackPostingSavepointAsync(joinedTransaction, exception);
            }

            ExceptionDispatchInfo.Capture(exception).Throw();
            throw;
        }
    }

    /// <summary>
    /// Rolls the posting back to its savepoint without using the caller's token, so a cancelled posting still leaves that
    /// transaction usable. If the rollback itself fails, the original exception is rethrown and the rollback is attached to it.
    /// </summary>
    private static async Task RollbackPostingSavepointAsync(IDbContextTransaction joinedTransaction, Exception? original)
    {
        try
        {
            await joinedTransaction.RollbackToSavepointAsync(PostingSavepoint, CancellationToken.None);
        }
        catch (Exception rollback) when (original is not null)
        {
            original.Data["Inventory.SavepointRollback"] = rollback;
            ExceptionDispatchInfo.Capture(original).Throw();
            throw;
        }
    }

    /// <summary>
    /// Posts a count on the caller's already-open transaction (the one that also saves the count's status): the expected quantity of
    /// every counted product comes from its locked balance, and one adjustment per non-zero difference records the correction. The count takes a number even when nothing differs.
    /// </summary>
    internal async Task<Result<PostedStock>> PostCountAsync(
        StockCount count,
        Currency currency,
        string timeZone,
        LockedClosingDate closing,
        CancellationToken cancellationToken)
    {
        if (tenant.Current is not { } tenantId)
        {
            return Result.Failure<PostedStock>(TenantRequired);
        }

        if (!count.IsDraft)
        {
            return Result.Failure<PostedStock>(new Error("inventory.count_posted", "The stock count is already posted."));
        }

        if (db.Database.CurrentTransaction is null)
        {
            throw new InvalidOperationException("A count is posted inside the caller's stock transaction.");
        }

        // The count is its own idempotency key: a second post of the same count is refused by the unique source key even if the
        // status check above is ever bypassed.
        var posting = new StockPosting(
            StockMovementKinds.CountAdjustment,
            count.WarehouseId.Value,
            null,
            [],
            $"inventory:count:{count.Id.Value}");
        var numbering = new DocumentNumbering(DocumentId: null, StockDocumentSeries.Count);
        return await ExecuteAsync(posting, count, numbering, asOf: null, tenantId, currency, timeZone, closing, cancellationToken);
    }

    /// <summary>
    /// Takes back the stock of an opening document, on the transaction in which <see cref="StockDocumentService"/> holds the lock of its
    /// header: one <c>opening_cancel</c> movement per movement of the document, under a new document id, with its quantity and total cost
    /// negated and its date, so every balance returns to what it was, its last unit cost too. Refused if the document's date is in the
    /// company's closed period, or if any of the products was moved or counted in the warehouse after the document was posted.
    /// The movements carry no source key, so nothing a caller posted earlier can stand in the way. Nothing is saved here.
    /// </summary>
    internal async Task<Result<StockPostingResult>> ReverseOpeningAsync(
        StockDocument document,
        LockedClosingDate closing,
        CancellationToken cancellationToken)
    {
        var company = await CompanyAsync(cancellationToken);
        if (company.IsFailure)
        {
            return Result.Failure<StockPostingResult>(company.Error!);
        }

        if (db.Database.CurrentTransaction is null)
        {
            throw new InvalidOperationException("Opening stock is cancelled inside the caller's transaction.");
        }

        var (tenantId, currency, _) = company.Value;

        // The cancel writes its movements and journal entries on the document's date (GH #786), so a document dated in the closed
        // period stays as it is.
        if (ClosedPeriod.Refusal(document.DocumentDate, closing) is { } closed)
        {
            return Result.Failure<StockPostingResult>(closed);
        }

        var originals = await db.Movements.AsNoTracking()
            .Where(movement => movement.DocumentId == document.Id.Value)
            .OrderBy(movement => movement.LineNo)
            .ToListAsync(cancellationToken);
        var warehouse = document.WarehouseId;
        var asked = originals.Select(movement => movement.ProductId).ToList();

        // Before the balances, as every posting takes it: a switch that waits would otherwise stand between two of them.
        await CharacteristicPostingLock.HoldForPostingAsync(db, tenantId, cancellationToken);

        // The same order as every posting takes them (Touched); once per product, which a document may hold under two characteristics.
        var balances = await LockAsync(
            [.. asked.Distinct().Order().Select(product => (warehouse.Value, product))],
            tenantId,
            cancellationToken);

        // After the locks, so a posting of the same product that was in flight has committed and its movements are seen.
        var history = await HistoryBeforeCancelAsync(document, asked, cancellationToken);
        if (history.Moves.Count > 0)
        {
            return Result.Failure<StockPostingResult>(await MovedErrorAsync(
                "inventory.opening_cancel_moved",
                "The document is not cancelled: these products were moved or counted in the warehouse after it",
                "was moved or counted in this warehouse after this document.",
                asked,
                history.Moves.Select(move => move.Product).ToHashSet(),
                cancellationToken,
                history.Moves));
        }

        // Opening stock came in as New under its characteristic, so it is that part that must still hold it: the total may be there
        // elsewhere.
        var rules = await RulesAsync(tenantId, cancellationToken);
        var parts = await PartsAsync([.. asked.Select(product => (warehouse.Value, product))], tenantId, rules, cancellationToken);
        var lacking = new List<(int Line, Error Refusal)>();
        foreach (var (index, original) in originals.Index())
        {
            var balance = balances[(warehouse.Value, original.ProductId)];
            if (parts.IsSplit(balance) && parts.Available(balance, original.CharacteristicId, state: null) < original.Quantity)
            {
                lacking.Add((index, await ShortAsync(
                    parts, balance, original.CharacteristicId, state: null, original.Quantity, cancellationToken)));
            }
        }

        if (lacking.Count > 0)
        {
            // A cancellation sends no lines, so the refusal names products only.
            return Result.Failure<StockPostingResult>(Shortages(lacking, byLine: false));
        }

        var reversalId = Guid.CreateVersion7();
        var movements = new List<StockMovement>(originals.Count);
        var events = new List<StockMoved>(originals.Count);
        foreach (var original in originals)
        {
            var balance = balances[(warehouse.Value, original.ProductId)];
            parts.Move(balance, original.CharacteristicId, state: null, -original.Quantity);
            balance.Apply(new StockBalanceState(
                balance.Quantity - original.Quantity,
                balance.TotalCost - original.TotalCost,
                history.LastCostBefore.GetValueOrDefault(original.ProductId)));

            var date = original.MovementDate ?? document.DocumentDate;
            var movement = StockMovement.Create(
                tenantId,
                reversalId,
                original.LineNo,
                StockMovementKinds.OpeningCancel,
                warehouse,
                original.ProductId,
                -original.Quantity,
                original.UnitCost,
                -original.TotalCost,
                original.OccurredAt,
                date,
                sourceKey: null,
                tenant.UserId,
                characteristicId: original.CharacteristicId);
            db.Movements.Add(movement);
            movements.Add(movement);
            events.Add(new StockMoved(
                movement.Id.Value,
                tenantId,
                reversalId,
                movement.Kind,
                warehouse.Value,
                movement.ProductId,
                movement.Quantity,
                new Money(movement.TotalCost, currency),
                movement.OccurredAt,
                SourceKey: null,
                tenant.UserId,
                date,
                ReversesMovementId: original.Id.Value));
        }

        return Result.Success(new StockPostingResult(reversalId, [.. movements.Select(movement => View(movement, currency))], events));
    }

    /// <summary>
    /// The postings themselves, on a transaction the caller has already opened and will commit or roll back. With
    /// <paramref name="numbering"/> the posting is a stock document (or a count) and takes the next number of its series; without it
    /// (Sales) there is no number and the core makes the document id itself.
    /// </summary>
    private async Task<Result<PostedStock>> ExecuteAsync(
        StockPosting posting,
        StockCount? count,
        DocumentNumbering? numbering,
        DateOnly? asOf,
        TenantId tenantId,
        Currency currency,
        string timeZone,
        LockedClosingDate closing,
        CancellationToken cancellationToken)
    {
        if (posting.SourceKey is { } sourceKey)
        {
            // One posting per source key at a time, until its transaction ends. The unique index includes the warehouse and line,
            // and two postings to different warehouses lock different balance rows, so without this key the check below cannot see
            // an uncommitted posting of the same key and both would commit. A waiter runs the check after the holder commits and sees
            // its rows; after a rollback it posts.
            await db.Database.ExecuteSqlAsync(
                $"SELECT pg_advisory_xact_lock(hashtext({"inventory.source:" + tenantId.Value + ":" + sourceKey}))",
                cancellationToken);

            if (await db.Movements.AnyAsync(movement => movement.SourceKey == sourceKey, cancellationToken))
            {
                return Result.Failure<PostedStock>(AlreadyPosted(sourceKey));
            }
        }

        var rules = await RulesAsync(tenantId, cancellationToken);
        var allowNegative = rules.AllowNegative;
        if (await StateRefusalAsync(posting.Kind, posting.Lines, tenantId, rules.UseStates, cancellationToken) is { } wrongState)
        {
            return Result.Failure<PostedStock>(wrongState);
        }

        posting = await AsKeptNowAsync(posting, rules.UseCharacteristics, cancellationToken);
        if (await CharacteristicRefusalAsync(posting, rules.UseCharacteristics, cancellationToken) is { } wrongValue)
        {
            return Result.Failure<PostedStock>(wrongValue);
        }

        // Sent now and received later: the goods leave the source and reach the target only by a receipt. Every transfer is written
        // here, so no way of posting one can take goods into the target without it.
        var onTheWay = posting.Kind == StockMovementKinds.Transfer && rules.RequireTransferReceipt;
        if (onTheWay)
        {
            // Without a document there is nothing to receive against.
            if (numbering is null)
            {
                return Result.Failure<PostedStock>(new Error(
                    "inventory.transfer_needs_document",
                    "This company receives its transfers, so a transfer is posted as a document."));
            }

            // Before the balance rows, as every writer of a transfer takes them.
            if (await LockWarehousesAsync(posting, cancellationToken) is { } inactive)
            {
                return Result.Failure<PostedStock>(inactive);
            }
        }

        var lines = EmptyForNew(posting.Lines, tenantId);
        if (count is not null)
        {
            var adjusted = await AdjustAsync(count, rules, cancellationToken);
            if (adjusted.IsFailure)
            {
                return Result.Failure<PostedStock>(adjusted.Error!);
            }

            lines = adjusted.Value;
        }

        var pairs = Touched(posting, lines, intoTarget: !onTheWay);
        var balances = await LockAsync(pairs, tenantId, cancellationToken);
        var parts = await PartsAsync(pairs, tenantId, rules, cancellationToken);

        // After the locks, so a posting of the same product that was in flight has committed and its movements are seen.
        if (posting.Kind == StockMovementKinds.Opening
            && await AlreadyMovedAsync(posting.WarehouseId, lines, cancellationToken) is { } moved)
        {
            return Result.Failure<PostedStock>(moved);
        }

        if (posting.Kind == StockMovementKinds.Opening
            && asOf is { } from
            && await StillOnTheWayAsync(posting.WarehouseId, lines, from, cancellationToken) is { } waiting)
        {
            return Result.Failure<PostedStock>(waiting);
        }

        var documentId = numbering?.DocumentId ?? Guid.CreateVersion7();

        // One clock read gives the movements' instant, their date, the document date and the year of the number, so they cannot
        // disagree around midnight or New Year. The date is the company's (GH #53), or the one chosen for a receipt (GH #786).
        // Opening stock has a chosen date instead: its movements and document carry it, while its number stays in the series of the
        // year it is posted in.
        var now = clock.UtcNow;
        var today = CompanyTime.Today(now, timeZone);
        var documentDate = asOf ?? posting.DocumentDate ?? today;
        var occurredAt = asOf is { } opened ? new DateTimeOffset(opened.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero) : now;

        // Checked under the balance locks: a count of the same product takes them too, so it is either seen here or posted after this.
        var sale = IsSales(posting);
        if (posting.DocumentDate is { } chosen)
        {
            var refused = sale
                ? await SaleDateRefusalAsync(posting, lines, chosen, today, timeZone, balances, parts, allowNegative, cancellationToken)
                : await DateRefusalAsync(chosen, today, posting, timeZone, cancellationToken);
            if (refused is not null)
            {
                return Result.Failure<PostedStock>(refused);
            }
        }

        // Every posting and count by its document date (GH #786), chosen or not: after a change of time zone today can be a closed day.
        var field = asOf is not null ? "/asOf" : posting.DocumentDate is null ? null : sale ? "/issueDate" : "/documentDate";
        if (ClosedPeriod.Refusal(documentDate, closing, field) is { } closed)
        {
            return Result.Failure<PostedStock>(closed);
        }

        // A numbered receipt is what a supplier is owed for, so none is dated before the company's debts start. The return of sold goods
        // has no number and is not one.
        if (numbering is not null
            && posting.Kind == StockMovementKinds.Receipt
            && await moneyStart.CompanyStartAsync(cancellationToken) is { } start
            && documentDate < start)
        {
            var message = $"The company's records start on {start:yyyy-MM-dd}: choose that day or a later one.";
            return Result.Failure<PostedStock>(new Error(
                MoneyStart.Code,
                message,
                field is null ? null : new Dictionary<string, IReadOnlyList<string>> { [field] = [message] },
                new Dictionary<string, object?> { ["startDate"] = start.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) }));
        }

        // The number comes after the balance locks, and its series row stays locked until the transaction ends. Every refusal below
        // gives it back: the caller rolls back the savepoint or the whole transaction, so the series has no gap.
        string? number = null;
        if (numbering is not null)
        {
            // A receipt's chosen date gives the year (GH #786); opening stock is numbered in the year it is posted in.
            var taken = await TakeNumberAsync(numbering.Series, (posting.DocumentDate ?? today).Year, cancellationToken);
            if (taken.IsFailure)
            {
                return Result.Failure<PostedStock>(taken.Error!);
            }

            number = taken.Value;
        }

        var batch = new MovementBatch(
            db, tenantId, documentId, firstLineNo: 1, currency, occurredAt, documentDate, posting.SourceKey, tenant.UserId);

        // Read before any line moves: a count's lines of one product are valued together (StockCosting.Adjust).
        var isCount = count is not null || posting.Kind == StockMovementKinds.CountAdjustment;
        var counted = isCount ? CountValues(posting.WarehouseId, lines, balances) : [];

        // Every short line is named at once (decision 174): the loop goes on past one, without taking its goods, and the refusal is
        // returned after it, before anything is saved.
        var shortages = new List<(int Line, Error Refusal)>();
        foreach (var (index, line) in lines.Index())
        {
            var source = balances[(posting.WarehouseId, line.ProductId)];

            if (isCount)
            {
                if (line.Quantity < 0
                    && IsShort(parts.Available(source, line.CharacteristicId, state: null), -line.Quantity, allowNegative, state: null))
                {
                    shortages.Add((index, await ShortAsync(
                        parts, source, line.CharacteristicId, state: null, -line.Quantity, cancellationToken)));
                    continue;
                }

                var (unitCost, lastUnitCost, cost) = counted[index];
                parts.Move(source, line.CharacteristicId, state: null, line.Quantity);
                source.Apply(new StockBalanceState(source.State.Quantity + line.Quantity, source.State.TotalCost + cost, lastUnitCost));
                batch.Record(
                    source.WarehouseId, line.ProductId, StockMovementKinds.CountAdjustment, line.Quantity, unitCost, cost,
                    characteristic: line.CharacteristicId);
            }
            else if (posting.Kind is StockMovementKinds.Receipt or StockMovementKinds.Opening)
            {
                var unitCost = line.UnitCost!.Value;
                var (after, cost) = StockCosting.Receive(source.State, line.Quantity, unitCost);
                parts.Move(source, line.CharacteristicId, state: null, line.Quantity);
                source.Apply(after);
                batch.Record(
                    source.WarehouseId, line.ProductId, posting.Kind, line.Quantity, unitCost, cost,
                    characteristic: line.CharacteristicId);
            }
            else if (posting.Kind == StockMovementKinds.Issue)
            {
                if (IsShort(
                    parts.Available(source, line.CharacteristicId, line.StateId), line.Quantity, allowNegative, line.StateId))
                {
                    shortages.Add((index, await ShortAsync(
                        parts, source, line.CharacteristicId, line.StateId, line.Quantity, cancellationToken)));
                    continue;
                }

                var unitCost = source.State.AverageUnitCost;
                var (after, cost) = StockCosting.Issue(source.State, line.Quantity);
                parts.Move(source, line.CharacteristicId, line.StateId, -line.Quantity);
                source.Apply(after);
                batch.Record(
                    source.WarehouseId, line.ProductId, StockMovementKinds.Issue, -line.Quantity, unitCost, -cost, line.StateId,
                    line.CharacteristicId);
            }
            else
            {
                if (IsShort(
                    parts.Available(source, line.CharacteristicId, line.StateId), line.Quantity, allowNegative, line.StateId))
                {
                    shortages.Add((index, await ShortAsync(
                        parts, source, line.CharacteristicId, line.StateId, line.Quantity, cancellationToken)));
                    continue;
                }

                var unitCost = source.State.AverageUnitCost;
                var (afterSource, cost) = StockCosting.Issue(source.State, line.Quantity);
                parts.Move(source, line.CharacteristicId, line.StateId, -line.Quantity);
                source.Apply(afterSource);
                batch.Record(
                    source.WarehouseId, line.ProductId, StockMovementKinds.Transfer, -line.Quantity, unitCost, -cost, line.StateId,
                    line.CharacteristicId);

                if (!onTheWay)
                {
                    batch.TransferIn(
                        parts, balances[(posting.TargetWarehouseId!.Value, line.ProductId)], line.CharacteristicId, line.StateId,
                        line.Quantity, cost);
                }
            }
        }

        if (shortages.Count > 0)
        {
            // A count's adjustments are not the lines the user sees, so its refusal names products only.
            return Result.Failure<PostedStock>(Shortages(shortages, byLine: count is null));
        }

        // Each line fits its column on its own, but a balance it lands on, or a count's difference, may not.
        var movements = batch.Movements;
        var events = batch.Events;
        if (!FitsColumns(movements, balances.Values, parts))
        {
            return Result.Failure<PostedStock>(StockLimits.BalanceOutOfRange());
        }

        if (count is not null)
        {
            var posted = count.Post(
                movements.Count > 0 ? documentId : null,
                number ?? throw new InvalidOperationException("A count is posted with a number."),
                documentDate,
                now);
            if (posted.IsFailure)
            {
                return Result.Failure<PostedStock>(posted.Error!);
            }
        }

        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (SourceTaken(exception) && posting.SourceKey is not null)
        {
            db.ChangeTracker.Clear();
            return Result.Failure<PostedStock>(AlreadyPosted(posting.SourceKey));
        }

        var result = new StockPostingResult(documentId, [.. movements.Select(movement => View(movement, currency))], events);
        return Result.Success(new PostedStock(result, number, documentDate, now, onTheWay));
    }

    /// <summary>What each line of a count is worth, from the balances as they are before the first one moves.</summary>
    private static (decimal UnitCost, decimal LastUnitCost, decimal Cost)[] CountValues(
        Guid warehouse,
        IReadOnlyList<StockPostingLine> lines,
        Dictionary<(Guid Warehouse, Guid Product), StockBalance> balances)
    {
        var values = new (decimal UnitCost, decimal LastUnitCost, decimal Cost)[lines.Count];
        foreach (var product in lines.Index().GroupBy(line => line.Item.ProductId))
        {
            var (unitCost, lastUnitCost, costs) = StockCosting.Adjust(
                balances[(warehouse, product.Key)].State, [.. product.Select(line => line.Item.Quantity)]);
            foreach (var ((index, _), cost) in product.Zip(costs))
            {
                values[index] = (unitCost, lastUnitCost, cost);
            }
        }

        return values;
    }

    private static bool FitsColumns(IReadOnlyList<StockMovement> movements, IEnumerable<StockBalance> balances, LockedParts parts) =>
        !movements.Any(movement => !StockLimits.InRange(movement.Quantity) || !StockLimits.InRange(movement.UnitCost)
                || Math.Abs(movement.TotalCost) > StockLimits.Total)
            && !balances.Any(balance => !StockLimits.InRange(balance.Quantity) || !StockLimits.InRange(balance.LastUnitCost)
                || Math.Abs(balance.TotalCost) > StockLimits.Total)
            && !parts.All.Any(part => !StockLimits.InRange(part.Quantity));

    /// <summary>
    /// Holds both warehouses of a transfer that goes on the way until this transaction ends, and reads whether they are active under
    /// that hold: a deactivation takes the row too, so either it sees this transfer or this transfer sees it inactive. In id order,
    /// for two transfers running opposite ways.
    /// </summary>
    private async Task<Error?> LockWarehousesAsync(StockPosting posting, CancellationToken cancellationToken)
    {
        Guid[] ids = [posting.WarehouseId, posting.TargetWarehouseId!.Value];
        var held = await db.Warehouses
            .FromSql($"SELECT * FROM inventory.warehouses WHERE id = ANY({ids}) ORDER BY id FOR SHARE")
            .AsNoTracking()
            .ToListAsync(cancellationToken);
        foreach (var id in ids)
        {
            if (!held.Any(warehouse => warehouse.Id.Value == id && warehouse.IsActive))
            {
                return WarehouseNotFound(id == posting.WarehouseId ? "/warehouseId" : "/targetWarehouseId");
            }
        }

        return null;
    }

    /// <summary>
    /// Why a receipt cannot take the chosen date: it is after today or before 2000, or one of its products was counted in the warehouse
    /// on that day or later. A count already holds what arrived before it, so an earlier receipt entered now would add the goods twice.
    /// The count lines are read, not the movements: a count that matched posted none. Today is always allowed.
    /// </summary>
    private async Task<Error?> DateRefusalAsync(
        DateOnly chosen,
        DateOnly today,
        StockPosting posting,
        string timeZone,
        CancellationToken cancellationToken)
    {
        if (DateOutOfRange(chosen, today) is { } outside)
        {
            return outside;
        }

        if (chosen == today)
        {
            return null;
        }

        var covered = await CoveredLinesAsync(chosen, posting, timeZone, cancellationToken);
        return covered.Count == 0 ? null : await CoveredAsync(covered, cancellationToken);
    }

    /// <summary>
    /// The lines whose goods a count of the same day or later, or an opening stock dated later, already covers. Every line at once
    /// (decision 174).
    /// </summary>
    private async Task<List<CoveredLine>> CoveredLinesAsync(
        DateOnly chosen,
        StockPosting posting,
        string timeZone,
        CancellationToken cancellationToken)
    {
        var warehouse = new WarehouseId(posting.WarehouseId);
        var received = posting.Lines.Select(line => line.ProductId).Distinct().ToList();
        var counted = await (
                from line in db.CountLines
                join count in db.Counts on line.StockCountId equals count.Id
                where count.WarehouseId == warehouse && count.PostedAt != null && received.Contains(line.ProductId)
                select new { line.ProductId, count.DocumentDate, count.PostedAt })
            .ToListAsync(cancellationToken);
        var opened = await OpenedLaterAsync(warehouse, received, chosen, cancellationToken);

        var covered = new List<CoveredLine>();
        foreach (var (index, line) in posting.Lines.Index())
        {
            // A count from before documents had dates counts on the company's day of its posting.
            var latest = counted
                .Where(count => count.ProductId == line.ProductId)
                .Select(count => count.DocumentDate ?? CompanyTime.Today(count.PostedAt!.Value, timeZone))
                .DefaultIfEmpty(DateOnly.MinValue)
                .Max();
            if (chosen <= latest)
            {
                covered.Add(new CoveredLine(index, line.ProductId, Counted: true, latest));
            }
            else if (opened.TryGetValue(line.ProductId, out var from))
            {
                covered.Add(new CoveredLine(index, line.ProductId, Counted: false, from));
            }
        }

        return covered;
    }

    /// <summary>
    /// The products whose opening stock in the warehouse is dated after the receipt, each with the latest such date: that opening
    /// is what was there at the start of its date, so it holds what had arrived already. On the date itself, or later, the goods
    /// are new.
    /// </summary>
    private async Task<Dictionary<Guid, DateOnly>> OpenedLaterAsync(
        WarehouseId warehouse,
        List<Guid> received,
        DateOnly chosen,
        CancellationToken cancellationToken)
    {
        var documents = await db.Documents.AsNoTracking()
            .Where(document => document.WarehouseId == warehouse && document.Kind == StockMovementKinds.Opening
                && document.CancelledAt == null && document.DocumentDate > chosen)
            .Select(document => new { document.Id, document.DocumentDate })
            .ToListAsync(cancellationToken);
        if (documents.Count == 0)
        {
            return [];
        }

        var dates = documents.ToDictionary(document => document.Id.Value, document => document.DocumentDate);
        var ids = dates.Keys.ToList();
        var lines = await db.Movements.AsNoTracking()
            .Where(movement => ids.Contains(movement.DocumentId) && received.Contains(movement.ProductId))
            .Select(movement => new { movement.DocumentId, movement.ProductId })
            .ToListAsync(cancellationToken);

        return lines.GroupBy(line => line.ProductId)
            .ToDictionary(product => product.Key, product => product.Max(line => dates[line.DocumentId]));
    }

    private sealed record CoveredLine(int Line, Guid ProductId, bool Counted, DateOnly Day);

    /// <summary>
    /// The refusal of a receipt that a later count or opening stock already covers. It points at every such line; its own facts are
    /// the first counted line's, else the first opened one's, and <c>covered</c> holds all of them when there are several.
    /// </summary>
    private async Task<Error> CoveredAsync(List<CoveredLine> covered, CancellationToken cancellationToken)
    {
        var named = new Dictionary<Guid, ProductInfo?>();
        foreach (var productId in covered.Select(line => line.ProductId).Distinct())
        {
            named[productId] = await products.GetAsync(productId, cancellationToken);
        }

        var refusals = covered.Select(line =>
        {
            var product = named[line.ProductId];
            var label = product is null ? "this product" : $"{product.Code} {product.Name}";
            var day = line.Day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            return (
                line.Line,
                line.Counted,
                Code: line.Counted ? "inventory.counted_since" : "inventory.opened_since",
                Message: line.Counted
                    ? $"{label} was counted on {day}, so the count already covers this receipt."
                    : $"{label} has opening stock from {day}, so that stock already covers this receipt.",
                Facts: new Dictionary<string, object?>
                {
                    ["productCode"] = product?.Code,
                    ["productName"] = product?.Name,
                    [line.Counted ? "countedOn" : "openedOn"] = day,
                });
        }).ToList();

        var first = refusals.FirstOrDefault(refusal => refusal.Counted, refusals[0]);
        var extensions = new Dictionary<string, object?>(first.Facts);
        if (refusals.Count > 1)
        {
            extensions["covered"] = refusals
                .Select(refusal => new Dictionary<string, object?>(refusal.Facts) { ["code"] = refusal.Code, ["line"] = refusal.Line })
                .ToList();
        }

        return new Error(
            first.Code,
            first.Message,
            refusals.ToDictionary(refusal => $"/lines/{refusal.Line}/productId", refusal => (IReadOnlyList<string>)[refusal.Message]),
            extensions);
    }

    /// <summary>Why no receipt, posted or saved, can carry the date: it is after today or before 2000.</summary>
    internal static Error? DateOutOfRange(DateOnly chosen, DateOnly today) =>
        chosen > today ? DateRefused("inventory.date_in_future", "A receipt cannot be dated after today.")
        : chosen < EarliestDate ? DateRefused("inventory.date_before_floor", "A receipt cannot be dated before 1 January 2000.")
        : null;

    private static Error DateRefused(string code, string message) =>
        new(code, message, new Dictionary<string, IReadOnlyList<string>> { ["/documentDate"] = [message] });

    /// <summary>The next number of the series for the year, on this context's open transaction; the first document of a year creates its series.</summary>
    private async Task<Result<string>> TakeNumberAsync(string series, int year, CancellationToken cancellationToken)
    {
        var transaction = db.Database.CurrentTransaction?.GetDbTransaction()
            ?? throw new InvalidOperationException("A number is taken inside the posting's transaction.");

        var ensured = await numbers.EnsureAsync(series, series, year, transaction, cancellationToken);
        return ensured.IsFailure
            ? Result.Failure<string>(ensured.Error!)
            : await numbers.NextAsync(series, year, transaction, cancellationToken);
    }

    /// <summary>
    /// The count's adjustments: one signed difference per line that does not match the book quantity it kept. A line of a product
    /// kept by a value measures and moves that value's part only. Under the balance locks, a line whose kept quantity is not the
    /// book quantity any more, or that kept none, refuses the whole count and every such product is named (decision 121): the program
    /// cannot tell whether a later document happened before or after the counting.
    /// </summary>
    private async Task<Result<IReadOnlyList<StockPostingLine>>> AdjustAsync(
        StockCount count,
        StockRules rules,
        CancellationToken cancellationToken)
    {
        if (!await ActiveAsync(count.WarehouseId.Value, cancellationToken))
        {
            return Result.Failure<IReadOnlyList<StockPostingLine>>(WarehouseNotFound("/warehouseId"));
        }

        var lines = await db.CountLines
            .Where(line => line.StockCountId == count.Id)
            .OrderBy(line => line.ProductId)
            .ThenBy(line => line.CharacteristicId)
            .ToListAsync(cancellationToken);

        var pairs = lines.Select(line => (count.WarehouseId.Value, line.ProductId)).Distinct().ToList();
        var balances = await LockAsync(pairs, count.TenantId, cancellationToken);
        var parts = await PartsAsync(pairs, count.TenantId, rules, cancellationToken);
        var tracked = rules.UseCharacteristics
            ? await characteristics.TrackedAsync([.. lines.Select(line => line.ProductId)], cancellationToken)
            : new HashSet<Guid>();
        var values = await characteristics.GetAsync(
            [.. lines.Where(line => line.CharacteristicId is not null).Select(line => line.CharacteristicId!.Value)], cancellationToken);

        var adjustments = new List<StockPostingLine>();
        // Each moved line with the series it names.
        var movedLines = new Dictionary<int, string?>();
        // Every faulty line at once (decision 174): the loop goes on past one and the refusal is returned after it.
        var faults = new List<CountFault>();
        foreach (var (line, index) in lines.Select((line, index) => (line, index)))
        {
            if (await products.GetAsync(line.ProductId, cancellationToken) is not { } product)
            {
                faults.Add(new CountFault(
                    index, line.ProductId, null, null, "inventory.product_not_found", "productId",
                    "it was not found. Remove the line and add the product again."));
                continue;
            }

            var takes = tracked.Contains(line.ProductId);
            var value = line.CharacteristicId is { } named && values.TryGetValue(named, out var known) && known.ProductId == line.ProductId
                ? known
                : null;
            void Fault(string code, string field, string what) =>
                faults.Add(new CountFault(index, line.ProductId, product, value?.Value, code, field, what));

            // A count takes this path, not ValidateAsync, so it repeats the receipt's refusal: a service has no stock to count.
            // The index is the line's place in the count view, which lists lines in the same product order.
            if (product.Kind == ProductKinds.Service)
            {
                Fault("inventory.product_not_stocked", "productId", "it is a service and has no stock. Remove the line.");
                continue;
            }

            if (line.CharacteristicId is not null)
            {
                // A draft may be older than a change of the switch or of the product's mark.
                if (!rules.UseCharacteristics)
                {
                    Fault(
                        "inventory.characteristics_off", "characteristicId",
                        "the line names a series, but stock by series is switched off. "
                        + "Remove the line and add the product again, or ask an administrator to switch it on in the warehouse settings.");
                    continue;
                }

                if (!takes)
                {
                    Fault(
                        "inventory.characteristic_not_tracked", "characteristicId",
                        "the line names a series, but this product is not kept by series. Remove the line and add the product again.");
                    continue;
                }

                if (value is null)
                {
                    Fault(
                        "inventory.characteristic_not_found", "characteristicId",
                        "the series on the line is not one of this product's. Remove the line and add the product again.");
                    continue;
                }
            }

            var balance = balances[(count.WarehouseId.Value, line.ProductId)];
            var expected = takes
                ? parts.Holdings(balance, line.CharacteristicId).Sum(holding => holding.Quantity)
                : balance.State.Quantity;
            if (line.ExpectedQuantity != expected)
            {
                movedLines.Add(index, value?.Value);
                continue;
            }

            // Goods without a value, held from before the product was marked, are only counted down, or up to nothing from below
            // zero: a count brings nothing new in without a value (a return of an older sale does), and drives that part no lower.
            if (takes && line.CharacteristicId is null && (expected == 0 || line.CountedQuantity > Math.Max(expected, 0)))
            {
                // The book quantity is not said: a count is taken without seeing it.
                Fault(
                    "inventory.characteristic_required", "characteristicId",
                    "this product is kept by series and the line names none. Goods without one are only counted down: "
                    + "choose the series, or correct the quantity if it was typed wrong. If neither works, remove the line.");
                continue;
            }

            var difference = line.CountedQuantity - expected;
            if (difference > 0 && value is { IsActive: false })
            {
                Fault(
                    "inventory.characteristic_inactive", "characteristicId",
                    "this series is switched off, so its stock cannot be increased. If the quantity was typed wrong, correct it. "
                    + "If it is right, switch the series on in the product card, or ask an administrator to.");
                continue;
            }

            if (difference != 0)
            {
                adjustments.Add(new StockPostingLine(line.ProductId, difference, null, null, line.CharacteristicId));
            }
        }

        if (faults.Count > 0)
        {
            return Result.Failure<IReadOnlyList<StockPostingLine>>(
                await CountFaultsErrorAsync(faults, [.. lines.Select(line => line.ProductId)], movedLines, cancellationToken));
        }

        if (movedLines.Count > 0)
        {
            return Result.Failure<IReadOnlyList<StockPostingLine>>(await MovedErrorAsync(
                "inventory.count_moved",
                "The stock of these products moved after they were counted, or no quantity was kept for them; count them again",
                "has to be counted again.",
                [.. lines.Select((line, index) => movedLines.ContainsKey(index) ? line.ProductId : Guid.Empty)],
                [.. movedLines.Keys.Select(index => lines[index].ProductId)],
                cancellationToken));
        }

        return Result.Success<IReadOnlyList<StockPostingLine>>(adjustments);
    }

    /// <summary>One line of a count that keeps it from being saved or posted, and what to do about it.</summary>
    internal sealed record CountFault(
        int Line, Guid ProductId, ProductInfo? Product, string? Series, string Code, string Field, string What,
        string? Max = null, int? First = null)
    {
        public string Sentence =>
            $"{(Product is { } product ? $"{product.Code} {product.Name}" : "A product on this count")}"
            + $"{(Series is null ? string.Empty : $", {Series}")}: {What}";
    }

    /// <summary>
    /// The refusal of a count with faulty lines: <paramref name="lead"/>, then each line's sentence, which also stands at the line's
    /// own field; <c>lineFaults</c> lists them (its number from 1, field and code). The faults come in the order of the lines.
    /// </summary>
    internal static Error CountRefusal(
        string code,
        string lead,
        IReadOnlyList<CountFault> faults,
        Func<CountFault, string> sentenceOf,
        IReadOnlyDictionary<string, object?>? extensions = null)
    {
        var fields = new Dictionary<string, IReadOnlyList<string>>();
        var listed = new List<Dictionary<string, object?>>();
        var sentences = new List<string>();
        foreach (var fault in faults)
        {
            var sentence = sentenceOf(fault);
            sentences.Add(sentence);
            fields[$"/lines/{fault.Line}/{fault.Field}"] = [sentence];
            var entry = new Dictionary<string, object?>
            {
                ["line"] = fault.Line + 1,
                ["field"] = fault.Field,
                ["code"] = fault.Code,
                ["productId"] = fault.ProductId,
                ["productCode"] = fault.Product?.Code,
                ["productName"] = fault.Product?.Name,
                ["characteristic"] = fault.Series,
            };
            if (fault.Max is not null)
            {
                entry["max"] = fault.Max;
            }

            if (fault.First is not null)
            {
                entry["first"] = fault.First;
            }

            listed.Add(entry);
        }

        var all = new Dictionary<string, object?>(extensions ?? new Dictionary<string, object?>()) { ["lineFaults"] = listed };
        return new Error(code, $"{lead} {string.Join(" ", sentences)}", fields, all);
    }

    /// <summary>
    /// The refusal of a count that cannot be posted, its lines with moved stock among the rest. The code is that of the first fault other
    /// than moved stock.
    /// </summary>
    private async Task<Error> CountFaultsErrorAsync(
        List<CountFault> faults,
        IReadOnlyList<Guid> lineProducts,
        Dictionary<int, string?> movedLines,
        CancellationToken cancellationToken)
    {
        var code = faults[0].Code;
        if (movedLines.Count > 0)
        {
            var moved = await products.GetManyAsync([.. movedLines.Keys.Select(index => lineProducts[index])], cancellationToken);
            faults.AddRange(movedLines.Select(line => new CountFault(
                line.Key, lineProducts[line.Key], moved.GetValueOrDefault(lineProducts[line.Key]), line.Value, "inventory.count_moved", "productId",
                "its stock moved after it was counted, or no quantity was kept for it. Count it again.")));
            faults.Sort((left, right) => left.Line.CompareTo(right.Line));
        }

        return CountRefusal(code, "The count is not posted.", faults, fault => fault.Sentence);
    }

    /// <summary>What the header of a document can take: a receipt a supplier and their number, a receipt and an issue a comment.</summary>
    private static Error? HeaderRefusal(StockPosting posting)
    {
        var receipt = posting.Kind == StockMovementKinds.Receipt;
        if (posting.SupplierId is not null && !receipt)
        {
            return Invalid("Only a receipt takes a supplier.", "/supplierId");
        }

        if (posting.SupplierDocumentNumber is not null && !receipt)
        {
            return Invalid("Only a receipt takes the supplier's document number.", "/supplierDocumentNumber");
        }

        if (posting.Comment is not null && !receipt && posting.Kind != StockMovementKinds.Issue)
        {
            return Invalid("Only a receipt or an issue takes a comment.", "/comment");
        }

        return TextRefusal(posting.SupplierDocumentNumber, StockLimits.SupplierDocumentNumberLength, "/supplierDocumentNumber")
            ?? TextRefusal(posting.Comment, StockLimits.CommentLength, "/comment");
    }

    /// <summary>A text a document cannot keep: too long, or with a control or invisible character (a NUL, a right-to-left override).</summary>
    private static Error? TextRefusal(string? text, int max, string field)
    {
        if (text is null)
        {
            return null;
        }

        if (text.Length > max)
        {
            return Invalid($"The text is at most {max} characters.", field);
        }

        return StockText.HasHidden(text) ? Invalid("The text cannot hold control or invisible characters.", field) : null;
    }

    private async Task<Error?> ValidateAsync(StockPosting posting, CancellationToken cancellationToken)
    {
        // A cancellation is written by the cancel itself, from the movements it reverses; it is never asked for as a posting.
        if (!StockMovementKinds.Contains(posting.Kind)
            || posting.Kind is StockMovementKinds.OpeningCancel or StockMovementKinds.ReceiptCancel)
        {
            return Invalid($"'{posting.Kind}' is not a stock movement kind.", "/kind");
        }

        if (posting.DocumentDate is not null && posting.Kind != StockMovementKinds.Receipt && !IsSales(posting))
        {
            return Invalid("Only a receipt or a sale takes a date; every other posting is dated today.", "/documentDate");
        }

        if (HeaderRefusal(posting) is { } refusedHeader)
        {
            return refusedHeader;
        }

        if (posting.Lines.Count == 0)
        {
            return Invalid("A stock posting carries at least one line.", "/lines");
        }

        // What the columns hold and what one request may lock, before any query or lock is taken.
        if (posting.Lines.Count > StockLimits.Lines)
        {
            return StockLimits.TooManyLines();
        }

        if (posting.SourceKey is { Length: > StockLimits.SourceKeyLength })
        {
            return StockLimits.SourceKeyTooLong();
        }

        for (var index = 0; index < posting.Lines.Count; index++)
        {
            var line = posting.Lines[index];
            if (!StockLimits.InRange(line.Quantity))
            {
                return StockLimits.OutOfRange($"/lines/{index}/quantity");
            }

            if (line.UnitCost is { } cost && !StockLimits.InRange(cost))
            {
                return StockLimits.OutOfRange($"/lines/{index}/unitCost");
            }

            if (line.UnitCost is { } priced && Math.Abs(StockCosting.Round(line.Quantity * priced, StockCosting.TotalDecimals)) > StockLimits.Total)
            {
                return StockLimits.CostOutOfRange($"/lines/{index}/unitCost");
            }
        }

        if (posting.Kind == StockMovementKinds.Transfer)
        {
            if (posting.TargetWarehouseId is null)
            {
                return Invalid("A transfer needs a target warehouse.", "/targetWarehouseId");
            }

            if (posting.TargetWarehouseId == posting.WarehouseId)
            {
                return Invalid("A transfer cannot target its own warehouse.", "/targetWarehouseId");
            }
        }

        if (!await ActiveAsync(posting.WarehouseId, cancellationToken))
        {
            return WarehouseNotFound("/warehouseId");
        }

        if (posting.Kind == StockMovementKinds.Transfer
            && !await ActiveAsync(posting.TargetWarehouseId!.Value, cancellationToken))
        {
            return WarehouseNotFound("/targetWarehouseId");
        }

        for (var index = 0; index < posting.Lines.Count; index++)
        {
            var line = posting.Lines[index];
            // A count adjustment is signed (a surplus or a shortage) and only zero says nothing; every other kind moves a positive quantity.
            if (posting.Kind == StockMovementKinds.CountAdjustment && line.Quantity == 0)
            {
                return Invalid("A count adjustment quantity is not zero.", $"/lines/{index}/quantity");
            }

            if (posting.Kind != StockMovementKinds.CountAdjustment && line.Quantity <= 0)
            {
                return Invalid("A quantity is greater than zero.", $"/lines/{index}/quantity");
            }

            // A sales return comes back at the cost its invoice issued it at, which is negative below a negative average. Only Sales can
            // use this key: the public routes refuse 'sales:'. Every other receipt needs a cost that is not negative.
            if (posting.Kind == StockMovementKinds.Receipt
                && (line.UnitCost is null
                    || (line.UnitCost < 0 && posting.SourceKey?.StartsWith(MovementSources.SalesReturnKeyPrefix, StringComparison.Ordinal) != true)))
            {
                return Invalid("A receipt needs a unit cost that is not negative.", $"/lines/{index}/unitCost");
            }

            if (TooFine(line, index) is { } fine)
            {
                return fine;
            }

            if (posting.Kind == StockMovementKinds.Opening && OpeningLine(posting.Lines, index) is { } refused)
            {
                return refused;
            }

            if (await products.GetAsync(line.ProductId, cancellationToken) is not { } product)
            {
                return ProductNotFound(index);
            }

            // A service has no stock: receiving or issuing one would create a balance that can never be counted or costed.
            if (product.Kind == ProductKinds.Service)
            {
                return ProductNotStocked(product, index);
            }

        }

        return null;
    }

    /// <summary>
    /// No digit the columns would round away, on any kind of posting: a quantity of 0.00001 would be stored as 0 while its cost was
    /// worked out from the full figure.
    /// </summary>
    private static Error? TooFine(StockPostingLine line, int index)
    {
        if (StockCosting.Round(line.Quantity, StockCosting.UnitDecimals) != line.Quantity)
        {
            return Invalid("A quantity has at most four decimal places.", $"/lines/{index}/quantity");
        }

        return line.UnitCost is { } cost && StockCosting.Round(cost, StockCosting.UnitDecimals) != cost
            ? Invalid("A unit cost has at most four decimal places.", $"/lines/{index}/unitCost")
            : null;
    }

    /// <summary>Opening stock is what the company has: a product once, with a cost.</summary>
    private static Error? OpeningLine(IReadOnlyList<StockPostingLine> lines, int index)
    {
        var line = lines[index];
        if (line.UnitCost is not > 0)
        {
            return Invalid("Opening stock needs a unit cost greater than zero.", $"/lines/{index}/unitCost");
        }

        for (var earlier = 0; earlier < index; earlier++)
        {
            if (lines[earlier].ProductId == line.ProductId && lines[earlier].CharacteristicId == line.CharacteristicId)
            {
                return Invalid("A product, or one value of it, is entered once in opening stock.", $"/lines/{index}/productId");
            }
        }

        return null;
    }

    /// <summary>
    /// Opening stock is refused for a product the warehouse has any movement of, and the refusal names every such line, so one answer
    /// is enough to correct the document.
    /// </summary>
    private async Task<Error?> AlreadyMovedAsync(
        Guid warehouseId,
        IReadOnlyList<StockPostingLine> lines,
        CancellationToken cancellationToken)
    {
        var asked = lines.Select(line => line.ProductId).ToList();
        var warehouse = new WarehouseId(warehouseId);
        var moved = await MovedAsync(warehouse, asked, cancellationToken);
        return moved.Count == 0
            ? null
            : await MovedErrorAsync(
                "inventory.opening_stock_moved",
                "Opening stock is only for a product with no movement in the warehouse; these have one",
                "already has stock movements in this warehouse.",
                asked,
                moved,
                cancellationToken,
                await MovesAsync(await CountingMovementsAsync(warehouse, [.. moved], cancellationToken), cancellationToken));
    }

    /// <summary>
    /// A typed opening is refused, per product, when a piece of it was sent to the warehouse before the date and not taken in before
    /// it: the piece may lie on the shelf unrecorded, and its receipt would then add it a second time. The opening file has the same
    /// rule per product and series.
    /// </summary>
    private async Task<Error?> StillOnTheWayAsync(
        Guid warehouseId,
        IReadOnlyList<StockPostingLine> lines,
        DateOnly asOf,
        CancellationToken cancellationToken)
    {
        var asked = lines.Select(line => line.ProductId).ToList();
        var onTheWay = await NotReceivedAsync([new WarehouseId(warehouseId)], asked, asOf, cancellationToken);
        var waiting = onTheWay.Select(row => row.Product).ToHashSet();
        return waiting.Count == 0
            ? null
            : await MovedErrorAsync(
                "inventory.opening_stock_not_received",
                "Goods sent to the warehouse before the date were not taken in before it; receive them, then count. These have such goods",
                "has goods sent here before the date and not taken in before it.",
                asked,
                waiting,
                cancellationToken,
                [.. onTheWay.Select(row => new StockMove(row.Product, row.Document, SourceKey: null, row.SentAt))]);
    }

    /// <summary>A cancelled receipt and its reversal took each other back and count for nothing: the ids of both, for the warehouses.</summary>
    private async Task<List<Guid>> CancelledReceiptIdsAsync(List<WarehouseId> warehouses, CancellationToken cancellationToken)
    {
        var cancelled = await db.Documents.AsNoTracking()
            .Where(document => warehouses.Contains(document.WarehouseId)
                && document.Kind == StockMovementKinds.Receipt
                && document.CancelledAt != null)
            .Select(document => new { document.Id, document.ReversalDocumentId })
            .ToListAsync(cancellationToken);
        return [.. cancelled.SelectMany(document => new[] { document.Id.Value, document.ReversalDocumentId!.Value })];
    }

    /// <summary>
    /// Which of the products the warehouse has a movement of that still counts. A cancelled opening or receipt document and its reversal took each
    /// other back and count for nothing. What decides is that a movement exists, never its date.
    /// </summary>
    private async Task<HashSet<Guid>> MovedAsync(
        WarehouseId warehouse,
        List<Guid> asked,
        CancellationToken cancellationToken)
    {
        var movements = await CountingMovementsAsync(warehouse, asked, cancellationToken);
        return (await movements.Select(movement => movement.ProductId).Distinct().ToListAsync(cancellationToken)).ToHashSet();
    }

    private async Task<IQueryable<StockMovement>> CountingMovementsAsync(
        WarehouseId warehouse,
        List<Guid> asked,
        CancellationToken cancellationToken)
    {
        var cancelled = await db.Documents.AsNoTracking()
            .Where(document => document.WarehouseId == warehouse
                && (document.Kind == StockMovementKinds.Opening || document.Kind == StockMovementKinds.Receipt)
                && document.CancelledAt != null)
            .Select(document => new { document.Id, document.ReversalDocumentId })
            .ToListAsync(cancellationToken);
        var ignored = cancelled.SelectMany(document => new[] { document.Id.Value, document.ReversalDocumentId!.Value }).ToList();
        return db.Movements.AsNoTracking()
            .Where(movement => movement.WarehouseId == warehouse
                && asked.Contains(movement.ProductId)
                && !ignored.Contains(movement.DocumentId));
    }

    /// <summary>The documents behind those movements, one row for each product and document, with its latest movement.</summary>
    private static async Task<List<StockMove>> MovesAsync(IQueryable<StockMovement> movements, CancellationToken cancellationToken) =>
        [.. (await movements
                .GroupBy(movement => new { movement.ProductId, movement.DocumentId, movement.SourceKey })
                .Select(group => new { group.Key, At = group.Max(movement => movement.OccurredAt) })
                .ToListAsync(cancellationToken))
            .Select(row => new StockMove(row.Key.ProductId, row.Key.DocumentId, row.Key.SourceKey, row.At))];

    /// <summary>
    /// What the cancel of an opening needs to know of its products in its warehouse: which were recorded again after it, and the last
    /// unit cost each had before it. "After" is when it was posted, not the date it carries: a movement's instant is the posting's,
    /// except an opening's, whose instant is its date, so an opening is placed by its document. A count is placed by its own posting,
    /// whether or not it differed.
    /// </summary>
    private async Task<(List<StockMove> Moves, Dictionary<Guid, decimal> LastCostBefore)> HistoryBeforeCancelAsync(
        StockDocument document,
        List<Guid> asked,
        CancellationToken cancellationToken)
    {
        var warehouse = document.WarehouseId;
        var posted = document.PostedAt!.Value;
        var openings = await db.Documents.AsNoTracking()
            .Where(other => other.WarehouseId == warehouse && other.Kind == StockMovementKinds.Opening)
            .Select(other => new { other.Id, other.PostedAt, other.ReversalDocumentId, other.CancelledAt })
            .ToListAsync(cancellationToken);
        var live = openings
            .Where(other => other.CancelledAt is null && other.Id != document.Id)
            .ToDictionary(other => other.Id.Value, other => other.PostedAt!.Value);

        // Everything that is not a plain movement: the openings, live and cancelled, and the reversals.
        List<Guid> apart =
        [
            .. openings.Select(other => other.Id.Value),
            .. openings.Where(other => other.ReversalDocumentId is not null).Select(other => other.ReversalDocumentId!.Value),
            .. await CancelledReceiptIdsAsync([warehouse], cancellationToken),
        ];
        var plain = db.Movements.AsNoTracking()
            .Where(movement => movement.WarehouseId == warehouse
                && asked.Contains(movement.ProductId)
                && !apart.Contains(movement.DocumentId));
        var liveIds = live.Keys.ToList();
        var others = await db.Movements.AsNoTracking()
            .Where(movement => liveIds.Contains(movement.DocumentId) && asked.Contains(movement.ProductId))
            .Select(movement => new { movement.DocumentId, movement.ProductId, movement.UnitCost })
            .ToListAsync(cancellationToken);

        var after = await MovesAsync(plain.Where(movement => movement.OccurredAt >= posted), cancellationToken);
        after.AddRange(others
            .Where(line => live[line.DocumentId] >= posted)
            .Select(line => new StockMove(line.ProductId, line.DocumentId, SourceKey: null, live[line.DocumentId])));

        // A count that found no difference wrote no movement; one that did is the same document under the same key.
        var counted = await (
                from line in db.CountLines
                join count in db.Counts on line.StockCountId equals count.Id
                where count.WarehouseId == warehouse && count.PostedAt >= posted && asked.Contains(line.ProductId)
                select new { line.ProductId, count.Id, count.DocumentId, count.PostedAt })
            .ToListAsync(cancellationToken);
        after.AddRange(counted.Select(count => new StockMove(
            count.ProductId,
            count.DocumentId ?? count.Id.Value,
            $"inventory:count:{count.Id.Value}",
            count.PostedAt!.Value)));

        // A price paid: what came in at a cost that is not below zero, as StockCosting keeps it.
        var bought = await plain
            .Where(movement => movement.Quantity > 0 && movement.UnitCost >= 0 && movement.OccurredAt < posted)
            .GroupBy(movement => movement.ProductId)
            .Select(group => group
                .OrderByDescending(movement => movement.OccurredAt)
                .ThenByDescending(movement => movement.LineNo)
                .Select(movement => new { movement.ProductId, movement.UnitCost, movement.OccurredAt })
                .First())
            .ToListAsync(cancellationToken);
        var last = bought
            .Select(movement => (movement.ProductId, movement.UnitCost, At: movement.OccurredAt))
            .Concat(others
                .Where(line => live[line.DocumentId] < posted)
                .Select(line => (line.ProductId, line.UnitCost, At: live[line.DocumentId])))
            .GroupBy(cost => cost.ProductId)
            .ToDictionary(group => group.Key, group => group.MaxBy(cost => cost.At).UnitCost);

        return (after, last);
    }

    /// <summary>
    /// The refusal for moved products: each line that names one, by its place in the document, and the products. With the moves, each
    /// product also names the documents the caller may see and counts them all.
    /// </summary>
    private async Task<Error> MovedErrorAsync(
        string code,
        string title,
        string perLine,
        IReadOnlyList<Guid> lineProducts,
        HashSet<Guid> moved,
        CancellationToken cancellationToken,
        IReadOnlyCollection<StockMove>? moves = null)
    {
        var documents = moves is null ? null : await moveDocuments.NameAsync(db, moves, cancellationToken);
        var fields = new Dictionary<string, IReadOnlyList<string>>();
        var named = new List<Dictionary<string, object?>>();
        var labels = new List<string>();
        var known = await products.GetManyAsync(moved, cancellationToken);
        foreach (var (productId, index) in lineProducts.Select((productId, index) => (productId, index)))
        {
            if (!moved.Contains(productId))
            {
                continue;
            }

            var product = known.GetValueOrDefault(productId);
            var label = product is null ? "this product" : $"{product.Code} {product.Name}";
            labels.Add(label);
            var of = documents?.GetValueOrDefault(productId);
            var numbered = of is { Documents.Count: > 0 }
                ? $" Documents: {string.Join(", ", of.Documents.Select(document => document.Number))}"
                    + (of.Count > of.Documents.Count ? $" and {of.Count - of.Documents.Count} more." : ".")
                : string.Empty;
            fields[$"/lines/{index}/productId"] = [$"{label} {perLine}{numbered}"];
            var entry = new Dictionary<string, object?>
            {
                ["productId"] = productId,
                ["productCode"] = product?.Code,
                ["productName"] = product?.Name,
            };
            if (of is not null)
            {
                entry["documents"] = of.Documents;
                entry["documentCount"] = of.Count;
            }

            named.Add(entry);
        }

        return new Error(
            code,
            $"{title}: {string.Join(", ", labels.Distinct())}.",
            fields,
            new Dictionary<string, object?> { ["products"] = named });
    }

    /// <summary>
    /// The pairs a posting touches, each once, ordered the same way for every caller: two postings that share a product cannot take
    /// their locks in opposite orders and deadlock.
    /// </summary>
    private static List<(Guid Warehouse, Guid Product)> Touched(StockPosting posting, IReadOnlyList<StockPostingLine> lines, bool intoTarget)
    {
        var pairs = new List<(Guid Warehouse, Guid Product)>();
        foreach (var line in lines)
        {
            pairs.Add((posting.WarehouseId, line.ProductId));
            if (posting.Kind == StockMovementKinds.Transfer && intoTarget)
            {
                pairs.Add((posting.TargetWarehouseId!.Value, line.ProductId));
            }
        }

        return [.. pairs.Distinct().OrderBy(pair => pair.Warehouse).ThenBy(pair => pair.Product)];
    }

    /// <summary>
    /// Creates the balances that are not there yet, with nothing in them, and locks all of them until this transaction ends, which is what
    /// makes the average and the negative-stock check safe under two concurrent issues. One statement does both, pair by pair in the order
    /// given: two postings that share products then wait for each other instead of deadlocking. A conflicting row is locked although
    /// <c>WHERE false</c> keeps it as it is. The pairs must be distinct: PostgreSQL refuses to touch a row twice in one statement. The read comes after it, so it sees what the postings it waited for have committed.
    /// </summary>
    private async Task<Dictionary<(Guid Warehouse, Guid Product), StockBalance>> LockAsync(
        IReadOnlyList<(Guid Warehouse, Guid Product)> pairs,
        TenantId tenantId,
        CancellationToken cancellationToken)
    {
        Guid[] ids = [.. pairs.Select(_ => Guid.CreateVersion7())];
        Guid[] warehouses = [.. pairs.Select(pair => pair.Warehouse)];
        Guid[] productIds = [.. pairs.Select(pair => pair.Product)];
        await db.Database.ExecuteSqlAsync(
            $"""
            INSERT INTO inventory.stock_balances (id, tenant_id, warehouse_id, product_id, quantity, total_cost, last_unit_cost)
            SELECT pair.id, {tenantId.Value}, pair.warehouse_id, pair.product_id, 0, 0, 0
              FROM unnest({ids}, {warehouses}, {productIds}) WITH ORDINALITY AS pair (id, warehouse_id, product_id, place)
             ORDER BY pair.place
            ON CONFLICT (tenant_id, warehouse_id, product_id) DO UPDATE SET quantity = stock_balances.quantity WHERE false
            """,
            cancellationToken);

        var balances = await db.Balances
            .FromSql(
                $"""
                SELECT * FROM inventory.stock_balances
                 WHERE (warehouse_id, product_id) IN (SELECT * FROM unnest({warehouses}, {productIds}))
                """)
            .ToListAsync(cancellationToken);
        return balances.ToDictionary(balance => (balance.WarehouseId.Value, balance.ProductId));
    }

    /// <summary>
    /// The refusal names the product by its code and name, never by its id, and carries the product and both quantities as
    /// extensions (<c>productId</c>, <c>productCode</c>, <c>productName</c>, <c>available</c>, <c>requested</c>, the quantities as
    /// invariant text without trailing zeros) so the SPA can say it in the user's language and the company's display format. The product
    /// is read through the company-scoped catalog query, so only the current company's product can be named.
    /// </summary>
    private async Task<Error> InsufficientAsync(
        Guid productId,
        decimal available,
        decimal requested,
        CancellationToken cancellationToken,
        StateShortage? states = null,
        (Guid? Id, string? Value) characteristic = default)
    {
        var product = await products.GetAsync(productId, cancellationToken);
        var label = product is null ? "this product" : $"{product.Code} {product.Name}";
        var availableText = Quantity(available);
        var requestedText = Quantity(requested);
        var extensions = new Dictionary<string, object?>
        {
            ["productId"] = productId,
            ["productCode"] = product?.Code,
            ["productName"] = product?.Name,
            ["available"] = availableText,
            ["requested"] = requestedText,
        };
        var ofValue = string.Empty;
        if (characteristic.Id is not null)
        {
            ofValue = $" ({characteristic.Value})";
            extensions["characteristicId"] = characteristic.Id;
            extensions["characteristic"] = characteristic.Value;
        }
        var inState = string.Empty;
        var elsewhere = string.Empty;
        if (states is not null)
        {
            inState = $" in state {states.Name}";
            if (states.Others.Count > 0)
            {
                elsewhere = $" Also in stock: {string.Join(", ", states.Others.Select(other => $"{other.Name} {Quantity(other.Quantity)}"))}.";
            }

            // New has no id here either: empty, as on a line.
            extensions["stateId"] = states.State;
            extensions["stateName"] = states.Name;
            extensions["otherStates"] = states.Others
                .Select(other => new Dictionary<string, object?>
                {
                    ["stateId"] = other.State,
                    ["stateName"] = other.Name,
                    ["quantity"] = Quantity(other.Quantity),
                })
                .ToList();
        }

        return new Error(
            "inventory.insufficient_stock",
            $"Only {availableText} of {label}{ofValue}{inState} in stock; {requestedText} requested.{elsewhere}",
            Extensions: extensions);
    }

    /// <summary>
    /// The first short line's refusal, naming every short line (decision 174): a pointer to each line's quantity, and each line's
    /// facts in <c>shortages</c> when there are several. Without <paramref name="byLine"/> the products alone are named.
    /// </summary>
    private static Error Shortages(List<(int Line, Error Refusal)> shortages, bool byLine)
    {
        var first = shortages[0].Refusal;
        var extensions = new Dictionary<string, object?>(first.Extensions!);
        if (shortages.Count > 1)
        {
            extensions["shortages"] = shortages
                .Select(shortage =>
                {
                    var facts = new Dictionary<string, object?>(shortage.Refusal.Extensions!);
                    if (byLine)
                    {
                        facts["line"] = shortage.Line;
                    }

                    return facts;
                })
                .ToList();
        }

        return first with
        {
            Fields = byLine
                ? shortages.ToDictionary(
                    shortage => $"/lines/{shortage.Line}/quantity",
                    shortage => (IReadOnlyList<string>)[shortage.Refusal.Message])
                : null,
            Extensions = extensions,
        };
    }

    private static string Quantity(decimal value) => value.ToString("0.############################", CultureInfo.InvariantCulture);

    private async Task<bool> ActiveAsync(Guid warehouseId, CancellationToken cancellationToken) =>
        await db.Warehouses.AnyAsync(
            warehouse => warehouse.Id == new WarehouseId(warehouseId) && warehouse.IsActive,
            cancellationToken);

    internal static StockMovementDto View(StockMovement movement, Currency currency) =>
        new(
            movement.Id.Value,
            movement.DocumentId,
            movement.LineNo,
            movement.Kind,
            movement.WarehouseId.Value,
            movement.ProductId,
            movement.Quantity,
            movement.UnitCost,
            new Money(movement.TotalCost, currency),
            movement.OccurredAt,
            movement.MovementDate,
            movement.StateId?.Value,
            movement.CharacteristicId);

    private static Error AlreadyPosted(string sourceKey) =>
        new("inventory.already_posted", $"The posting '{sourceKey}' was already recorded.");

    internal static Error WarehouseNotFound(string field)
    {
        const string Message = "This warehouse was not found or is switched off. Choose another.";
        return new("inventory.warehouse_not_found", Message, new Dictionary<string, IReadOnlyList<string>> { [field] = [Message] });
    }

    private static Error ProductNotFound(int? line = null)
    {
        const string Message = "A product on this document was not found. Choose it again.";
        return new(
            "inventory.product_not_found",
            Message,
            line is { } index
                ? new Dictionary<string, IReadOnlyList<string>> { [$"/lines/{index}/productId"] = [Message] }
                : null);
    }

    private static Error ProductNotStocked(ProductInfo product, int index) =>
        new(
            "inventory.product_not_stocked",
            $"The product '{product.Name}' is a service and has no stock.",
            new Dictionary<string, IReadOnlyList<string>> { [$"/lines/{index}/productId"] = ["A service product has no stock."] });

    private static Error Invalid(string message, string field) =>
        new("inventory.posting_invalid", message, new Dictionary<string, IReadOnlyList<string>> { [field] = [message] });

    private static bool SourceTaken(DbUpdateException exception) =>
        exception.InnerException is PostgresException
        {
            SqlState: PostgresErrorCodes.UniqueViolation,
            ConstraintName: SourceIndex,
        };
}

/// <summary>What a numbered posting brings: the header's id, or none for a count, whose document id the core makes, and its series.</summary>
internal sealed record DocumentNumbering(Guid? DocumentId, string Series);

/// <summary>A finished posting with the values its one clock read and its series gave it.</summary>
internal sealed record PostedStock(
    StockPostingResult Posting,
    string? Number,
    DateOnly DocumentDate,
    DateTimeOffset PostedAt,
    bool OnTheWay = false);
