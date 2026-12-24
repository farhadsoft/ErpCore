using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ErpCore.Modules.Identity.Infrastructure;
using ErpCore.SharedKernel;
using Microsoft.Extensions.Caching.Hybrid;
using Microsoft.Extensions.DependencyInjection;

namespace ErpCore.IntegrationTests.Auth;

/// <summary>A company, its members and their locations, for the location scope tests (GH #620).</summary>
internal static class LocationScopeSetup
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>A new company; the browser returned is its administrator's and stays so.</summary>
    public static async Task<HttpClient> CompanyAsync(BffHarness harness)
    {
        var email = $"scope-admin-{Guid.NewGuid():N}@example.com";
        await harness.SignUpAsync(email, "Acme");
        await harness.ConfirmAsync(email);
        var admin = harness.NewBrowser();
        await BffHarness.LoginAsync(admin, email);
        return admin;
    }

    /// <summary>Invites, accepts and signs in a member with one role.</summary>
    public static async Task<Member> MemberAsync(BffHarness harness, HttpClient admin, string role)
    {
        var email = $"scope-{Guid.NewGuid():N}@example.com";
        Assert.Equal(HttpStatusCode.Created, (await BffHarness.InviteAsync(admin, email, [role])).StatusCode);
        return await AcceptAsync(harness, email);
    }

    public static async Task<Member> AcceptAsync(BffHarness harness, string email)
    {
        await harness.AcceptInvitationAsync(harness.NewBrowser(), email);
        var browser = harness.NewBrowser();
        await BffHarness.LoginAsync(browser, email);
        return new Member(browser, email);
    }

    public static async Task<JsonElement> ListedAsync(HttpClient admin, string email)
    {
        var members = await admin.GetFromJsonAsync<JsonElement>("/api/identity/members", Ct);
        return members.EnumerateArray().Single(member => member.GetProperty("email").GetString() == email);
    }

    public static async Task<Guid> MembershipAsync(HttpClient admin, string email) =>
        (await ListedAsync(admin, email)).GetProperty("membershipId").GetGuid();

    public static Task<HttpResponseMessage> PutScopeAsync(HttpClient browser, Guid membership, bool restrictLocations, params Guid[] warehouseIds) =>
        BffHarness.PutJsonAsync(browser, $"/api/identity/members/{membership}/scope", new { restrictLocations, warehouseIds });

    /// <summary>
    /// Limits a member by writing the rows themselves, so the enforcement is tested on a host that cannot yet save a limit, and drops
    /// the member's cached access.
    /// </summary>
    public static async Task RestrictAsync(BffHarness harness, string email, params Guid[] warehouseIds)
    {
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(harness.OwnerConnectionString, Ct);
        var membership = "FROM identity.tenant_memberships m JOIN identity.\"AspNetUsers\" u ON u.id = m.user_id "
            + $"WHERE u.email = '{email}'";
        Assert.Equal(1, await TestDatabase.ExecuteAsync(
            owner,
            $"INSERT INTO identity.membership_scopes (membership_id, tenant_id, restrict_locations) SELECT m.id, m.tenant_id, true {membership}",
            Ct));
        foreach (var warehouse in warehouseIds)
        {
            Assert.Equal(1, await TestDatabase.ExecuteAsync(
                owner,
                $"INSERT INTO identity.membership_locations (membership_id, warehouse_id, tenant_id) SELECT m.id, '{warehouse}', m.tenant_id {membership}",
                Ct));
        }

        var key = Assert.Single(await TestDatabase.StringsAsync(owner, $"SELECT m.user_id::text || ' ' || m.tenant_id::text {membership}", Ct)).Split(' ');
        await harness.Factory.Services.GetRequiredService<HybridCache>()
            .RemoveAsync(AccessCache.Key(Guid.Parse(key[0]), new TenantId(Guid.Parse(key[1]))), Ct);
    }

    /// <summary>Gives the member the named roles plus one holding exactly <paramref name="permissions"/>.</summary>
    public static async Task GrantAsync(BffHarness harness, HttpClient admin, string email, string[] permissions, params string[] roles)
    {
        var name = $"r-{Guid.NewGuid():N}";
        await using (var owner = await TestDatabase.OpenOwnerConnectionAsync(harness.OwnerConnectionString, Ct))
        {
            var tenant = "SELECT m.tenant_id FROM identity.tenant_memberships m JOIN identity.\"AspNetUsers\" u ON u.id = m.user_id "
                + $"WHERE u.email = '{email}'";
            await TestDatabase.ExecuteAsync(owner, $"SELECT set_config('app.tenant_id', ({tenant})::text, false)", Ct);
            await TestDatabase.ExecuteAsync(
                owner,
                $"INSERT INTO identity.tenant_roles (id, tenant_id, name) SELECT gen_random_uuid(), ({tenant}), '{name}'",
                Ct);
            var values = string.Join(", ", permissions.Select(permission => $"('{permission}')"));
            Assert.Equal(permissions.Length, await TestDatabase.ExecuteAsync(
                owner,
                $"INSERT INTO identity.tenant_role_permissions (role_id, permission, tenant_id) SELECT r.id, p.permission, r.tenant_id FROM identity.tenant_roles r CROSS JOIN (VALUES {values}) AS p(permission) WHERE r.name = '{name}'",
                Ct));
        }

        var membership = await MembershipAsync(admin, email);
        var response = await BffHarness.PutJsonAsync(admin, $"/api/identity/members/{membership}/roles", new { roles = roles.Append(name).ToArray() });
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
    }

    public static async Task<Guid> WarehouseAsync(HttpClient admin)
    {
        var code = $"W{Guid.NewGuid():N}"[..12];
        return await CreatedAsync(admin, "/api/inventory/warehouses", new { code, name = code, isActive = true });
    }

    public static async Task<Guid> CreatedAsync(HttpClient browser, string path, object body)
    {
        var response = await BffHarness.PostJsonAsync(browser, path, body);
        Assert.True(response.StatusCode == HttpStatusCode.Created, $"{path}: {(int)response.StatusCode} {await response.Content.ReadAsStringAsync(Ct)}");
        return (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();
    }

    /// <summary>The problem code of a response, or null.</summary>
    public static async Task<string?> CodeAsync(HttpResponseMessage response)
    {
        var body = await response.Content.ReadAsStringAsync(Ct);
        if (!body.StartsWith('{'))
        {
            return null;
        }

        using var json = JsonDocument.Parse(body);
        return json.RootElement.TryGetProperty("code", out var code) ? code.GetString() : null;
    }

    public static async Task AssertProblemAsync(HttpStatusCode status, string code, HttpResponseMessage response) =>
        Assert.Equal((status, code), (response.StatusCode, await CodeAsync(response)));

    /// <summary>The warehouses a JSON object names in <c>warehouseIds</c>, in one order.</summary>
    public static IEnumerable<Guid> Warehouses(JsonElement element) =>
        element.GetProperty("warehouseIds").EnumerateArray().Select(id => id.GetGuid()).Order();

    /// <summary>One signed-in member.</summary>
    public sealed record Member(HttpClient Browser, string Email);
}
