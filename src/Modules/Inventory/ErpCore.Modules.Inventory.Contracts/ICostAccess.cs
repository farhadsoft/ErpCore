namespace ErpCore.Modules.Inventory.Contracts;

/// <summary>
/// The one question every answer that carries a cost asks: may this caller see it (<see cref="InventoryPermissions.CostRead"/> in the
/// current company). Without it a cost value is absent or null, never zero. Services and events keep cost; only answers drop it.
/// </summary>
public interface ICostAccess
{
    /// <summary>Asked once per request; no company or no user means no.</summary>
    Task<bool> CanReadAsync(CancellationToken cancellationToken);
}
