using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;

namespace ErpCore.IntegrationTests.Auth;

/// <summary>
/// A token is accepted from the <c>Authorization</c> header only, with the scheme name in any letter case, and its caller is checked
/// against its company. The <c>access_token</c> form field and query parameter are not read.
/// </summary>
public sealed class BearerSchemeTests(PostgresFixture postgres) : IAsyncLifetime, IClassFixture<PostgresFixture>
{
    private const string Initialize =
        """{"jsonrpc":"2.0","id":1,"method":"initialize","params":{"protocolVersion":"2025-06-18","capabilities":{},"clientInfo":{"name":"tests","version":"1.0"}}}""";

    private BffHarness _harness = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public ValueTask InitializeAsync()
    {
        _harness = new BffHarness(postgres);
        return _harness.InitializeAsync();
    }

    public async ValueTask DisposeAsync() => await _harness.DisposeAsync();

    [Fact]
    public async Task An_active_member_is_served_with_the_scheme_in_any_letter_case()
    {
        await SignUpOwnerAsync();
        var (_, member) = await AddMemberAsync("Admin");
        var token = await AccessTokenAsync(member);

        foreach (var scheme in new[] { "bearer", "BEARER" })
        {
            using var api = await GetRolesAsync(_harness.NewBrowser(), scheme, token);
            Assert.Equal(HttpStatusCode.OK, api.StatusCode);

            var tool = await ListRolesToolAsync(_harness.NewBrowser(), scheme, token);
            Assert.False(tool.IsError, $"{scheme}: the tool failed: {tool.Payload}");
            Assert.Contains("Accountant", tool.Payload, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task A_removed_member_is_refused_with_the_scheme_in_any_letter_case()
    {
        await SignUpOwnerAsync();
        var (email, member) = await AddMemberAsync("Admin");
        var token = await AccessTokenAsync(member);
        await RemoveAsync(email);

        foreach (var scheme in new[] { "Bearer", "bearer", "BEARER" })
        {
            using var mcp = await PostMcpAsync(_harness.NewBrowser(), "/mcp", Initialize, scheme, token);
            await AssertMembershipRefusedAsync(mcp, $"/mcp with {scheme}");

            using var api = await GetRolesAsync(_harness.NewBrowser(), scheme, token);
            await AssertMembershipRefusedAsync(api, $"/api with {scheme}");
        }
    }

    [Fact]
    public async Task A_token_outside_the_header_is_not_accepted()
    {
        await SignUpOwnerAsync();
        var (_, member) = await AddMemberAsync("Admin");
        var token = await AccessTokenAsync(member);
        var query = "?access_token=" + Uri.EscapeDataString(token);

        using var mcp = await PostMcpAsync(_harness.NewBrowser(), "/mcp" + query, Initialize);
        Assert.Equal(HttpStatusCode.Unauthorized, mcp.StatusCode);

        using var api = await _harness.NewBrowser().GetAsync("/api/identity/roles" + query, Ct);
        Assert.Equal(HttpStatusCode.Unauthorized, api.StatusCode);

        // The same token in the header is served, so the refusals above are about where it was.
        using var inHeader = await PostMcpAsync(_harness.NewBrowser(), "/mcp", Initialize, "Bearer", token);
        Assert.Equal(HttpStatusCode.OK, inHeader.StatusCode);
    }

    [Fact]
    public async Task A_token_outside_the_header_is_not_even_read()
    {
        // A removed member: had the token been read, the company check would refuse it with tenancy.membership_inactive.
        await SignUpOwnerAsync();
        var (email, member) = await AddMemberAsync("Admin");
        var token = await AccessTokenAsync(member);
        await RemoveAsync(email);

        using var inQuery = await PostMcpAsync(_harness.NewBrowser(), "/mcp?access_token=" + Uri.EscapeDataString(token), Initialize);
        Assert.Equal(HttpStatusCode.Unauthorized, inQuery.StatusCode);

        using var form = new HttpRequestMessage(HttpMethod.Post, "/mcp")
        {
            Content = new FormUrlEncodedContent([new("access_token", token)]),
        };
        using var inForm = await _harness.NewBrowser().SendAsync(form, Ct);

        // The MCP endpoint takes JSON only, so a form is turned away for its content type.
        Assert.Equal(HttpStatusCode.UnsupportedMediaType, inForm.StatusCode);
    }

    [Fact]
    public async Task A_session_cookie_beside_a_token_lends_it_nothing()
    {
        await SignUpOwnerAsync();
        var (_, accountant) = await AddMemberAsync("Accountant");
        var token = await AccessTokenAsync(accountant);

        // The harness's own client still holds the administrator's session cookie. The token is the accountant's, who may not list roles.
        var tool = await ListRolesToolAsync(_harness.Client, "bearer", token);
        Assert.True(tool.IsError, $"the tool listed: {tool.Payload}");
        Assert.DoesNotContain("Accountant", tool.Payload, StringComparison.Ordinal);

        using var api = await GetRolesAsync(_harness.Client, "bearer", "not-a-token");
        Assert.Equal(HttpStatusCode.Unauthorized, api.StatusCode);

        using var cookieOnly = await PostMcpAsync(_harness.Client, "/mcp", Initialize);
        Assert.Equal(HttpStatusCode.Unauthorized, cookieOnly.StatusCode);
    }

    private static async Task AssertMembershipRefusedAsync(HttpResponseMessage response, string how)
    {
        var body = await response.Content.ReadAsStringAsync(Ct);
        Assert.True(response.StatusCode == HttpStatusCode.Forbidden, $"{how}: {(int)response.StatusCode} {body}");
        Assert.Contains("tenancy.membership_inactive", body, StringComparison.Ordinal);
    }

    private async Task SignUpOwnerAsync()
    {
        var owner = $"owner-{Guid.NewGuid():N}@example.com";
        await _harness.SignUpAsync(owner, "Acme");
        await _harness.ConfirmAsync(owner);
        await _harness.LoginAsync(owner);
    }

    private async Task<(string Email, HttpClient Browser)> AddMemberAsync(string role)
    {
        var email = $"member-{Guid.NewGuid():N}@example.com";
        Assert.Equal(HttpStatusCode.Created, (await _harness.InviteAsync(email, [role])).StatusCode);
        await _harness.AcceptInvitationAsync(_harness.NewBrowser(), email);
        var browser = _harness.NewBrowser();
        await BffHarness.LoginAsync(browser, email);
        return (email, browser);
    }

    private async Task RemoveAsync(string email)
    {
        var members = await _harness.Client.GetFromJsonAsync<JsonElement>("/api/identity/members", Ct);
        var membership = members.EnumerateArray().Single(m => m.GetProperty("email").GetString() == email).GetProperty("membershipId").GetGuid();
        using var disabled = await _harness.PostJsonAsync($"/api/identity/members/{membership}/disable", new { });
        Assert.Equal(HttpStatusCode.NoContent, disabled.StatusCode);
    }

    private static async Task<HttpResponseMessage> GetRolesAsync(HttpClient client, string scheme, string token)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/identity/roles");
        request.Headers.Authorization = new AuthenticationHeaderValue(scheme, token);
        return await client.SendAsync(request, Ct);
    }

    private static async Task<HttpResponseMessage> PostMcpAsync(
        HttpClient client, string path, string json, string? scheme = null, string? token = null, string? sessionId = null)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, path)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json"),
        };
        request.Headers.Accept.ParseAdd("application/json");
        request.Headers.Accept.ParseAdd("text/event-stream");
        if (scheme is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue(scheme, token);
        }

