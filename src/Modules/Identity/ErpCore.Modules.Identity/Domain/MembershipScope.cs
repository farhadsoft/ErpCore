using ErpCore.Infrastructure.Persistence;
using ErpCore.SharedKernel;

namespace ErpCore.Modules.Identity.Domain;

/// <summary>
/// A member's limit to some locations (GH #620). No row means no limit. Only the effective limit of the access snapshot counts: a
/// member who holds every permission is never limited, whatever this row says.
/// </summary>
internal sealed class MembershipScope : ITenantOwned
{
    // EF Core materializes the entity through this constructor and the private setters.
    private MembershipScope()
    {
    }

    public MembershipScope(TenantId tenantId, TenantMembershipId membershipId, bool restrictLocations)
    {
        TenantId = tenantId;
        MembershipId = membershipId;
        RestrictLocations = restrictLocations;
    }

    public TenantId TenantId { get; private set; }

    public TenantMembershipId MembershipId { get; private set; }

    /// <summary>Whether the member works only in their bound locations. With none bound, a limited member has no location.</summary>
    public bool RestrictLocations { get; set; }
}
