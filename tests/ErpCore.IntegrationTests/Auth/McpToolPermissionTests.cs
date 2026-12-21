using System.Net;
using System.Text;
using System.Text.Json;
using ErpCore.SharedKernel;

namespace ErpCore.IntegrationTests.Auth;

/// <summary>
/// The MCP endpoint authorizes a bearer token, not a permission, so a tool must ask for the permission its HTTP counterpart requires.
/// <c>list_roles</c> mirrors <c>GET /api/identity/roles</c>, which needs <c>identity.roles.read</c>.
/// </summary>
public sealed class McpToolPermissionTests(PostgresFixture postgres) : IAsyncLifetime, IClassFixture<PostgresFixture>
{
    private BffHarness _harness = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public ValueTask InitializeAsync()
    {
        _harness = new BffHarness(postgres);
        return _harness.InitializeAsync();
    }

    public async ValueTask DisposeAsync() => await _harness.DisposeAsync();

    [Fact]
    public async Task A_member_without_identity_roles_read_is_refused_by_the_mcp_tool()
    {
        var admin = $"mcpadmin-{Guid.NewGuid():N}@example.com";
        await _harness.SignUpAsync(admin, "Acme");
        await _harness.ConfirmAsync(admin);
        await _harness.LoginAsync(admin);

        // Taken before the invitation walk: that walk signs the invitee in on the harness's own client, so the administrator's
        // session there is replaced by the accountant's.
        var adminBearer = await AccessTokenAsync(_harness.Client);
        var adminBrowser = _harness.NewBrowser();
        await BffHarness.LoginAsync(adminBrowser, admin);

        // The Accountant role holds no Identity permission, so it fails the same check on both surfaces.
        var invited = $"mcpacct-{Guid.NewGuid():N}@example.com";
        Assert.Equal(HttpStatusCode.Created, (await _harness.InviteAsync(invited, ["Accountant"])).StatusCode);
        await _harness.AcceptInvitationAsync(invited);
        var accountant = _harness.NewBrowser();
        await BffHarness.LoginAsync(accountant, invited);

        // 1. The administrator reads the roles both ways: the tool and the endpoint it mirrors.
        var asAdmin = await CallToolAsync(adminBearer, "list_roles");
        Assert.False(asAdmin.IsError, $"the tool failed: {asAdmin.Payload}");
        Assert.Contains("Accountant", asAdmin.Text, StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.OK, (await adminBrowser.GetAsync("/api/identity/roles", Ct)).StatusCode);

        // 2. The accountant is refused by the endpoint…
        Assert.Equal(HttpStatusCode.Forbidden, (await accountant.GetAsync("/api/identity/roles", Ct)).StatusCode);

        // …and by the tool, which answers an error result carrying no role of the company.
        var asAccountant = await CallToolAsync(await AccessTokenAsync(accountant), "list_roles");
        Assert.True(asAccountant.IsError, $"the tool listed: {asAccountant.Payload}");
        Assert.DoesNotContain("Accountant", asAccountant.Text, StringComparison.Ordinal);
    }

    private async Task<(bool IsError, string Text, string Payload)> CallToolAsync(string bearer, string tool)
    {
        var client = _harness.Factory.CreateClient(new() { BaseAddress = new Uri(BffHarness.PublicOrigin) });

        using var initialize = new HttpRequestMessage(HttpMethod.Post, "/mcp")
        {
            Content = new StringContent(
                """{"jsonrpc":"2.0","id":1,"method":"initialize","params":{"protocolVersion":"2025-06-18","capabilities":{},"clientInfo":{"name":"tests","version":"1.0"}}}""",
                Encoding.UTF8,
                "application/json"),
        };
        initialize.Headers.Accept.ParseAdd("application/json");
        initialize.Headers.Accept.ParseAdd("text/event-stream");
        initialize.Headers.Authorization = new("Bearer", bearer);
        using var handshake = await client.SendAsync(initialize, Ct);
        Assert.Equal(HttpStatusCode.OK, handshake.StatusCode);
        var sessionId = handshake.Headers.TryGetValues("Mcp-Session-Id", out var ids) ? ids.First() : null;

        using var request = new HttpRequestMessage(HttpMethod.Post, "/mcp")
        {
            Content = new StringContent(
                JsonSerializer.Serialize(new { jsonrpc = "2.0", id = 2, method = "tools/call", @params = new { name = tool, arguments = new { } } }),
                Encoding.UTF8,
                "application/json"),
        };
        request.Headers.Accept.ParseAdd("application/json");
        request.Headers.Accept.ParseAdd("text/event-stream");
        request.Headers.Authorization = new("Bearer", bearer);
        if (sessionId is not null)
        {
            request.Headers.Add("Mcp-Session-Id", sessionId);
        }

        using var response = await client.SendAsync(request, Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync(Ct);

        // The transport may answer as plain JSON or as one server-sent event per line.
        var payload = body.StartsWith('{') ? body : body.Split('\n').Last(line => line.StartsWith("data: ", StringComparison.Ordinal))[6..];
        using var json = JsonDocument.Parse(payload);
        var result = json.RootElement.GetProperty("result");
        var text = result.TryGetProperty("content", out var content) && content.GetArrayLength() > 0
            ? content[0].GetProperty("text").GetString() ?? string.Empty
            : string.Empty;

        return (result.TryGetProperty("isError", out var isError) && isError.GetBoolean(), text, payload);
    }

    private async Task<string> AccessTokenAsync(HttpClient client)
    {
        var code = await _harness.AuthorizationCodeAsync(client, "openid email profile offline_access");
        var tokens = await _harness.RedeemAsync(code);
        Assert.Equal(HttpStatusCode.OK, tokens.StatusCode);
        return BffHarness.Json(await tokens.Content.ReadAsStringAsync(Ct)).GetProperty("access_token").GetString()!;
    }
}
