using ErpCore.Infrastructure.Idempotency;
using ErpCore.Infrastructure.Tenancy;
using ErpCore.Modules.Identity.Contracts;
using ErpCore.Modules.Inventory.Application;
using ErpCore.Modules.Inventory.Contracts;
using ErpCore.Modules.Inventory.Domain;
using ErpCore.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Wolverine.EntityFrameworkCore;

namespace ErpCore.Modules.Inventory.Infrastructure;

/// <summary>
/// Posts a receipt, issue or transfer as a document: the header, the movements, the number, the events and the answer to a keyed request
/// commit together or not at all. It is the only writer of headers; the stock itself is posted by <see cref="StockPostingService"/> on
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
    IDbContextOutbox<InventoryDbContext> outbox,
    IIdempotencyRecorder idempotency) : IStockDocumentService
{
    public async Task<Result<StockDocumentView>> PostAsync(StockPosting posting, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(posting);

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        try
        {
            var id = StockDocumentId.New();
            var posted = await stock.PostDocumentAsync(
                posting,
                id,
                StockDocumentSeries.Of(posting.Kind),
                transaction.GetDbTransaction(),
                cancellationToken);
            if (posted.IsFailure)
            {
                return Result.Failure<StockDocumentView>(posted.Error!);
            }

            var (result, number, documentDate, occurredAt) = posted.Value;
            var view = new StockDocumentView(
                result,
                number ?? throw new InvalidOperationException("A stock document is posted with a number."),
                documentDate,
                "posted",
                Warnings(posting.Kind, result.Movements));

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
                occurredAt));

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

    public async Task<Result<StockDocumentList>> ListAsync(StockDocumentFilter filter, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(filter);
        if (filter.Kind is { } unknown && !StockDocumentKinds.All.Contains(unknown, StringComparer.Ordinal))
        {
            return Invalid<StockDocumentList>("kind", "kind is receipt, issue, transfer or legacy.");
        }

        if (filter.From is { } start && filter.To is { } end && end < start)
        {
            return Invalid<StockDocumentList>("to", "to is before from.");
        }

        var query = db.Documents.AsNoTracking();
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
            var date = await db.Documents.AsNoTracking()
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
                Outgoing = group.Count(movement => movement.Quantity < 0m),
                ZeroUnitCost = group.Count(movement => movement.UnitCost == 0m),
                ZeroOutgoing = group.Count(movement => movement.Quantity < 0m && movement.TotalCost == 0m),
            })
            .ToDictionaryAsync(total => total.Key, cancellationToken);

        var rows = page.Select(document =>
        {
            var total = totals.GetValueOrDefault(document.Id.Value);
            return new StockDocumentRow(
                Header(document),
                (document.Kind == StockMovementKinds.Transfer ? total?.Outgoing : total?.All) ?? 0,
                (document.Kind == StockMovementKinds.Receipt ? total?.ZeroUnitCost : total?.ZeroOutgoing) > 0);
        }).ToList();
        return Result.Success(new StockDocumentList(rows, found.Count > take ? page[^1].Id.Value : null));
    }

    public async Task<Result<StockDocumentDetail>> GetAsync(Guid id, CancellationToken cancellationToken)
    {
        var documentId = new StockDocumentId(id);
        var document = await db.Documents.AsNoTracking().SingleOrDefaultAsync(row => row.Id == documentId, cancellationToken);
        if (document is null)
        {
            return Result.Failure<StockDocumentDetail>(new Error("inventory.not_found", "No stock document has that id."));
        }

        var movements = db.Movements.AsNoTracking().Where(movement => movement.DocumentId == id);
        if (document.Kind == StockMovementKinds.Transfer)
        {
            // The incoming side repeats the product, the quantity and the cost.
            movements = movements.Where(movement => movement.Quantity < 0m);
        }

        var rows = await movements.OrderBy(movement => movement.LineNo).ToListAsync(cancellationToken);
        var currency = (await profiles.GetCurrentAsync(cancellationToken))?.BaseCurrency ?? new Currency("XXX");
        var sign = document.Kind is StockMovementKinds.Issue or StockMovementKinds.Transfer ? -1m : 1m;
        return Result.Success(new StockDocumentDetail(
            Header(document),
            [.. rows.Select((movement, index) => new StockDocumentLineView(
                index + 1,
                movement.ProductId,
                sign * movement.Quantity,
                movement.UnitCost,
                new Money(sign * movement.TotalCost, currency)))]));
    }

    private static StockDocumentHeader Header(StockDocument document) =>
        new(
            document.Id.Value,
            document.Kind,
            document.Number,
            document.DocumentDate,
            document.Status == StockDocumentStatus.Posted ? "posted" : "draft",
            document.WarehouseId.Value,
            document.TargetWarehouseId?.Value,
            document.Comment);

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
