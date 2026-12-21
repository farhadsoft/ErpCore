using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using ErpCore.SharedKernel;
using Npgsql;

namespace ErpCore.IntegrationTests.Auth;

/// <summary>
/// Phase 2's "done when": two companies exist and a member of the first can reach nothing of the second — not through the API, not
/// through MCP, and not through a direct connection with the runtime role.
/// </summary>
public sealed class TwoTenantIsolationTests(PostgresFixture postgres) : IAsyncLifetime, IClassFixture<PostgresFixture>
{
    private BffHarness _harness = null!;

    private string _alice = null!;

    private string _bob = null!;

    private TenantId _companyA;

    private TenantId _companyB;

    private HttpClient _bobBrowser = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static readonly string[] AdminRole = ["Admin"];

    public async ValueTask InitializeAsync()
    {
        _harness = new BffHarness(postgres);
        await _harness.InitializeAsync();

        _alice = $"alice-{Guid.NewGuid():N}@example.com";
        _bob = $"bob-{Guid.NewGuid():N}@example.com";
        _companyA = await _harness.SignUpAsync(_alice, "Company A");
        _companyB = await _harness.SignUpAsync(_bob, "Company B");
        await _harness.ConfirmAsync(_alice);
        await _harness.ConfirmAsync(_bob);
        await _harness.LoginAsync(_alice);
        _bobBrowser = _harness.NewBrowser();
        await BffHarness.LoginAsync(_bobBrowser, _bob);
    }

    public async ValueTask DisposeAsync()
    {
        _bobBrowser.Dispose();
        await _harness.DisposeAsync();
    }

    [Fact]
    public async Task Nothing_of_one_company_is_reachable_from_the_other()
    {
        // 1. The members of A are Alice alone.
        var aliceSees = await MembersAsync(_harness.Client);
        Assert.Equal([_alice], aliceSees.Select(member => member.Email));

        // 2. A cannot change Bob's roles: an id from another company is a 404, not a 403 that would confirm it.
        var bobMembership = (await MembersAsync(_bobBrowser)).Single(member => member.Email == _bob);
        var foreign = await BffHarness.PutJsonAsync(
            _harness.Client,
            $"/api/identity/members/{bobMembership.Id}/roles",
            new { roles = AdminRole });
        Assert.Equal(HttpStatusCode.NotFound, foreign.StatusCode);

        // 3. The two companies share no role, not even by id.
        var rolesA = await RolesAsync(_harness.Client);
        var rolesB = await RolesAsync(_bobBrowser);
        Assert.NotEmpty(rolesA);
        Assert.Empty(rolesA.Select(role => role.Id).Intersect(rolesB.Select(role => role.Id)));

        // 4. MCP: A's bearer sees A's roles; no bearer and a cookie alone are refused.
        var bearer = await AccessTokenAsync();
        var listed = await CallToolAsync(bearer, "list_roles", new { });
        Assert.All(listed, name => Assert.Contains(name, rolesA.Select(role => role.Name)));
        Assert.DoesNotContain(rolesB.Select(role => role.Name).Except(rolesA.Select(role => role.Name)), name => listed.Contains(name));

        Assert.Equal(HttpStatusCode.Unauthorized, (await McpInitializeAsync(bearer: null)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await McpInitializeAsync(bearer: null, cookieClient: _harness.Client)).StatusCode);

        // 5. The runtime role sees nothing of B with A set, and cannot write into B.
        await using var asA = await TestDatabase.OpenAppConnectionAsync(postgres.AppConnectionString, _companyA, Ct, userId: Guid.Parse((await AliceAsync()).GetProperty("userId").GetString()!));
        Assert.Equal(0, await TestDatabase.CountAsync(asA, $"SELECT count(*) FROM identity.tenant_roles WHERE tenant_id = '{_companyB.Value}'", Ct));
        Assert.Equal(0, await TestDatabase.CountAsync(asA, $"SELECT count(*) FROM identity.tenant_memberships WHERE tenant_id = '{_companyB.Value}'", Ct));
        var refused = await Assert.ThrowsAsync<PostgresException>(() => TestDatabase.ExecuteAsync(
            asA,
            $"INSERT INTO identity.tenant_roles (id, tenant_id, name) VALUES ('{Guid.NewGuid()}', '{_companyB.Value}', 'Intruder')",
            Ct));
        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, refused.SqlState);

