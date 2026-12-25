using ErpCore.Infrastructure.Tenancy;
using ErpCore.Modules.Catalog.Contracts;
using ErpCore.Modules.Inventory.Contracts;
using ErpCore.Modules.Inventory.Domain;
using ErpCore.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace ErpCore.Modules.Inventory.Infrastructure;

/// <summary>The <see cref="ICharacteristicLines"/>: the posting's own rules, asked before there is a posting.</summary>
internal sealed class CharacteristicLines(
    InventoryDbContext db,
    ITenantContext tenant,
    IProductCharacteristics characteristics) : ICharacteristicLines
{
    public async Task<Error?> RefusalAsync(IReadOnlyList<CharacteristicLine> lines, CancellationToken cancellationToken)
    {
        var useCharacteristics = await db.Settings.AnyAsync(settings => settings.UseCharacteristics, cancellationToken);
        return await CharacteristicRules.RefusalAsync(
            characteristics,
            useCharacteristics,
            [.. lines.Select(line => new NamedLine(line.ProductId, line.CharacteristicId, Inbound: false, MayLeaveOut: false))],
            cancellationToken);
    }

    public async Task<IReadOnlyList<CharacteristicQuantity>> InWarehouseAsync(
        Guid warehouseId,
        IReadOnlyCollection<Guid> productIds,
        CancellationToken cancellationToken)
    {
        if (tenant.Current is not { } tenantId || productIds.Count == 0)
        {
            return [];
        }

        var wanted = productIds.Distinct().ToArray();
        var warehouse = new WarehouseId(warehouseId);
        var newState = StockStateId.BuiltInNew(tenantId);
        var rows = await db.BalanceParts.AsNoTracking()
            .Where(part => part.WarehouseId == warehouse && wanted.Contains(part.ProductId) && part.StateId == newState
                && part.CharacteristicId != null && part.Quantity != 0)
            .Select(part => new { part.ProductId, part.CharacteristicId, part.Quantity })
            .ToListAsync(cancellationToken);
        return [.. rows.Select(row => new CharacteristicQuantity(row.ProductId, row.CharacteristicId!.Value, row.Quantity))];
    }
}
