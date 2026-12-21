using System.ComponentModel;
using ErpCore.Infrastructure.Authorization;
using ErpCore.Infrastructure.Tenancy;
using ErpCore.Modules.Identity.Contracts;
using ModelContextProtocol.Server;

namespace ErpCore.Modules.Integration.Mcp;

/// <summary>
/// The tools an MCP client may call. They see only the tenant of the bearer token that reached the endpoint: the tenant middleware
/// and row-level security do the rest, so a tool never needs a tenant parameter.
/// </summary>
[McpServerToolType]
internal sealed class TenantTools
{
    /// <remarks>
    /// The endpoint authorizes a bearer token, not a permission, so every tool goes through <see cref="McpGate"/> first: it looks the
    /// tool up in <see cref="McpToolPermissions"/> and asks the resolver the endpoint policy uses for that permission.
    /// </remarks>
    [McpServerTool(Name = "list_roles")]
    [Description("The roles of the current company, with the permissions each one grants.")]
    public static async Task<IReadOnlyList<TenantRole>> ListRolesAsync(
        ITenantRoleQuery roles,
        ITenantAccessResolver access,
        TenantContext tenant,
        CancellationToken cancellationToken)
    {
        await McpGate.RequireAsync(access, tenant, "list_roles", cancellationToken);
        return await roles.ListAsync(cancellationToken);
    }
}
