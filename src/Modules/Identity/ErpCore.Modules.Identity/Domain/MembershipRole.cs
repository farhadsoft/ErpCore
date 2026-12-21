using ErpCore.Infrastructure.Persistence;
using ErpCore.SharedKernel;

namespace ErpCore.Modules.Identity.Domain;

/// <summary>The link that gives a member a role. The tenant is repeated here so the row can carry its own policy.</summary>
internal sealed class MembershipRole : ITenantOwned
{
    // EF Core materializes the entity through this constructor and the private setters.
    private MembershipRole()
    {
    }

    public MembershipRole(TenantId tenantId, TenantMembershipId membershipId, RoleId roleId)
    {
        TenantId = tenantId;
        MembershipId = membershipId;
        RoleId = roleId;
    }

    public TenantId TenantId { get; private set; }

    public TenantMembershipId MembershipId { get; private set; }

    public RoleId RoleId { get; private set; }
}
