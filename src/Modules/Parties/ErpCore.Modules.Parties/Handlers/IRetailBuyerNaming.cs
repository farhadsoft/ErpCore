namespace ErpCore.Modules.Parties.Handlers;

/// <summary>
/// Gives a shop's retail buyer its warehouse's current name: the one dependency <see cref="WarehouseHandlers"/> takes. It is public
/// for the same reason the handlers are (rule 4's handler exception).
/// </summary>
public interface IRetailBuyerNaming
{
    /// <summary>Nothing happens when the warehouse has no retail buyer or the name is already current.</summary>
    Task RefreshNameAsync(Guid warehouseId, CancellationToken cancellationToken);
}
