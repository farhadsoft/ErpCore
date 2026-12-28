namespace ErpCore.Modules.Parties.Handlers;

/// <summary>
/// What a change of a warehouse asks of its retail buyer: the one dependency <see cref="WarehouseHandlers"/> takes. It is public
/// for the same reason the handlers are (rule 4's handler exception).
/// </summary>
public interface IRetailBuyerNaming
{
    /// <summary>Nothing happens when the warehouse has no retail buyer or the name is already current.</summary>
    Task RefreshNameAsync(Guid warehouseId, CancellationToken cancellationToken);

    /// <summary>
    /// Makes the warehouse's retail buyer. A buyer that exists stays as it is, so one the company switched off is not brought back.
    /// </summary>
    Task EnsureAsync(Guid warehouseId, CancellationToken cancellationToken);
}
