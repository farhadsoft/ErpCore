using ErpCore.Infrastructure.Persistence;
using ErpCore.SharedKernel;

namespace ErpCore.Modules.Identity.Domain;

/// <summary>A named bundle of permissions inside one company. It is not the framework's <c>IdentityRole</c>, which stays unused.</summary>
internal sealed class Role : ITenantOwned
{
    // EF Core materializes the entity through this constructor and the private setters.
    private Role()
    {
        Name = string.Empty;
    }

    public Role(TenantId tenantId, string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);

        Id = RoleId.New();
        TenantId = tenantId;
        Name = name;
    }

    public RoleId Id { get; private set; }

    public TenantId TenantId { get; private set; }

    public string Name { get; private set; }
}
