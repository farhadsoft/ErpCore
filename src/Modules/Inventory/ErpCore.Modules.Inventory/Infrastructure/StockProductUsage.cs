using ErpCore.Modules.Catalog.Contracts;
using Microsoft.EntityFrameworkCore;

namespace ErpCore.Modules.Inventory.Infrastructure;

/// <summary>
/// A product is used by stock once it moved or is on a count. A draft count, receipt or transfer counts too: its lines keep a quantity without a unit, so
/// it would be read in the new one. Removing the line releases the product.
/// </summary>
internal sealed class StockProductUsage(InventoryDbContext db) : IProductUsageQuery
{
    public async Task<bool> IsUsedAsync(Guid productId, CancellationToken cancellationToken) =>
        await db.Movements.AnyAsync(movement => movement.ProductId == productId, cancellationToken)
        || await db.CountLines.AnyAsync(line => line.ProductId == productId, cancellationToken)
        || await db.DraftLines.AnyAsync(line => line.ProductId == productId, cancellationToken);
}