        if (sessionId is not null)
        {
            request.Headers.Add("Mcp-Session-Id", sessionId);
        }

        return await client.SendAsync(request, Ct);
    }

    private static async Task<(bool IsError, string Payload)> ListRolesToolAsync(HttpClient client, string scheme, string token)
    {
        using var handshake = await PostMcpAsync(client, "/mcp", Initialize, scheme, token);
        Assert.Equal(HttpStatusCode.OK, handshake.StatusCode);
        var sessionId = handshake.Headers.TryGetValues("Mcp-Session-Id", out var ids) ? ids.First() : null;

        using var response = await PostMcpAsync(
            client,
            "/mcp",
            """{"jsonrpc":"2.0","id":2,"method":"tools/call","params":{"name":"list_roles","arguments":{}}}""",
            scheme,
            token,
            sessionId);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync(Ct);

        // The transport may answer as plain JSON or as one server-sent event per line.
        var payload = body.StartsWith('{') ? body : body.Split('\n').Last(line => line.StartsWith("data: ", StringComparison.Ordinal))[6..];
        using var json = JsonDocument.Parse(payload);
        var result = json.RootElement.GetProperty("result");
        return (result.TryGetProperty("isError", out var isError) && isError.GetBoolean(), payload);
    }

    private async Task<string> AccessTokenAsync(HttpClient client)
    {
        var code = await _harness.AuthorizationCodeAsync(client, "openid email profile offline_access");
        var tokens = await _harness.RedeemAsync(code);
        Assert.Equal(HttpStatusCode.OK, tokens.StatusCode);
        return BffHarness.Json(await tokens.Content.ReadAsStringAsync(Ct)).GetProperty("access_token").GetString()!;
    }
}
