using ErpCore.Modules.Inventory.Application.OpeningFile;
using ErpCore.Modules.Inventory.Contracts;
using ErpCore.Modules.Inventory.Domain;
using ErpCore.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace ErpCore.Modules.Inventory.Infrastructure;

/// <summary>
/// The stock of an opening file, for <see cref="OpeningStockImportService"/>, which owns the transaction. Its steps run in the order of
/// every other posting: the balance locks of the whole file first, sorted by warehouse and then product, then the reads that decide, and
/// the document numbers last. A number taken before a lock would deadlock with a posting that holds the lock and waits for the number.
/// </summary>
internal sealed partial class StockPostingService
{
    /// <summary>
    /// Locks the balances of the rows, one per warehouse and product. A row without stock is locked only when the balance exists: a lock
    /// creates the balance it does not find, and such a row must not leave an empty one behind.
    /// </summary>
    internal async Task<IReadOnlyDictionary<(Guid Warehouse, Guid Product), StockBalance>> LockOpeningAsync(
        IReadOnlyList<OpeningFileRow> rows,
        TenantId tenantId,
        CancellationToken cancellationToken)
    {
        var known = new HashSet<(Guid Warehouse, Guid Product)>();
        if (rows.Where(row => row.Quantity == 0).ToList() is { Count: > 0 } empty)
        {
            var warehouses = empty.Select(row => new WarehouseId(row.Pair.Warehouse)).Distinct().ToList();
            var products = empty.Select(row => row.Pair.Product).Distinct().ToList();
            var found = await db.Balances.AsNoTracking()
                .Where(balance => warehouses.Contains(balance.WarehouseId) && products.Contains(balance.ProductId))
                .Select(balance => new { balance.WarehouseId, balance.ProductId })
                .ToListAsync(cancellationToken);
            known.UnionWith(found.Select(balance => (balance.WarehouseId.Value, balance.ProductId)));
        }

        // The same order as every posting takes them (Touched).
        return await LockAsync(
            [
                .. rows.Where(row => row.Quantity > 0 || known.Contains(row.Pair))
                    .Select(row => row.Pair)
                    .OrderBy(pair => pair.Warehouse)
                    .ThenBy(pair => pair.Product),
            ],
            tenantId,
            cancellationToken);
    }

    /// <summary>
    /// The live openings of the rows' warehouses and the pairs with any other movement. What a document's other products did counts too, so
    /// a row can say whether its document can still be cancelled.
    /// </summary>
    internal async Task<OpeningStockState> OpeningStateAsync(IReadOnlyList<OpeningFileRow> rows, CancellationToken cancellationToken)
    {
        var warehouses = rows.Select(row => new WarehouseId(row.Pair.Warehouse)).Distinct().ToList();
        var documents = await db.Documents.AsNoTracking()
            .Where(document => document.Kind == StockMovementKinds.Opening && warehouses.Contains(document.WarehouseId))
            .Select(document => new { document.Id, document.Number, document.ReversalDocumentId, document.CancelledAt })
            .ToListAsync(cancellationToken);
        var live = documents.Where(document => document.CancelledAt is null).ToDictionary(document => document.Id.Value, document => document.Number);
        var liveIds = live.Keys.ToList();

        var opened = await db.Movements.AsNoTracking()
            .Where(movement => liveIds.Contains(movement.DocumentId))
            .Select(movement => new { movement.DocumentId, movement.WarehouseId, movement.ProductId, movement.Quantity, movement.UnitCost })
            .ToListAsync(cancellationToken);
        var openings = opened.ToDictionary(
            movement => (movement.WarehouseId.Value, movement.ProductId),
            movement => new LiveOpening(movement.DocumentId, live[movement.DocumentId], movement.Quantity, movement.UnitCost));

        // A cancelled opening and its reversal took each other back and count for nothing, as in MovedAsync.
        List<Guid> openingIds =
        [
            .. documents.Select(document => document.Id.Value),
            .. documents.Where(document => document.ReversalDocumentId is not null).Select(document => document.ReversalDocumentId!.Value),
        ];
        var products = rows.Select(row => row.Pair.Product).Concat(opened.Select(movement => movement.ProductId)).Distinct().ToList();
        var moved = await db.Movements.AsNoTracking()
            .Where(movement => warehouses.Contains(movement.WarehouseId)
                && products.Contains(movement.ProductId)
                && !openingIds.Contains(movement.DocumentId))
            .Select(movement => new { movement.WarehouseId, movement.ProductId })
            .Distinct()
            .ToListAsync(cancellationToken);

        return new OpeningStockState(openings, moved.Select(movement => (movement.WarehouseId.Value, movement.ProductId)).ToHashSet());
    }

