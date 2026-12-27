using ErpCore.SharedKernel;

namespace ErpCore.Modules.Inventory.Contracts;

/// <summary>
/// A warehouse's name changed, published after the change committed. It carries no name on purpose: a consumer reads the current one
/// (<c>IWarehouseQuery.GetNamesAsync</c>), so events delivered in any order end with the newest name.
/// </summary>
public sealed record WarehouseRenamed(Guid WarehouseId, TenantId TenantId, Guid? ActorUserId) : ICompanyEvent;