        // 6. Switching A's session to B is refused by the token server.
        var switched = await _harness.SwitchAsync(_companyB);
        Assert.Equal(HttpStatusCode.Forbidden, switched.StatusCode);
        Assert.Equal(_companyA.Value, (await AliceAsync()).GetProperty("tenantId").GetGuid());
    }

    private async Task<JsonElement> AliceAsync() => await _harness.UserAsync();

    private static async Task<List<(Guid Id, string Email)>> MembersAsync(HttpClient client)
    {
        var members = await client.GetFromJsonAsync<JsonElement>("/api/identity/members", Ct);
        return [.. members.EnumerateArray().Select(member => (member.GetProperty("membershipId").GetGuid(), member.GetProperty("email").GetString()!))];
    }

    private static async Task<List<(Guid Id, string Name)>> RolesAsync(HttpClient client)
    {
        var roles = await client.GetFromJsonAsync<JsonElement>("/api/identity/roles", Ct);
        return [.. roles.EnumerateArray().Select(role => (role.GetProperty("id").GetGuid(), role.GetProperty("name").GetString()!))];
    }

    /// <summary>A bearer token for Alice, through the public test client (PKCE) of the harness.</summary>
    private async Task<string> AccessTokenAsync()
    {
        var code = await _harness.AuthorizationCodeAsync();
        var tokens = await _harness.RedeemAsync(code);
        Assert.Equal(HttpStatusCode.OK, tokens.StatusCode);
        return BffHarness.Json(await tokens.Content.ReadAsStringAsync(Ct)).GetProperty("access_token").GetString()!;
    }

    private async Task<HttpResponseMessage> McpInitializeAsync(string? bearer, HttpClient? cookieClient = null)
    {
        var client = cookieClient ?? _harness.Factory.CreateClient(new() { BaseAddress = new Uri(BffHarness.PublicOrigin) });
        var request = new HttpRequestMessage(HttpMethod.Post, "/mcp")
        {
            Content = new StringContent(
                """{"jsonrpc":"2.0","id":1,"method":"initialize","params":{"protocolVersion":"2025-06-18","capabilities":{},"clientInfo":{"name":"tests","version":"1.0"}}}""",
                Encoding.UTF8,
                "application/json"),
        };
        request.Headers.Accept.ParseAdd("application/json");
        request.Headers.Accept.ParseAdd("text/event-stream");
        if (bearer is not null)
        {
            request.Headers.Authorization = new("Bearer", bearer);
        }

        return await client.SendAsync(request, Ct);
    }

    /// <summary>Initializes an MCP session with the bearer and calls one tool; returns the role names the tool listed.</summary>
    private async Task<List<string>> CallToolAsync(string bearer, string tool, object arguments)
    {
        var client = _harness.Factory.CreateClient(new() { BaseAddress = new Uri(BffHarness.PublicOrigin) });
        using var initialize = await McpInitializeAsync(bearer, client);
        Assert.Equal(HttpStatusCode.OK, initialize.StatusCode);
        var sessionId = initialize.Headers.TryGetValues("Mcp-Session-Id", out var ids) ? ids.First() : null;

        var request = new HttpRequestMessage(HttpMethod.Post, "/mcp")
        {
            Content = new StringContent(
                JsonSerializer.Serialize(new { jsonrpc = "2.0", id = 2, method = "tools/call", @params = new { name = tool, arguments } }),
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
        var payload = body.StartsWith('{') ? body : (body.Split('\n').Last(line => line.StartsWith("data: ", StringComparison.Ordinal))[6..]);
        using var json = JsonDocument.Parse(payload);
        var content = json.RootElement.GetProperty("result").GetProperty("content")[0].GetProperty("text").GetString();
        using var listed = JsonDocument.Parse(content!);
        return [.. listed.RootElement.EnumerateArray().Select(role => role.GetProperty("name").GetString()!)];
    }
}
