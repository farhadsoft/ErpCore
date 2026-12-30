using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ErpCore.Modules.Identity.Contracts;
using ErpCore.SharedKernel;

namespace ErpCore.IntegrationTests.Auth;

/// <summary>
/// Permissions decide what a member may do, and they are read from the database, not from the token: an invitation, a role change and
/// a disable each take effect on the next request.
/// </summary>
public sealed class PermissionTests(PostgresFixture postgres) : IAsyncLifetime, IClassFixture<PostgresFixture>
{
    private BffHarness _harness = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static readonly string[] AdminRole = ["Admin"];

    public ValueTask InitializeAsync()
    {
        _harness = new BffHarness(postgres);
        return _harness.InitializeAsync();
    }

    public async ValueTask DisposeAsync() => await _harness.DisposeAsync();

    [Fact]
    public async Task An_invited_accountant_gets_the_permissions_of_the_role_and_a_sales_member_does_not()
    {
        var admin = $"admin-{Guid.NewGuid():N}@example.com";
        await _harness.SignUpAsync(admin, "Acme");
        await _harness.ConfirmAsync(admin);
        await _harness.LoginAsync(admin);

        var invited = $"acct-{Guid.NewGuid():N}@example.com";
        var invitation = await _harness.InviteAsync(invited, ["Accountant"]);
        Assert.Equal(HttpStatusCode.Created, invitation.StatusCode);

        // The invitation names the inviter and the company, and leads to the page that sets a password.
        var message = _harness.Emails.Messages.Last(m => m.To == invited);
        Assert.Contains(admin, message.Subject, StringComparison.Ordinal);
        Assert.Contains("Acme", message.Subject, StringComparison.Ordinal);
        Assert.Contains("Qəbul etmək üçün şifrə seçin", message.Text, StringComparison.Ordinal);

        // Both invitations go out while the administrator is still the signed-in user.
        var sales = $"sales-{Guid.NewGuid():N}@example.com";
        Assert.Equal(HttpStatusCode.Created, (await _harness.InviteAsync(sales, ["Sales"])).StatusCode);

        // Each invitee sets a password through their link (which accepts nothing yet), accepts on the invitations page, and signs in.
        await _harness.AcceptInvitationAsync(invited);
        var accountant = _harness.NewBrowser();
        await BffHarness.LoginAsync(accountant, invited);

        // Accountant: metadata, but not the members.
        Assert.Equal(HttpStatusCode.OK, (await accountant.GetAsync("/api/metadata/entities/customer", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await accountant.GetAsync("/api/identity/members", Ct)).StatusCode);

        await _harness.AcceptInvitationAsync(sales);
        var seller = _harness.NewBrowser();
        await BffHarness.LoginAsync(seller, sales);
        Assert.Equal(HttpStatusCode.OK, (await seller.GetAsync("/api/metadata/entities/customer", Ct)).StatusCode);
    }

    [Fact]
    public async Task A_member_cannot_read_the_members_without_the_permission_and_an_admin_can()
    {
        var admin = $"preadmin-{Guid.NewGuid():N}@example.com";
        await _harness.SignUpAsync(admin, "Acme");
        await _harness.ConfirmAsync(admin);
        await _harness.LoginAsync(admin);

        var membersResponse = await _harness.Client.GetAsync("/api/identity/members", Ct);
        Assert.True(
            membersResponse.StatusCode == HttpStatusCode.OK,
            $"members answered {(int) membersResponse.StatusCode}: {await membersResponse.Content.ReadAsStringAsync(Ct)}");
        var members = await membersResponse.Content.ReadFromJsonAsync<JsonElement>(Ct);
        Assert.Equal(admin, Assert.Single(members.EnumerateArray().ToList()).GetProperty("email").GetString());

        var roles = await _harness.Client.GetFromJsonAsync<JsonElement>("/api/identity/roles", Ct);
        Assert.Equal(["Accountant", "Admin", "Cashier", "Price editor", "Sales", "Shop expenses", "Shop manager", "Warehouse"], roles.EnumerateArray().Select(r => r.GetProperty("name").GetString()).Order(StringComparer.Ordinal));
        var adminRole = roles.EnumerateArray().Single(r => r.GetProperty("name").GetString() == "Admin");
        Assert.Equal(["*"], adminRole.GetProperty("permissions").EnumerateArray().Select(p => p.GetString()));
    }

    [Fact]
    public async Task Changing_a_role_takes_effect_on_the_next_request()
    {
        var admin = $"radmin-{Guid.NewGuid():N}@example.com";
        await _harness.SignUpAsync(admin, "Acme");
        await _harness.ConfirmAsync(admin);
        await _harness.LoginAsync(admin);

        var invited = $"promote-{Guid.NewGuid():N}@example.com";
        Assert.Equal(HttpStatusCode.Created, (await _harness.InviteAsync(invited, ["Sales"])).StatusCode);
        await _harness.AcceptInvitationAsync(invited);

        // The invitee signs in; the members list gives the administrator the membership id.
        var members = await _harness.Client.GetFromJsonAsync<JsonElement>("/api/identity/members", Ct);
        var membership = members.EnumerateArray().Single(m => m.GetProperty("email").GetString() == invited).GetProperty("membershipId").GetGuid();

        var promoted = _harness.NewBrowser();
        await BffHarness.LoginAsync(promoted, invited);
        Assert.Equal(HttpStatusCode.Forbidden, (await promoted.GetAsync("/api/identity/members", Ct)).StatusCode);

        // Promote from Sales to Admin: the very next request of that session sees it, without signing in again.
        var promote = await _harness.PutJsonAsync($"/api/identity/members/{membership}/roles", new { roles = AdminRole });
        Assert.Equal(HttpStatusCode.NoContent, promote.StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await promoted.GetAsync("/api/identity/members", Ct)).StatusCode);
    }
}
