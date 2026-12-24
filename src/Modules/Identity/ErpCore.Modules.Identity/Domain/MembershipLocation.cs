using ErpCore.Infrastructure.Persistence;
using ErpCore.SharedKernel;

namespace ErpCore.Modules.Identity.Domain;

/// <summary>One location (a warehouse of the company) a limited member is bound to (GH #620).</summary>
internal sealed class MembershipLocation : ITenantOwned
{
    // EF Core materializes the entity through this constructor and the private setters.
    private MembershipLocation()
    {
    }

    public MembershipLocation(TenantId tenantId, TenantMembershipId membershipId, Guid warehouseId)
    {
        TenantId = tenantId;
        MembershipId = membershipId;
        WarehouseId = warehouseId;
    }

    public TenantId TenantId { get; private set; }

    public TenantMembershipId MembershipId { get; private set; }

    /// <summary>The id of an Inventory warehouse; a plain value, since a module has no key into another module's table.</summary>
    public Guid WarehouseId { get; private set; }
}
