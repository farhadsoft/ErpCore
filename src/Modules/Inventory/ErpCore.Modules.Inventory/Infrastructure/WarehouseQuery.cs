using ErpCore.Modules.Inventory.Contracts;
using ErpCore.Modules.Inventory.Domain;
using Microsoft.EntityFrameworkCore;

namespace ErpCore.Modules.Inventory.Infrastructure;

/// <summary>Warehouse labels and the active warehouses for readers in other modules; row-level security keeps the read inside the current company.</summary>
internal sealed class WarehouseQuery(InventoryDbContext db) : IWarehouseQuery
{
    public async Task<IReadOnlyDictionary<Guid, string>> GetNamesAsync(
        IReadOnlyCollection<Guid> ids,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(ids);
        if (ids.Count == 0)
        {
            return new Dictionary<Guid, string>();
        }

        var wanted = ids.Select(id => new WarehouseId(id)).ToArray();
        return await db.Warehouses
            .AsNoTracking()
            .Where(warehouse => wanted.Contains(warehouse.Id))
            .ToDictionaryAsync(warehouse => warehouse.Id.Value, warehouse => warehouse.Name, cancellationToken);
    }

    public async Task<IReadOnlyList<Guid>> ListActiveIdsAsync(CancellationToken cancellationToken) =>
        await db.Warehouses
            .AsNoTracking()
            .Where(warehouse => warehouse.IsActive)
            .Select(warehouse => warehouse.Id.Value)
            .ToListAsync(cancellationToken);
}
