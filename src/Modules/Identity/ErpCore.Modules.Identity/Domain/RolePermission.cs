using ErpCore.Infrastructure.Persistence;
using ErpCore.SharedKernel;

namespace ErpCore.Modules.Identity.Domain;

/// <summary>One permission granted by a role; <c>*</c> grants every permission.</summary>
internal sealed class RolePermission : ITenantOwned
{
    // EF Core materializes the entity through this constructor and the private setters.
    private RolePermission()
    {
        Permission = string.Empty;
    }

    public RolePermission(TenantId tenantId, RoleId roleId, string permission)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(permission);

        TenantId = tenantId;
        RoleId = roleId;
        Permission = permission;
    }

    public TenantId TenantId { get; private set; }

    public RoleId RoleId { get; private set; }

    public string Permission { get; private set; }
}
