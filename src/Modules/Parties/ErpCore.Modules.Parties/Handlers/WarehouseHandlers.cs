using ErpCore.Modules.Inventory.Contracts;
using Wolverine.Attributes;

// The attribute marks this assembly for Wolverine's handler scan; the host also names it in UseErpWolverine, as for Ledger.
[assembly: Wolverine.Attributes.WolverineModule]

namespace ErpCore.Modules.Parties.Handlers;

/// <summary>What Parties does when a warehouse changes. Public because Wolverine discovers public handlers only.</summary>
[WolverineHandler]
public static class WarehouseHandlers
{
    // The service saves by itself, and reads again when another write got there first.
    [NonTransactional]
    public static Task Handle(WarehouseRenamed message, IRetailBuyerNaming naming, CancellationToken cancellationToken) =>
        naming.RefreshNameAsync(message.WarehouseId, cancellationToken);

    // Decision 182: choosing the kind "Shop" is enough; nobody has to ask for the retail buyer separately.
    [NonTransactional]
    public static Task Handle(WarehouseBecameShop message, IRetailBuyerNaming naming, CancellationToken cancellationToken) =>
        naming.EnsureAsync(message.WarehouseId, cancellationToken);
}
