using System.Data.Common;
using System.Globalization;
using System.Runtime.ExceptionServices;
using ErpCore.Infrastructure.Idempotency;
using ErpCore.Infrastructure.Tenancy;
using ErpCore.Modules.Catalog.Contracts;
using ErpCore.Modules.Identity.Contracts;
using ErpCore.Modules.Inventory.Contracts;
using ErpCore.Modules.Inventory.Domain;
using ErpCore.Modules.Numbering.Contracts;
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
internal sealed class StockPostingService(
    InventoryDbContext db,
    DbContextOptions<InventoryDbContext> options,
    ITenantContext tenant,
    IClock clock,
    IProductQuery products,
    ITenantProfileQuery profiles,
    IDbContextOutbox<InventoryDbContext> outbox,
    IIdempotencyRecorder idempotency,
    INumberSeriesService numbers) : IStockService
{
    private const string SourceIndex = "ux_stock_movements_source_line";

    private const string PostingSavepoint = "inventory_stock_posting";

    private static readonly Error ActorRequired = new(
        "inventory.actor_required",
        "Recording a stock movement needs the user who caused it; the event carries that user to the ledger.");

    private static readonly Error TenantRequired =
        new("inventory.tenant_required", "Stock is posted inside a company.");

    public async Task<Result<StockPostingResult>> PostAsync(
        StockPosting posting,
        DbTransaction? transaction,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(posting);

        var company = await CompanyAsync(cancellationToken);
        if (company.IsFailure)
        {
            return Result.Failure<StockPostingResult>(company.Error!);
        }

        var (tenantId, currency, timeZone) = company.Value;
        if (transaction is not null)
        {
            return Unnumbered(await PostOnCallerAsync(posting, transaction, numbering: null, tenantId, currency, timeZone, cancellationToken));
        }

        if (await ValidateAsync(posting, cancellationToken) is { } invalid)
        {
            return Result.Failure<StockPostingResult>(invalid);
        }

        await using var ownedTransaction = await db.Database.BeginTransactionAsync(cancellationToken);
        try
        {
            var posted = Unnumbered(
                await ExecuteAsync(posting, count: null, numbering: null, tenantId, currency, timeZone, cancellationToken));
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
    /// the header.
    /// </summary>
    internal async Task<Result<PostedStock>> PostDocumentAsync(
        StockPosting posting,
        StockDocumentId documentId,
        string series,
        DbTransaction transaction,
        CancellationToken cancellationToken)
    {
        var company = await CompanyAsync(cancellationToken);
        return company.IsFailure
            ? Result.Failure<PostedStock>(company.Error!)
            : await PostOnCallerAsync(
                posting,
                transaction,
                new DocumentNumbering(documentId.Value, series),
                company.Value.Tenant,
                company.Value.Currency,
                company.Value.TimeZone,
                cancellationToken);
    }

    /// <summary>
    /// The company a posting runs in, its base currency and its time zone; a posting needs them, and the user who caused it.
    /// </summary>
    private async Task<Result<(TenantId Tenant, Currency Currency, string TimeZone)>> CompanyAsync(CancellationToken cancellationToken)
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
    /// The zero-row balance placeholders and the <c>FOR UPDATE</c> locks run before <c>SaveChanges</c>, outside EF's own savepoint, and
    /// PostgreSQL aborts the whole transaction on any failed statement. So the whole posting, validation included, runs under a savepoint
    /// of its own: a refused <see cref="Result"/>, a lock timeout, a cancellation at release, or any other in-posting fault rolls back to
    /// it, which leaves the caller's transaction usable, keeps the caller's earlier work and leaves no placeholder behind. A refusal is
    /// returned and an exception is rethrown as the original fault.
    /// </summary>
    private async Task<Result<PostedStock>> PostOnCallerAsync(
        StockPosting posting,
        DbTransaction transaction,
        DocumentNumbering? numbering,
        TenantId tenantId,
        Currency currency,
        string timeZone,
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

            var onCaller = new StockPostingService(joined, options, tenant, clock, products, profiles, outbox, idempotency, numbers);
            var posted = await onCaller.ValidateAsync(posting, cancellationToken) is { } invalid
                ? Result.Failure<PostedStock>(invalid)
                : await onCaller.ExecuteAsync(posting, count: null, numbering, tenantId, currency, timeZone, cancellationToken);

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
        return await ExecuteAsync(posting, count, numbering, tenantId, currency, timeZone, cancellationToken);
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
        TenantId tenantId,
        Currency currency,
        string timeZone,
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

        var allowNegative = await db.Settings
            .Where(settings => settings.TenantId == tenantId)
            .Select(settings => settings.AllowNegativeStock)
            .FirstOrDefaultAsync(cancellationToken);

        var lines = posting.Lines;
        if (count is not null)
        {
            var adjusted = await AdjustAsync(count, cancellationToken);
            if (adjusted.IsFailure)
            {
                return Result.Failure<PostedStock>(adjusted.Error!);
            }

            lines = adjusted.Value;
        }

        var pairs = Touched(posting, lines);
        var balances = await LockAsync(pairs, tenantId, cancellationToken);

        var documentId = numbering?.DocumentId ?? Guid.CreateVersion7();

        // One clock read gives the movements' instant, their date, the document date and the year of the number, so they cannot
        // disagree around midnight or New Year. The date is the company's (GH #53).
        var occurredAt = clock.UtcNow;
        var documentDate = CompanyTime.Today(occurredAt, timeZone);

        // The number comes after the balance locks, and its series row stays locked until the transaction ends. Every refusal below
        // gives it back: the caller rolls back the savepoint or the whole transaction, so the series has no gap.
        string? number = null;
        if (numbering is not null)
        {
            var taken = await TakeNumberAsync(numbering.Series, documentDate.Year, cancellationToken);
            if (taken.IsFailure)
            {
                return Result.Failure<PostedStock>(taken.Error!);
            }

            number = taken.Value;
        }

        var movements = new List<StockMovement>(lines.Count);
        var events = new List<StockMoved>(lines.Count);
        var lineNo = 1;

        void Record(WarehouseId warehouse, Guid productId, string kind, decimal quantity, decimal unitCost, decimal totalCost)
        {
            var movement = StockMovement.Create(
                tenantId,
                documentId,
                lineNo++,
                kind,
                warehouse,
                productId,
                quantity,
                unitCost,
                totalCost,
                occurredAt,
                documentDate,
                posting.SourceKey,
                tenant.UserId);
            db.Movements.Add(movement);
            movements.Add(movement);
            events.Add(new StockMoved(
                movement.Id.Value,
                tenantId,
                documentId,
                kind,
                warehouse.Value,
                productId,
                quantity,
                new Money(totalCost, currency),
                occurredAt,
                posting.SourceKey,
                tenant.UserId,
                documentDate));
        }

        foreach (var line in lines)
        {
            var source = balances[(posting.WarehouseId, line.ProductId)];

            if (count is not null || posting.Kind == StockMovementKinds.CountAdjustment)
            {
                if (line.Quantity > 0)
                {
                    var unitCost = source.State.AverageUnitCost;
                    var (after, cost) = StockCosting.Receive(source.State, line.Quantity, unitCost);
                    source.Apply(after);
                    Record(source.WarehouseId, line.ProductId, StockMovementKinds.CountAdjustment, line.Quantity, unitCost, cost);
                }
                else
                {
                    if (IsShort(source, -line.Quantity, allowNegative))
                    {
                        return Result.Failure<PostedStock>(await InsufficientAsync(line.ProductId, source.Quantity, -line.Quantity, cancellationToken));
                    }

                    var unitCost = source.State.AverageUnitCost;
                    var (after, cost) = StockCosting.Issue(source.State, -line.Quantity);
                    source.Apply(after);
                    Record(source.WarehouseId, line.ProductId, StockMovementKinds.CountAdjustment, line.Quantity, unitCost, -cost);
                }
            }
            else if (posting.Kind == StockMovementKinds.Receipt)
            {
                var unitCost = line.UnitCost!.Value;
                var (after, cost) = StockCosting.Receive(source.State, line.Quantity, unitCost);
                source.Apply(after);
                Record(source.WarehouseId, line.ProductId, StockMovementKinds.Receipt, line.Quantity, unitCost, cost);
            }
            else if (posting.Kind == StockMovementKinds.Issue)
            {
                if (IsShort(source, line.Quantity, allowNegative))
                {
                    return Result.Failure<PostedStock>(await InsufficientAsync(line.ProductId, source.Quantity, line.Quantity, cancellationToken));
                }

                var unitCost = source.State.AverageUnitCost;
                var (after, cost) = StockCosting.Issue(source.State, line.Quantity);
                source.Apply(after);
                Record(source.WarehouseId, line.ProductId, StockMovementKinds.Issue, -line.Quantity, unitCost, -cost);
            }
            else
            {
                var target = balances[(posting.TargetWarehouseId!.Value, line.ProductId)];
                if (IsShort(source, line.Quantity, allowNegative))
                {
                    return Result.Failure<PostedStock>(await InsufficientAsync(line.ProductId, source.Quantity, line.Quantity, cancellationToken));
                }

                var unitCost = source.State.AverageUnitCost;
                var (afterSource, cost) = StockCosting.Issue(source.State, line.Quantity);
                source.Apply(afterSource);
                Record(source.WarehouseId, line.ProductId, StockMovementKinds.Transfer, -line.Quantity, unitCost, -cost);

                target.Apply(StockCosting.ReceiveAtCost(target.State, line.Quantity, cost));
                Record(target.WarehouseId, line.ProductId, StockMovementKinds.Transfer, line.Quantity, StockCosting.Round(cost / line.Quantity, StockCosting.UnitDecimals), cost);
            }
        }

        // Each line fits its column on its own, but a balance it lands on, or a count's difference, may not.
        if (movements.Any(movement => !StockLimits.InRange(movement.Quantity) || !StockLimits.InRange(movement.UnitCost)
                || Math.Abs(movement.TotalCost) > StockLimits.Total)
            || balances.Values.Any(balance => !StockLimits.InRange(balance.Quantity) || !StockLimits.InRange(balance.LastUnitCost)
                || Math.Abs(balance.TotalCost) > StockLimits.Total))
        {
            return Result.Failure<PostedStock>(StockLimits.BalanceOutOfRange());
        }

        if (count is not null)
        {
            var posted = count.Post(
                movements.Count > 0 ? documentId : null,
                number ?? throw new InvalidOperationException("A count is posted with a number."),
                documentDate,
                occurredAt);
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
        return Result.Success(new PostedStock(result, number, documentDate, occurredAt));
    }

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

    /// <summary>The count's adjustments: expected from the locked balance, and one signed difference per line that does not match.</summary>
    private async Task<Result<IReadOnlyList<StockPostingLine>>> AdjustAsync(StockCount count, CancellationToken cancellationToken)
    {
        if (!await ActiveAsync(count.WarehouseId.Value, cancellationToken))
        {
            return Result.Failure<IReadOnlyList<StockPostingLine>>(WarehouseNotFound(count.WarehouseId.Value));
        }

        var lines = await db.CountLines
            .Where(line => line.StockCountId == count.Id)
            .OrderBy(line => line.ProductId)
            .ToListAsync(cancellationToken);

        var pairs = lines.Select(line => (count.WarehouseId.Value, line.ProductId)).Distinct().ToList();
        var balances = await LockAsync(pairs, count.TenantId, cancellationToken);

        var adjustments = new List<StockPostingLine>();
        foreach (var (line, index) in lines.Select((line, index) => (line, index)))
        {
            if (await products.GetAsync(line.ProductId, cancellationToken) is not { } product)
            {
                return Result.Failure<IReadOnlyList<StockPostingLine>>(ProductNotFound(line.ProductId));
            }

            // A count takes this path, not ValidateAsync, so it repeats the receipt's refusal: a service has no stock to count.
            // The index is the line's place in the count view, which lists lines in the same product order.
            if (product.Kind == ProductKinds.Service)
            {
                return Result.Failure<IReadOnlyList<StockPostingLine>>(ProductNotStocked(product, index));
            }

            var expected = balances[(count.WarehouseId.Value, line.ProductId)].State.Quantity;
            line.SetExpected(expected);
            var difference = line.CountedQuantity - expected;
            if (difference != 0)
            {
                adjustments.Add(new StockPostingLine(line.ProductId, difference, null));
            }
        }

        return Result.Success<IReadOnlyList<StockPostingLine>>(adjustments);
    }

    private async Task<Error?> ValidateAsync(StockPosting posting, CancellationToken cancellationToken)
    {
        if (!StockMovementKinds.Contains(posting.Kind))
        {
            return Invalid($"'{posting.Kind}' is not a stock movement kind.", "/kind");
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
            return WarehouseNotFound(posting.WarehouseId);
        }

        if (posting.Kind == StockMovementKinds.Transfer
            && !await ActiveAsync(posting.TargetWarehouseId!.Value, cancellationToken))
        {
            return WarehouseNotFound(posting.TargetWarehouseId.Value);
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

            if (posting.Kind == StockMovementKinds.Receipt && line.UnitCost is null or < 0)
            {
                return Invalid("A receipt needs a unit cost that is not negative.", $"/lines/{index}/unitCost");
            }

            if (await products.GetAsync(line.ProductId, cancellationToken) is not { } product)
            {
                return ProductNotFound(line.ProductId);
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
    /// The pairs a posting touches, each once, ordered the same way for every caller: two postings that share a product cannot take
    /// their locks in opposite orders and deadlock.
    /// </summary>
    private static List<(Guid Warehouse, Guid Product)> Touched(StockPosting posting, IReadOnlyList<StockPostingLine> lines)
    {
        var pairs = new List<(Guid Warehouse, Guid Product)>();
        foreach (var line in lines)
        {
            pairs.Add((posting.WarehouseId, line.ProductId));
            if (posting.Kind == StockMovementKinds.Transfer)
            {
                pairs.Add((posting.TargetWarehouseId!.Value, line.ProductId));
            }
        }

        return [.. pairs.Distinct().OrderBy(pair => pair.Warehouse).ThenBy(pair => pair.Product)];
    }

    /// <summary>
    /// A zero-row placeholder, then the row lock. The placeholder makes the product known in the warehouse without a second write path;
    /// the <c>FOR UPDATE</c> holds the balance until this transaction ends, which is what makes the average and the negative-stock check
    /// safe under two concurrent issues.
    /// </summary>
    private async Task<Dictionary<(Guid Warehouse, Guid Product), StockBalance>> LockAsync(
        IReadOnlyList<(Guid Warehouse, Guid Product)> pairs,
        TenantId tenantId,
        CancellationToken cancellationToken)
    {
        var balances = new Dictionary<(Guid Warehouse, Guid Product), StockBalance>(pairs.Count);
        foreach (var (warehouse, product) in pairs)
        {
            await db.Database.ExecuteSqlAsync(
                $"INSERT INTO inventory.stock_balances (id, tenant_id, warehouse_id, product_id, quantity, total_cost, last_unit_cost) VALUES ({Guid.CreateVersion7()}, {tenantId.Value}, {warehouse}, {product}, 0, 0, 0) ON CONFLICT (tenant_id, warehouse_id, product_id) DO NOTHING",
                cancellationToken);

            var balance = await db.Balances
                .FromSql($"SELECT * FROM inventory.stock_balances WHERE warehouse_id = {warehouse} AND product_id = {product} FOR UPDATE")
                .SingleAsync(cancellationToken);
            balances[(warehouse, product)] = balance;
        }

        return balances;
    }

    /// <summary>The negative-stock rule: refused when the issue would take the balance below zero, unless the company allows it.</summary>
    private static bool IsShort(StockBalance balance, decimal quantity, bool allowNegative) =>
        !allowNegative && balance.Quantity - quantity < 0;

    /// <summary>
    /// The refusal names the product by its code and name, never by its id, and carries the product and both quantities as
    /// extensions (<c>productId</c>, <c>productCode</c>, <c>productName</c>, <c>available</c>, <c>requested</c>, the quantities as
    /// invariant text without trailing zeros) so the SPA can say it in the user's language and the company's display format. The product
    /// is read through the company-scoped catalog query, so only the current company's product can be named.
    /// </summary>
    private async Task<Error> InsufficientAsync(Guid productId, decimal available, decimal requested, CancellationToken cancellationToken)
    {
        var product = await products.GetAsync(productId, cancellationToken);
        var label = product is null ? "this product" : $"{product.Code} {product.Name}";
        var availableText = Quantity(available);
        var requestedText = Quantity(requested);
        return new Error(
            "inventory.insufficient_stock",
            $"Only {availableText} of {label} in stock; {requestedText} requested.",
            Extensions: new Dictionary<string, object?>
            {
                ["productId"] = productId,
                ["productCode"] = product?.Code,
                ["productName"] = product?.Name,
                ["available"] = availableText,
                ["requested"] = requestedText,
            });
    }

    private static string Quantity(decimal value) => value.ToString("0.############################", CultureInfo.InvariantCulture);

    private async Task<bool> ActiveAsync(Guid warehouseId, CancellationToken cancellationToken) =>
        await db.Warehouses.AnyAsync(
            warehouse => warehouse.Id == new WarehouseId(warehouseId) && warehouse.IsActive,
            cancellationToken);

    private static StockMovementDto View(StockMovement movement, Currency currency) =>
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
            movement.OccurredAt);

    private static Error AlreadyPosted(string sourceKey) =>
        new("inventory.already_posted", $"The posting '{sourceKey}' was already recorded.");

    private static Error WarehouseNotFound(Guid warehouseId) =>
        new("inventory.warehouse_not_found", $"No active warehouse has the id {warehouseId}.");

    private static Error ProductNotFound(Guid productId) =>
        new("inventory.product_not_found", $"No product has the id {productId}.");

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
internal sealed record PostedStock(StockPostingResult Posting, string? Number, DateOnly DocumentDate, DateTimeOffset OccurredAt);
