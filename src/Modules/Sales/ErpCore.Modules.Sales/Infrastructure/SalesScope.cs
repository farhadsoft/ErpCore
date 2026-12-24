using ErpCore.Infrastructure.Authorization;
using ErpCore.SharedKernel;

namespace ErpCore.Modules.Sales.Infrastructure;

/// <summary>
/// What a member limited to some locations may do with a sales document (GH #620): the shop of a document is its warehouse, and a
/// document without one belongs to no shop, so a limited member neither sees nor writes it.
/// </summary>
internal static class SalesScope
{
    /// <summary>A write that names a warehouse outside the member's locations, or none.</summary>
    public static readonly Error OutOfScope = new(DataScopeMiddleware.OutOfScopeCode, "Outside your locations");

    public static async ValueTask<bool> SeesAsync(this IDataScope dataScope, Guid? warehouseId, CancellationToken cancellationToken)
    {
        var scope = await dataScope.GetAsync(cancellationToken);
        return !scope.IsRestricted || (warehouseId is { } id && scope.Allows(id));
    }
}
