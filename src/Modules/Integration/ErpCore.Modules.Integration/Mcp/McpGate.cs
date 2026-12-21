using ErpCore.Infrastructure.Authorization;
using ErpCore.Infrastructure.Tenancy;
using ModelContextProtocol;

namespace ErpCore.Modules.Integration.Mcp;

/// <summary>
/// The one check every MCP tool runs before it touches data. A tool missing from <see cref="McpToolPermissions"/> is refused rather
/// than allowed, so forgetting the entry fails closed, and the check itself is the resolver the endpoint policy uses.
/// </summary>
internal static class McpGate
{
    public static async Task RequireAsync(
        ITenantAccessResolver access,
        TenantContext tenant,
        string tool,
        CancellationToken cancellationToken)
    {
        if (!McpToolPermissions.All.TryGetValue(tool, out var permission)
            || !await AuthorizationSetup.HasPermissionAsync(access, tenant, permission, cancellationToken))
        {
            throw new McpException("You do not have permission to call this tool.");
        }
    }
}
