using ErpCore.Infrastructure.Authorization;
using ErpCore.Modules.Inventory.Domain;
using ErpCore.SharedKernel;

namespace ErpCore.Modules.Inventory.Infrastructure;

/// <summary>
/// What a member limited to some locations may do with stock (GH #620): the location of a document, a count or a movement is its
/// warehouse. A transfer belongs to both ends: a member of either sees it, only the source's member sends it and only the
/// target's member receives it (decision 124).
/// </summary>
internal static class InventoryScope
{
    /// <summary>A write that names a warehouse outside the member's locations.</summary>
    public static readonly Error OutOfScope = new(DataScopeMiddleware.OutOfScopeCode, "Outside your locations");

    /// <summary>The member's warehouses, typed for a query; only a restricted scope is filtered by them.</summary>
    public static List<WarehouseId> Warehouses(this DataScope scope) => [.. scope.WarehouseIds.Select(id => new WarehouseId(id))];

    /// <summary>The documents the member sees: those of their warehouses, and a transfer on its way to one of them.</summary>
    public static IQueryable<StockDocument> Seen(this IQueryable<StockDocument> documents, DataScope scope)
    {
        if (!scope.IsRestricted)
        {
            return documents;
        }

        var own = scope.Warehouses();
        var targets = own.ConvertAll(id => (WarehouseId?)id);
        return documents.Where(document => own.Contains(document.WarehouseId) || targets.Contains(document.TargetWarehouseId));
    }

    public static bool Sees(this DataScope scope, StockDocument document) =>
        scope.Allows(document.WarehouseId.Value) || (document.TargetWarehouseId is { } target && scope.Allows(target.Value));

    public static IQueryable<StockCount> Seen(this IQueryable<StockCount> counts, DataScope scope)
    {
        if (!scope.IsRestricted)
        {
            return counts;
        }

        var own = scope.Warehouses();
        return counts.Where(count => own.Contains(count.WarehouseId));
    }

    /// <summary>A movement is its own warehouse's: of a transfer, a member sees the side of their own warehouse.</summary>
    public static IQueryable<StockMovement> Seen(this IQueryable<StockMovement> movements, DataScope scope)
    {
        if (!scope.IsRestricted)
        {
            return movements;
        }

        var own = scope.Warehouses();
        return movements.Where(movement => own.Contains(movement.WarehouseId));
    }
}
