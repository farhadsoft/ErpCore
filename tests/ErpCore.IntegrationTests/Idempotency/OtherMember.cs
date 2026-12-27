using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ErpCore.Infrastructure.Authorization;
using ErpCore.IntegrationTests.Auth;
using ErpCore.IntegrationTests.Sales;
using Microsoft.Extensions.DependencyInjection;

namespace ErpCore.IntegrationTests.Idempotency;

/// <summary>
/// A second member of the company, in a browser of their own, whose only role holds every declared permission except the right to
/// see costs. A keyed route that asks for that right too needs <see cref="WithCostsAsync"/>.
/// </summary>
internal sealed class OtherMember : IDisposable
{
    private const string CostRead = "inventory.cost.read";

    private OtherMember(HttpClient client) => Client = client;

    public HttpClient Client { get; }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public static Task<OtherMember> WithoutCostsAsync(SalesHarness company) => CreateAsync(company, costs: false);

    /// <summary>The same member, who may see costs too.</summary>
    public static Task<OtherMember> WithCostsAsync(SalesHarness company) => CreateAsync(company, costs: true);

    private static async Task<OtherMember> CreateAsync(SalesHarness company, bool costs)
    {
        var host = company.Handler;
        var email = $"other-{Guid.NewGuid():N}@example.com";
        Assert.Equal(HttpStatusCode.Created, (await BffHarness.InviteAsync(company.Client, email, ["Sales"])).StatusCode);
        var browser = host.NewBrowser();
        await host.AcceptInvitationAsync(browser, email);
        await BffHarness.LoginAsync(browser, email);

        var role = $"r-{Guid.NewGuid():N}";
        var permissions = host.Factory.Services.GetRequiredService<PermissionSet>().All.Where(permission => costs || permission != CostRead).ToList();
        await using (var owner = await TestDatabase.OpenOwnerConnectionAsync(host.OwnerConnectionString, Ct))
        {
            var tenant = company.Tenant.Value;
            await TestDatabase.ExecuteAsync(owner, $"SELECT set_config('app.tenant_id', '{tenant}', false)", Ct);
            await TestDatabase.ExecuteAsync(
                owner, $"INSERT INTO identity.tenant_roles (id, tenant_id, name) VALUES (gen_random_uuid(), '{tenant}', '{role}')", Ct);
            var values = string.Join(", ", permissions.Select(permission => $"('{permission}')"));
            Assert.Equal(
                permissions.Count,
                await TestDatabase.ExecuteAsync(
                    owner,
                    "INSERT INTO identity.tenant_role_permissions (role_id, permission, tenant_id) "
                    + $"SELECT r.id, p.permission, r.tenant_id FROM identity.tenant_roles r CROSS JOIN (VALUES {values}) AS p(permission) "
                    + $"WHERE r.name = '{role}' AND r.tenant_id = '{tenant}'",
                    Ct));
        }

        // The roles change through the members API, which drops the member's cached access.
        var members = await company.Client.GetFromJsonAsync<JsonElement>("/api/identity/members", Ct);
        var membership = members.EnumerateArray()
            .Single(member => member.GetProperty("email").GetString() == email)
            .GetProperty("membershipId")
            .GetGuid();
        var changed = await BffHarness.PutJsonAsync(company.Client, $"/api/identity/members/{membership}/roles", new { roles = new[] { role } });
        Assert.Equal(HttpStatusCode.NoContent, changed.StatusCode);
        return new OtherMember(browser);
    }

    public void Dispose() => Client.Dispose();
}
