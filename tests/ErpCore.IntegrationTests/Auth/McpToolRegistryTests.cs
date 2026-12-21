using System.Reflection;
using ErpCore.Modules.Identity.Contracts;
using ErpCore.Modules.Integration;
using ErpCore.Modules.Integration.Mcp;
using ModelContextProtocol.Server;

namespace ErpCore.IntegrationTests.Auth;

/// <summary>
/// The MCP tool set and the permission each tool requires, pinned the way the <c>[TenantGlobal]</c> set is pinned: a new tool must
/// add its entry to <c>McpToolPermissions</c> and its line here, and a tool without an entry is refused at runtime by the gate.
/// </summary>
public sealed class McpToolRegistryTests
{
    [Fact]
    public void Every_advertised_mcp_tool_declares_the_permission_it_requires()
    {
        // Every method the SDK can register as a tool: static or instance, and named explicitly. The SDK falls back to the method
        // name when Name is null, so an unnamed attribute must fail here instead of slipping past the comparison.
        var tools = typeof(IntegrationModule).Assembly.GetTypes()
            .SelectMany(type => type.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance))
            .Select(method => (Method: method, Attribute: method.GetCustomAttribute<McpServerToolAttribute>()))
            .Where(tool => tool.Attribute is not null)
            .ToList();

        Assert.NotEmpty(tools);
        Assert.All(tools, tool => Assert.False(
            string.IsNullOrWhiteSpace(tool.Attribute!.Name),
            $"{tool.Method.DeclaringType?.Name}.{tool.Method.Name} advertises a default name; give it an explicit [McpServerTool(Name = ...)]"));

        var advertised = tools
            .Select(tool => tool.Attribute!.Name!)
            .Order(StringComparer.Ordinal)
            .ToArray();

        Assert.Equal(["list_roles"], advertised);
        Assert.Equal(advertised, McpToolPermissions.All.Keys.Order(StringComparer.Ordinal).ToArray());
        Assert.All(McpToolPermissions.All.Values, permission => Assert.False(string.IsNullOrWhiteSpace(permission)));
        Assert.Equal(IdentityPermissions.RolesRead, McpToolPermissions.All["list_roles"]);
    }
}
