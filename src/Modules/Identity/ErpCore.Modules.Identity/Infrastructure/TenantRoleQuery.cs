using ErpCore.Modules.Identity.Application;
using ErpCore.Modules.Identity.Contracts;

namespace ErpCore.Modules.Identity.Infrastructure;

/// <summary>The roles of the current company, as the module publishes them.</summary>
internal sealed class TenantRoleQuery(IMemberAdmin members) : ITenantRoleQuery
{
    public async Task<IReadOnlyList<TenantRole>> ListAsync(CancellationToken cancellationToken)
    {
        var roles = await members.RolesAsync(cancellationToken);
        return [.. roles.Select(role => new TenantRole(role.Id, role.Name, role.Permissions))];
    }
}
