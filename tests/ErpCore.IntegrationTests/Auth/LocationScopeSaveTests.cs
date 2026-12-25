using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ErpCore.Infrastructure.Authorization;
using ErpCore.Modules.Identity.Contracts;
using static ErpCore.IntegrationTests.Auth.LocationScopeSetup;

namespace ErpCore.IntegrationTests.Auth;

/// <summary>Saving a member's locations (GH #620).</summary>
public sealed class LocationScopeSaveTests(PostgresFixture postgres) : IAsyncLifetime, IClassFixture<PostgresFixture>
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
    public async Task A_limit_applies_on_the_members_next_request_and_so_does_lifting_it()
    {
        var admin = await CompanyAsync(_harness);
        var own = await WarehouseAsync(admin);
        var second = await WarehouseAsync(admin);
        var third = await WarehouseAsync(admin);
        var seller = await MemberAsync(_harness, admin, "Sales");
        var membership = await MembershipAsync(admin, seller.Email);
        Assert.Equal(HttpStatusCode.OK, (await DashboardAsync(seller)).StatusCode);

        Assert.Equal(HttpStatusCode.NoContent, (await PutScopeAsync(admin, membership, true, own, second)).StatusCode);

        await AssertProblemAsync(HttpStatusCode.Forbidden, DataScopeMiddleware.OutOfScopeCode, await DashboardAsync(seller));
        await AssertSavedAsync(admin, seller.Email, membership, own, second);

        // A change replaces the list: what stays, what goes and what is new.
        Assert.Equal(HttpStatusCode.NoContent, (await PutScopeAsync(admin, membership, true, second, third, third)).StatusCode);
        await AssertSavedAsync(admin, seller.Email, membership, second, third);
        var user = await seller.Browser.GetFromJsonAsync<JsonElement>("/bff/user", Ct);
        Assert.Equal(new[] { second, third }.Order(), Warehouses(user));

        Assert.Equal(HttpStatusCode.NoContent, (await PutScopeAsync(admin, membership, false)).StatusCode);

        Assert.Equal(HttpStatusCode.OK, (await DashboardAsync(seller)).StatusCode);
        Assert.False((await ListedAsync(admin, seller.Email)).GetProperty("restrictLocations").GetBoolean());
    }

    [Fact]
    public async Task An_invited_member_can_be_limited_before_accepting()
    {
        var admin = await CompanyAsync(_harness);
        var own = await WarehouseAsync(admin);
        var email = $"scope-{Guid.NewGuid():N}@example.com";
        Assert.Equal(HttpStatusCode.Created, (await BffHarness.InviteAsync(admin, email, ["Sales"])).StatusCode);

        Assert.Equal(HttpStatusCode.NoContent, (await PutScopeAsync(admin, await MembershipAsync(admin, email), true, own)).StatusCode);

        var seller = await AcceptAsync(_harness, email);
        await AssertProblemAsync(HttpStatusCode.Forbidden, DataScopeMiddleware.OutOfScopeCode, await DashboardAsync(seller));
    }

    [Fact]
    public async Task An_invitation_carries_its_locations_and_a_new_one_starts_without_them()
    {
        var admin = await CompanyAsync(_harness);
        var own = await WarehouseAsync(admin);
        var email = $"scope-{Guid.NewGuid():N}@example.com";

        Assert.Equal(HttpStatusCode.Created, (await InviteAsync(admin, email, "Sales", own)).StatusCode);
        var membership = await MembershipAsync(admin, email);
        await AssertSavedAsync(admin, email, membership, own);

        // Withdrawn and invited again without locations: the old ones do not come back.
        var revoked = await BffHarness.PostJsonAsync(admin, $"/api/identity/members/{membership}/invitation/revoke", new { });
        Assert.Equal(HttpStatusCode.NoContent, revoked.StatusCode);
        _harness.Clock.Advance(TimeSpan.FromHours(1));   // past the wait between two invitations to one address
        Assert.Equal(HttpStatusCode.Created, (await BffHarness.InviteAsync(admin, email, ["Sales"])).StatusCode);

        Assert.False((await ListedAsync(admin, email)).GetProperty("restrictLocations").GetBoolean());
        var seller = await AcceptAsync(_harness, email);
        Assert.Equal(HttpStatusCode.OK, (await DashboardAsync(seller)).StatusCode);
    }

    [Fact]
    public async Task An_invitation_with_locations_that_cannot_be_saved_invites_nobody()
    {
        var admin = await CompanyAsync(_harness);
        var own = await WarehouseAsync(admin);
        var foreign = await WarehouseAsync(await CompanyAsync(_harness));
        var owner = $"scope-{Guid.NewGuid():N}@example.com";
        var seller = $"scope-{Guid.NewGuid():N}@example.com";

        await AssertProblemAsync(HttpStatusCode.Conflict, "identity.member_has_full_access", await InviteAsync(admin, owner, "Admin", own));
        await AssertProblemAsync(HttpStatusCode.BadRequest, "identity.warehouse_not_found", await InviteAsync(admin, seller, "Sales", own, foreign));

        var members = await admin.GetFromJsonAsync<JsonElement>("/api/identity/members", Ct);
        Assert.DoesNotContain(members.EnumerateArray(), member => member.GetProperty("email").GetString() is var email && (email == owner || email == seller));
    }

    [Fact]
    public async Task Only_a_warehouse_of_the_company_can_be_named_and_only_its_members_reached()
    {
        var admin = await CompanyAsync(_harness);
        var seller = await MemberAsync(_harness, admin, "Sales");
        var membership = await MembershipAsync(admin, seller.Email);
        var otherAdmin = await CompanyAsync(_harness);
        var foreign = await WarehouseAsync(otherAdmin);

        await AssertProblemAsync(HttpStatusCode.BadRequest, "identity.warehouse_not_found", await PutScopeAsync(admin, membership, true, foreign));
        Assert.False((await ListedAsync(admin, seller.Email)).GetProperty("restrictLocations").GetBoolean());

        // The other company's administrator reaches neither the member nor the answer about them.
        await AssertProblemAsync(HttpStatusCode.NotFound, "identity.member_not_found", await PutScopeAsync(otherAdmin, membership, true, foreign));
        await AssertProblemAsync(
            HttpStatusCode.NotFound, "identity.member_not_found", await otherAdmin.GetAsync($"/api/identity/members/{membership}/scope", Ct));
    }

    [Fact]
    public async Task A_member_manager_changes_neither_their_own_locations_nor_those_of_a_higher_member()
    {
        var admin = await CompanyAsync(_harness);
        var own = await WarehouseAsync(admin);
        var manager = await MemberAsync(_harness, admin, "Sales");
        var seller = await MemberAsync(_harness, admin, "Sales");
        var accountant = await MemberAsync(_harness, admin, "Accountant");
        await GrantAsync(_harness, admin, manager.Email, [IdentityPermissions.MembersRead, IdentityPermissions.MembersManage], "Sales");

        await AssertProblemAsync(
            HttpStatusCode.Forbidden,
            "identity.cannot_change_own_scope",
            await PutScopeAsync(manager.Browser, await MembershipAsync(admin, manager.Email), false));
        await AssertProblemAsync(
            HttpStatusCode.Forbidden,
            "identity.cannot_manage_higher_member",
            await PutScopeAsync(manager.Browser, await MembershipAsync(admin, accountant.Email), true, own));
        Assert.False((await ListedAsync(admin, accountant.Email)).GetProperty("restrictLocations").GetBoolean());

        // A member within the manager's own access.
        Assert.Equal(
            HttpStatusCode.NoContent,
            (await PutScopeAsync(manager.Browser, await MembershipAsync(admin, seller.Email), true, own)).StatusCode);
    }

    [Fact]
    public async Task A_scope_body_that_does_not_say_is_not_read_as_lifting_the_limit()
    {
        var admin = await CompanyAsync(_harness);
        var own = await WarehouseAsync(admin);
        var seller = await MemberAsync(_harness, admin, "Sales");
        var membership = await MembershipAsync(admin, seller.Email);
        Assert.Equal(HttpStatusCode.NoContent, (await PutScopeAsync(admin, membership, true, own)).StatusCode);

        await AssertProblemAsync(
            HttpStatusCode.BadRequest,
            "identity.scope_invalid",
            await BffHarness.PutJsonAsync(admin, $"/api/identity/members/{membership}/scope", new { }));

        await AssertSavedAsync(admin, seller.Email, membership, own);
    }

    private static Task<HttpResponseMessage> InviteAsync(HttpClient admin, string email, string role, params Guid[] warehouseIds) =>
        BffHarness.PostJsonAsync(admin, "/api/identity/members/invitations", new { email, roles = new[] { role }, restrictLocations = true, warehouseIds });

    private static Task<HttpResponseMessage> DashboardAsync(Member member) => member.Browser.GetAsync("/api/reporting/dashboard", Ct);

    /// <summary>The limit as the member's own route and the member list report it.</summary>
    private static async Task AssertSavedAsync(HttpClient admin, string email, Guid membership, params Guid[] warehouseIds)
    {
        var scope = await admin.GetFromJsonAsync<JsonElement>($"/api/identity/members/{membership}/scope", Ct);
        var listed = await ListedAsync(admin, email);
        foreach (var answer in new[] { scope, listed })
        {
            Assert.True(answer.GetProperty("restrictLocations").GetBoolean());
            Assert.Equal(warehouseIds.Order(), Warehouses(answer));
        }
    }
}
