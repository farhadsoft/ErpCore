using ErpCore.SharedKernel;

namespace ErpCore.Modules.Parties.Application;

/// <summary>The retail buyer of each shop: at most one customer record per company and warehouse.</summary>
internal interface IRetailBuyerService
{
    Task<IReadOnlyList<RetailBuyerView>> ListAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Creates, brings back or stops offering the warehouse's retail buyer. Success with null: there is none and none was asked for.
    /// </summary>
    Task<Result<RetailBuyerView?>> SetAsync(Guid warehouseId, bool offered, CancellationToken cancellationToken);
}

internal sealed record RetailBuyerView(Guid Id, string Name, Guid WarehouseId, bool Offered);
