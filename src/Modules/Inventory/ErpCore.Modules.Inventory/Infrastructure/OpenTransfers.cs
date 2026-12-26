using ErpCore.Infrastructure.Authorization;
using ErpCore.Modules.Inventory.Application;
using ErpCore.Modules.Inventory.Contracts;
using ErpCore.Modules.Inventory.Domain;
using ErpCore.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace ErpCore.Modules.Inventory.Infrastructure;

/// <summary>
/// What is on the way to and from a warehouse, for whoever counts it (decision 57): goods not yet received are in no warehouse's
/// book quantity, so a count of the shelf may differ by them. It says so and blocks nothing.
/// </summary>
internal static class OpenTransfers
{
    /// <summary>
    /// One row per open transfer and product, of the named products or of all when none is named. A member limited to locations
    /// gets only the transfers that touch their own. No cost is read into the answer.
    /// </summary>
    public static async Task<IReadOnlyList<OpenTransferView>> OpenTransfersOfAsync(
        this InventoryDbContext db,
        DataScope scope,
        Guid warehouseId,
        IReadOnlyCollection<Guid> productIds,
        CancellationToken cancellationToken)
    {
        var warehouse = new WarehouseId(warehouseId);
        var documents = await db.Documents.AsNoTracking()
            .Seen(scope)
            .Where(document => document.TransitState == StockTransitStates.Open
                && (document.WarehouseId == warehouse || document.TargetWarehouseId == warehouse))
            .Select(document => new { document.Id, document.Number, document.WarehouseId, document.TargetWarehouseId })
            .ToListAsync(cancellationToken);
        if (documents.Count == 0)
        {
            return [];
        }

        var ids = documents.Select(document => document.Id).ToList();
        var movementDocumentIds = ids.Select(id => id.Value).ToList();
        var movements = db.Movements.AsNoTracking()
            .Where(movement => movementDocumentIds.Contains(movement.DocumentId)
                && movement.Kind == StockMovementKinds.Transfer
                && movement.Quantity < 0m);
        if (productIds.Count > 0)
        {
            var named = productIds.Distinct().ToList();
            movements = movements.Where(movement => named.Contains(movement.ProductId));
        }

        var sent = await movements
            .Select(movement => new { movement.Id, movement.DocumentId, movement.ProductId, movement.Quantity })
            .ToListAsync(cancellationToken);
        var done = await (
                from row in db.TransferReceiptLines.AsNoTracking()
                join receipt in db.TransferReceipts.AsNoTracking() on row.ReceiptId equals receipt.Id
                where ids.Contains(receipt.DocumentId) && row.SentMovementId != null
                select new { row.SentMovementId, row.Outcome, row.Quantity })
            .ToListAsync(cancellationToken);
        var byLine = done.ToLookup(row => row.SentMovementId!.Value, row => (row.Outcome, row.Quantity));
        var headers = documents.ToDictionary(document => document.Id.Value);

        return
        [
            .. sent
                .Select(line =>
                {
                    var progress = SentLineProgress.Of(byLine[line.Id]);
                    return new { line.DocumentId, line.ProductId, Open = -line.Quantity - progress.Closed, progress.GoingBack };
                })
                .Where(line => line.Open > 0m)
                .GroupBy(line => new { line.DocumentId, line.ProductId })
                .Select(group =>
                {
                    var document = headers[group.Key.DocumentId];
                    var comingHere = document.TargetWarehouseId == warehouse;
                    return new OpenTransferView(
                        group.Key.DocumentId,
                        document.Number,
                        comingHere ? OpenTransferView.ToWarehouse : OpenTransferView.FromWarehouse,
                        comingHere ? document.WarehouseId.Value : document.TargetWarehouseId!.Value.Value,
                        group.Key.ProductId,
                        group.Sum(line => line.Open),
                        group.Sum(line => line.GoingBack));
                })
                .OrderBy(row => row.Number, StringComparer.Ordinal)
                .ThenBy(row => row.ProductId),
        ];
    }
}