    /// <summary>
    /// Posts one opening document per warehouse, in the order the file first names them and with its rows as lines. The rows are new ones
    /// whose balances are locked. Adds the headers, movements and balances to the context and returns the events; nothing is saved here.
    /// </summary>
    internal async Task<Result<(IReadOnlyList<OpeningFileDocument> Documents, IReadOnlyList<StockMoved> Events)>> PostOpeningFileAsync(
        IReadOnlyList<OpeningFileRow> rows,
        IReadOnlyDictionary<(Guid Warehouse, Guid Product), StockBalance> balances,
        OpeningFilePosting posting,
        CancellationToken cancellationToken)
    {
        var documents = new List<OpeningFileDocument>();
        var events = new List<StockMoved>(rows.Count);
        var occurredAt = new DateTimeOffset(posting.AsOf.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);
        foreach (var lines in rows.GroupBy(row => row.Pair.Warehouse))
        {
            // Opening stock is numbered in the year it is posted in, whatever its date.
            var number = await TakeNumberAsync(
                StockDocumentSeries.Of(StockMovementKinds.Opening),
                CompanyTime.Today(posting.Now, posting.TimeZone).Year,
                cancellationToken);
            if (number.IsFailure)
            {
                return Result.Failure<(IReadOnlyList<OpeningFileDocument>, IReadOnlyList<StockMoved>)>(number.Error!);
            }

            var id = StockDocumentId.New();
            var warehouse = new WarehouseId(lines.Key);
            var lineNo = 0;
            var total = 0m;
            foreach (var row in lines)
            {
                var balance = balances[row.Pair];
                var (after, cost) = StockCosting.Receive(balance.State, row.Quantity, row.UnitCost);
                balance.Apply(after);
                total += cost;

                var movement = StockMovement.Create(
                    posting.TenantId,
                    id.Value,
                    ++lineNo,
                    StockMovementKinds.Opening,
                    warehouse,
                    row.Pair.Product,
                    row.Quantity,
                    row.UnitCost,
                    cost,
                    occurredAt,
                    posting.AsOf,
                    sourceKey: null,
                    tenant.UserId);
                db.Movements.Add(movement);
                events.Add(new StockMoved(
                    movement.Id.Value,
                    posting.TenantId,
                    id.Value,
                    movement.Kind,
                    warehouse.Value,
                    movement.ProductId,
                    movement.Quantity,
                    new Money(cost, posting.Currency),
                    occurredAt,
                    SourceKey: null,
                    tenant.UserId,
                    posting.AsOf));
            }

            db.Documents.Add(StockDocument.CreatePosted(
                id,
                posting.TenantId,
                StockMovementKinds.Opening,
                number.Value,
                posting.AsOf,
                warehouse,
                targetWarehouseId: null,
                tenant.UserId,
                posting.Now,
                posting.EmployeeId,
                posting.EmployeeName,
                supplierId: null,
                supplierName: null,
                supplierDocumentNumber: null,
                comment: null));
            documents.Add(new OpeningFileDocument(id.Value, number.Value, warehouse.Value, lines.First().Warehouse!.Code, lineNo, total));
        }

        return Result.Success<(IReadOnlyList<OpeningFileDocument>, IReadOnlyList<StockMoved>)>((documents, events));
    }
}

/// <summary>What the documents of one opening file share.</summary>
internal sealed record OpeningFilePosting(
    TenantId TenantId,
    Currency Currency,
    string TimeZone,
    DateOnly AsOf,
    DateTimeOffset Now,
    Guid EmployeeId,
    string EmployeeName);
