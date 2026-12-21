using ErpCore.Modules.Identity.Contracts;

namespace ErpCore.Modules.Integration.Mcp;

/// <summary>
/// The permission every MCP tool requires, keyed by the name the tool advertises. The endpoint authorizes a bearer token, not a
/// permission, so this map is where a tool's permission lives: <see cref="McpGate"/> refuses a tool that has no entry, and a test
/// pins the keys to the registered tools, so a new tool cannot ship ungated.
/// </summary>
internal static class McpToolPermissions
{
    public static IReadOnlyDictionary<string, string> All { get; } = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["list_roles"] = IdentityPermissions.RolesRead,
    };
}
