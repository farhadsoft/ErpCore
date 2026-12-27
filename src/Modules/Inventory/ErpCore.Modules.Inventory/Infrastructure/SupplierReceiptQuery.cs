using ErpCore.Modules.Inventory.Contracts;
using ErpCore.Modules.Inventory.Domain;
using Microsoft.EntityFrameworkCore;

namespace ErpCore.Modules.Inventory.Infrastructure;

/// <summary><see cref="ISupplierReceiptQuery"/>. A class of its own for the reason <see cref="GoodsReceiptDates"/> gives.</summary>
internal sealed class SupplierReceiptQuery(InventoryDbContext db) : ISupplierReceiptQuery
{
    public async Task<IReadOnlyList<SupplierReceipt>> ListAsync(Guid? supplierId, CancellationToken cancellationToken)
    {
        var rows = await db.Documents.AsNoTracking()
            .Where(document => document.Kind == StockMovementKinds.Receipt
                && document.Status == StockDocumentStatus.Posted
                && document.CancelledAt == null
                && (supplierId == null || document.SupplierId == supplierId))
            .Select(document => new
            {
                document.Id,
                document.SupplierId,
                document.SupplierName,
                document.Number,
                document.DocumentDate,
                document.PostedAt,
                document.WarehouseId,
                WarehouseName = db.Warehouses.Where(warehouse => warehouse.Id == document.WarehouseId).Select(warehouse => warehouse.Name).First(),
            })
            .ToListAsync(cancellationToken);

        var ids = rows.Select(row => row.Id.Value).ToList();
        var totals = await db.Movements.AsNoTracking()
            .Where(movement => movement.Kind == StockMovementKinds.Receipt && ids.Contains(movement.DocumentId))
            .GroupBy(movement => movement.DocumentId)
            .Select(group => new { DocumentId = group.Key, Total = group.Sum(movement => movement.TotalCost) })
            .ToDictionaryAsync(group => group.DocumentId, group => group.Total, cancellationToken);

        return
        [
            .. rows.Select(row => new SupplierReceipt(
                    row.Id.Value,
                    row.SupplierId,
                    row.SupplierName,
                    row.Number,
                    row.DocumentDate,
                    row.PostedAt ?? DateTimeOffset.MinValue,
                    row.WarehouseId.Value,
                    row.WarehouseName,
                    totals.GetValueOrDefault(row.Id.Value)))
                .OrderBy(receipt => receipt.PostedAt)
                .ThenBy(receipt => receipt.DocumentId),
        ];
    }
}
