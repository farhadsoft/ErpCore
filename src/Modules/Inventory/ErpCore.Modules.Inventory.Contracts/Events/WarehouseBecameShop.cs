using ErpCore.SharedKernel;

namespace ErpCore.Modules.Inventory.Contracts;

/// <summary>
/// A warehouse became a shop: it was created with that kind, or its kind was changed to it. Published after the change committed.
/// </summary>
public sealed record WarehouseBecameShop(Guid WarehouseId, TenantId TenantId, Guid? ActorUserId) : ICompanyEvent;
