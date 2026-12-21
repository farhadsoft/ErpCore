using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ErpCore.Infrastructure.Tenancy;
using ErpCore.Modules.Identity.Application;
using ErpCore.SharedKernel;
using Microsoft.Extensions.DependencyInjection;

namespace ErpCore.IntegrationTests.Auth;

/// <summary>
/// The rules that protect the company from its own administrators: nobody grants a role they do not hold, nobody changes their own
/// roles, the last administrator cannot be removed (even by two requests at once), and a foreign id is a 404.
/// </summary>
public sealed class MemberAdminTests(PostgresFixture postgres) : IAsyncLifetime, IClassFixture<PostgresFixture>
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
    public async Task A_member_cannot_change_their_own_roles()
    {
        var admin = await SignInAsync($"self-{Guid.NewGuid():N}@example.com", "Acme");
        var own = await MembershipOfAsync(_harness.Client, admin);

        var refused = await _harness.PutJsonAsync($"/api/identity/members/{own}/roles", new { roles = Roles("Sales") });

        Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
        Assert.Equal("identity.cannot_change_own_roles", Code(await refused.Content.ReadAsStringAsync(Ct)));
    }

    [Fact]
    public async Task A_member_cannot_grant_a_role_whose_permissions_they_do_not_hold()
    {
        await SignInAsync($"escalate-{Guid.NewGuid():N}@example.com", "Acme");
        var invited = $"manager-{Guid.NewGuid():N}@example.com";
        var plain = $"plain-{Guid.NewGuid():N}@example.com";
        Assert.Equal(HttpStatusCode.Created, (await _harness.InviteAsync(invited, Roles("Sales"))).StatusCode);
        await _harness.AcceptInvitationAsync(invited);
        Assert.Equal(HttpStatusCode.Created, (await _harness.InviteAsync(plain, Roles("Sales"))).StatusCode);
        await _harness.AcceptInvitationAsync(plain);

        // The owner makes the invitee a "Manager" as well: Sales plus members.read and members.manage. Not an administrator, but every
        // permission of the plain Sales member, so changing that member is within the manager's access (GH #690).
        await GrantManagerAsync(invited);

        var manager = _harness.NewBrowser();
        await BffHarness.LoginAsync(manager, invited);
        var target = await MembershipOfAsync(manager, plain);

        // Granting Admin would hand over the permissions the manager does not hold.
        var refused = await BffHarness.PutJsonAsync(manager, $"/api/identity/members/{target}/roles", new { roles = Roles("Admin") });
        Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
        Assert.Equal("identity.cannot_grant_unheld_permission", Code(await refused.Content.ReadAsStringAsync(Ct)));

        // A role they do hold is fine.
        Assert.Equal(
            HttpStatusCode.NoContent,
            (await BffHarness.PutJsonAsync(manager, $"/api/identity/members/{target}/roles", new { roles = Roles("Manager") })).StatusCode);
    }

    [Fact]
    public async Task A_member_manager_cannot_change_the_roles_of_or_disable_an_administrator()
    {
        // GH #690: the roles given are all held by the manager and another administrator stays, so before the fix both went through.
        await SignInAsync($"owner-{Guid.NewGuid():N}@example.com", "Acme");
        var administrator = $"admin-{Guid.NewGuid():N}@example.com";
        var managerEmail = $"manager-{Guid.NewGuid():N}@example.com";
        Assert.Equal(HttpStatusCode.Created, (await _harness.InviteAsync(administrator, Roles("Admin"))).StatusCode);
        await _harness.AcceptInvitationAsync(_harness.NewBrowser(), administrator);
        Assert.Equal(HttpStatusCode.Created, (await _harness.InviteAsync(managerEmail, Roles("Sales"))).StatusCode);
        await _harness.AcceptInvitationAsync(_harness.NewBrowser(), managerEmail);
        await GrantManagerAsync(managerEmail);

        var manager = _harness.NewBrowser();
        await BffHarness.LoginAsync(manager, managerEmail);
        var target = await MembershipOfAsync(manager, administrator);

        var demoted = await BffHarness.PutJsonAsync(manager, $"/api/identity/members/{target}/roles", new { roles = Roles("Manager") });
        Assert.Equal(HttpStatusCode.Forbidden, demoted.StatusCode);
        Assert.Equal("identity.cannot_manage_higher_member", Code(await demoted.Content.ReadAsStringAsync(Ct)));

        var disabled = await BffHarness.PostJsonAsync(manager, $"/api/identity/members/{target}/disable", new { });
        Assert.Equal(HttpStatusCode.Forbidden, disabled.StatusCode);
        Assert.Equal("identity.cannot_manage_higher_member", Code(await disabled.Content.ReadAsStringAsync(Ct)));

        var member = await MemberAsync(_harness.Client, administrator);
        Assert.Equal("Active", member.GetProperty("status").GetString());
        Assert.Equal(["Admin"], member.GetProperty("roles").EnumerateArray().Select(role => role.GetString()!));
    }

    [Fact]
    public async Task A_member_manager_changes_a_member_within_their_access_but_not_one_holding_a_permission_they_lack()
    {
        await SignInAsync($"owner-{Guid.NewGuid():N}@example.com", "Acme");
        var managerEmail = $"manager-{Guid.NewGuid():N}@example.com";
        var seller = $"seller-{Guid.NewGuid():N}@example.com";
        var accountant = $"accountant-{Guid.NewGuid():N}@example.com";
        foreach (var (email, role) in new[] { (managerEmail, "Sales"), (seller, "Sales"), (accountant, "Accountant") })
        {
            Assert.Equal(HttpStatusCode.Created, (await _harness.InviteAsync(email, Roles(role))).StatusCode);
            await _harness.AcceptInvitationAsync(_harness.NewBrowser(), email);
        }

        await GrantManagerAsync(managerEmail);
        var manager = _harness.NewBrowser();
        await BffHarness.LoginAsync(manager, managerEmail);

        // The Accountant role holds permissions the Sales + Manager caller lacks.
        var accountantId = await MembershipOfAsync(manager, accountant);
        var refusedRoles = await BffHarness.PutJsonAsync(manager, $"/api/identity/members/{accountantId}/roles", new { roles = Roles("Sales") });
        Assert.Equal(HttpStatusCode.Forbidden, refusedRoles.StatusCode);
        Assert.Equal("identity.cannot_manage_higher_member", Code(await refusedRoles.Content.ReadAsStringAsync(Ct)));
        var refusedDisable = await BffHarness.PostJsonAsync(manager, $"/api/identity/members/{accountantId}/disable", new { });
        Assert.Equal(HttpStatusCode.Forbidden, refusedDisable.StatusCode);
        var unchanged = await MemberAsync(_harness.Client, accountant);
        Assert.Equal("Active", unchanged.GetProperty("status").GetString());
        Assert.Equal(["Accountant"], unchanged.GetProperty("roles").EnumerateArray().Select(role => role.GetString()!));

        // A Sales member lies within the caller's access: changed and disabled as before.
        var sellerId = await MembershipOfAsync(manager, seller);
        Assert.Equal(
            HttpStatusCode.NoContent,
            (await BffHarness.PutJsonAsync(manager, $"/api/identity/members/{sellerId}/roles", new { roles = Roles("Manager") })).StatusCode);
        Assert.Equal(
            HttpStatusCode.NoContent,
            (await BffHarness.PostJsonAsync(manager, $"/api/identity/members/{sellerId}/disable", new { })).StatusCode);

        // An administrator (*) still manages the custom-role member.
        var managerId = await MembershipOfAsync(_harness.Client, managerEmail);
        Assert.Equal(
            HttpStatusCode.NoContent,
            (await _harness.PutJsonAsync($"/api/identity/members/{managerId}/roles", new { roles = Roles("Sales") })).StatusCode);
    }

    [Fact]
    public async Task A_member_manager_cannot_resend_or_withdraw_an_administrator_invitation_but_may_withdraw_a_lesser_one()
    {
        await SignInAsync($"owner-{Guid.NewGuid():N}@example.com", "Acme");
        var managerEmail = $"manager-{Guid.NewGuid():N}@example.com";
        var futureAdmin = $"future-admin-{Guid.NewGuid():N}@example.com";
        var futureSeller = $"future-seller-{Guid.NewGuid():N}@example.com";
        Assert.Equal(HttpStatusCode.Created, (await _harness.InviteAsync(managerEmail, Roles("Sales"))).StatusCode);
        await _harness.AcceptInvitationAsync(_harness.NewBrowser(), managerEmail);
        await GrantManagerAsync(managerEmail);
        Assert.Equal(HttpStatusCode.Created, (await _harness.InviteAsync(futureAdmin, Roles("Admin"))).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await _harness.InviteAsync(futureSeller, Roles("Sales"))).StatusCode);

        var manager = _harness.NewBrowser();
        await BffHarness.LoginAsync(manager, managerEmail);
        var adminInvitation = await MembershipOfAsync(manager, futureAdmin);

        var resent = await BffHarness.PostJsonAsync(manager, $"/api/identity/members/{adminInvitation}/invitation/resend", new { });
        Assert.Equal(HttpStatusCode.Forbidden, resent.StatusCode);
        Assert.Equal("identity.cannot_manage_higher_member", Code(await resent.Content.ReadAsStringAsync(Ct)));

        var withdrawn = await BffHarness.PostJsonAsync(manager, $"/api/identity/members/{adminInvitation}/invitation/revoke", new { });
        Assert.Equal(HttpStatusCode.Forbidden, withdrawn.StatusCode);
        Assert.Equal("identity.cannot_manage_higher_member", Code(await withdrawn.Content.ReadAsStringAsync(Ct)));
        Assert.Equal("Invited", (await MemberAsync(_harness.Client, futureAdmin)).GetProperty("status").GetString());

        // Within the manager's own access: allowed.
        var lesser = await BffHarness.PostJsonAsync(
            manager, $"/api/identity/members/{await MembershipOfAsync(manager, futureSeller)}/invitation/revoke", new { });
        Assert.Equal(HttpStatusCode.NoContent, lesser.StatusCode);
    }

    [Fact]
    public async Task Without_a_signed_in_caller_an_invitation_is_not_withdrawn()
    {
        // GH #690 review: the target comparison fails closed. A call that carries a company but no acting user (none exists today) is
        // refused like a caller who holds nothing, even for an invitation with the plainest role.
        var owner = $"owner-{Guid.NewGuid():N}@example.com";
        var invited = $"seller-{Guid.NewGuid():N}@example.com";
        var tenant = await _harness.SignUpAsync(owner, "Acme");
        await _harness.ConfirmAsync(owner);
        await _harness.LoginAsync(owner);
        Assert.Equal(HttpStatusCode.Created, (await _harness.InviteAsync(invited, Roles("Sales"))).StatusCode);
        var invitation = await MembershipOfAsync(_harness.Client, invited);

        await using (var scope = _harness.Factory.Services.CreateAsyncScope())
        {
            var context = scope.ServiceProvider.GetRequiredService<TenantContext>();
            context.Current = tenant;
            context.UserId = null;

            var refused = await scope.ServiceProvider.GetRequiredService<IMemberAdmin>().RevokeInvitationAsync(invitation, Ct);

            Assert.Equal("identity.cannot_manage_higher_member", refused.Error?.Code);
        }

        Assert.Equal("Invited", (await MemberAsync(_harness.Client, invited)).GetProperty("status").GetString());
    }

    [Fact]
    public async Task The_last_administrator_survives_twenty_racing_disable_pairs()
    {
        // Two administrators in every company: in each company each one tries to disable the other at the same moment. Whatever the
        // order, exactly one may win and the company keeps an administrator. Twenty companies, so a missing lock cannot hide.
        var first = $"race-a-{Guid.NewGuid():N}@example.com";
        var second = $"race-b-{Guid.NewGuid():N}@example.com";
        var signUp = await _harness.SignUpAsync(first, "Race 1");
        await _harness.ConfirmAsync(first);
        await _harness.LoginAsync(first);
        Assert.Equal(HttpStatusCode.Created, (await _harness.InviteAsync(second, Roles("Admin"))).StatusCode);
        await _harness.AcceptInvitationAsync(second);

        var companies = new List<TenantId> { signUp };
        companies.AddRange(await SeedAdminCompaniesAsync(first, second, count: 19));

        var browserFirst = _harness.NewBrowser();
        var browserSecond = _harness.NewBrowser();

        for (var round = 0; round < companies.Count; round++)
        {
            var tenant = companies[round];

            // The loser of the previous round was disabled in that company, so each round starts from a fresh session (which lands
            // in a company that is still active) and then moves to the company of this round.
            await BffHarness.LoginAsync(browserFirst, first);
            await BffHarness.LoginAsync(browserSecond, second);
            Assert.Equal(HttpStatusCode.NoContent, (await BffHarness.SwitchAsync(browserFirst, tenant)).StatusCode);
            Assert.Equal(HttpStatusCode.NoContent, (await BffHarness.SwitchAsync(browserSecond, tenant)).StatusCode);

            // Each one disables the other: the id comes from that browser's own member list.
            var secondAsSeenByFirst = await MembershipOfAsync(browserFirst, second);
            var firstAsSeenBySecond = await MembershipOfAsync(browserSecond, first);
            Assert.NotEqual(secondAsSeenByFirst, firstAsSeenBySecond);

            // Both tokens before the race: the loser's session loses this company the moment the winner commits, and a token fetched
            // after that is a 403 from the session check, not the disable's answer.
            var tokenFirst = await BffHarness.XsrfTokenAsync(browserFirst);
            var tokenSecond = await BffHarness.XsrfTokenAsync(browserSecond);
            var answers = await Task.WhenAll(
                DisableAsync(browserFirst, secondAsSeenByFirst, tokenFirst),
                DisableAsync(browserSecond, firstAsSeenBySecond, tokenSecond));

            // Exactly one wins. The loser is refused either by the last-administrator check (it got in while the winner held the
            // lock: 403) or, when it arrives after the winner committed, by the antiforgery check: that commit ended the loser's
            // session in this company (GH #6), so its token no longer matches the request's principal (400 bff.antiforgery).
            Assert.True(
                answers.Count(answer => answer.Status == HttpStatusCode.NoContent) == 1
                    && answers.Count(IsLosersAnswer) == 1,
                $"round {round}: {string.Join(", ", answers)}");

            // The company keeps exactly one active administrator: the winner.
            var winner = answers[0].Status == HttpStatusCode.NoContent ? (browserFirst, first, second) : (browserSecond, second, first);
            Assert.Equal("Active", (await MemberAsync(winner.Item1, winner.Item2)).GetProperty("status").GetString());
            Assert.Equal("Disabled", (await MemberAsync(winner.Item1, winner.Item3)).GetProperty("status").GetString());
        }
    }

    [Fact]
    public async Task An_administrator_disabled_before_their_own_disable_arrives_is_refused_and_the_company_keeps_one()
    {
        // The race above in its sequential order, every time: the winner commits first, then the loser's request arrives with the
        // token it fetched before. The winner's commit ended the loser's session in this company, so the antiforgery check refuses it.
        var first = $"late-a-{Guid.NewGuid():N}@example.com";
        var second = $"late-b-{Guid.NewGuid():N}@example.com";
        await _harness.SignUpAsync(first, "Late 1");
        await _harness.ConfirmAsync(first);
        await _harness.LoginAsync(first);
        Assert.Equal(HttpStatusCode.Created, (await _harness.InviteAsync(second, Roles("Admin"))).StatusCode);
        await _harness.AcceptInvitationAsync(second);

        var browserFirst = _harness.NewBrowser();
        var browserSecond = _harness.NewBrowser();
        await BffHarness.LoginAsync(browserFirst, first);
        await BffHarness.LoginAsync(browserSecond, second);
        var secondAsSeenByFirst = await MembershipOfAsync(browserFirst, second);
        var firstAsSeenBySecond = await MembershipOfAsync(browserSecond, first);
        var tokenFirst = await BffHarness.XsrfTokenAsync(browserFirst);
        var tokenSecond = await BffHarness.XsrfTokenAsync(browserSecond);

        var won = await DisableAsync(browserFirst, secondAsSeenByFirst, tokenFirst);
        var late = await DisableAsync(browserSecond, firstAsSeenBySecond, tokenSecond);

        Assert.Equal((HttpStatusCode.NoContent, (string?)null), won);
        Assert.Equal((HttpStatusCode.BadRequest, "bff.antiforgery"), late);
        Assert.Equal("Active", (await MemberAsync(browserFirst, first)).GetProperty("status").GetString());
        Assert.Equal("Disabled", (await MemberAsync(browserFirst, second)).GetProperty("status").GetString());
    }

    private static bool IsLosersAnswer((HttpStatusCode Status, string? Code) answer) =>
        answer.Status == HttpStatusCode.Forbidden
        || (answer.Status == HttpStatusCode.BadRequest && answer.Code == "bff.antiforgery");

    [Fact]
    public async Task A_membership_of_another_company_is_a_404()
    {
        await SignInAsync($"foreign-{Guid.NewGuid():N}@example.com", "Acme");

        var refused = await _harness.PostJsonAsync($"/api/identity/members/{Guid.NewGuid()}/disable", new { });

        Assert.Equal(HttpStatusCode.NotFound, refused.StatusCode);
        Assert.Equal("identity.member_not_found", Code(await refused.Content.ReadAsStringAsync(Ct)));
    }

    [Fact]
    public async Task An_auditor_reads_the_company_member_names_and_nothing_more_about_them()
    {
        // Another company's member, who must not show up.
        await _harness.SignUpAsync($"stranger-{Guid.NewGuid():N}@example.com", "Elsewhere");

        var owner = await SignInAsync($"owner-{Guid.NewGuid():N}@example.com", "Acme");
        var accountant = $"accountant-{Guid.NewGuid():N}@example.com";
        var seller = $"seller-{Guid.NewGuid():N}@example.com";
        foreach (var (email, role) in new[] { (accountant, "Accountant"), (seller, "Sales") })
        {
            Assert.Equal(HttpStatusCode.Created, (await _harness.InviteAsync(email, Roles(role))).StatusCode);
            await _harness.AcceptInvitationAsync(_harness.NewBrowser(), email);
        }

        // Invited and not yet accepted: never worked here, so the address stays out.
        Assert.Equal(
            HttpStatusCode.Created,
            (await _harness.InviteAsync($"pending-{Guid.NewGuid():N}@example.com", Roles("Sales"))).StatusCode);

        var auditor = _harness.NewBrowser();
        await BffHarness.LoginAsync(auditor, accountant);
        Assert.Equal(HttpStatusCode.Forbidden, (await auditor.GetAsync("/api/identity/members", Ct)).StatusCode);

        var names = await auditor.GetFromJsonAsync<JsonElement>("/api/identity/members/names", Ct);

        Assert.Equal(
            new[] { accountant, owner, seller }.Order(StringComparer.Ordinal),
            names.EnumerateArray().Select(name => name.GetProperty("email").GetString()!).Order(StringComparer.Ordinal));
        Assert.All(
            names.EnumerateArray(),
            name => Assert.Equal(["email", "userId"], name.EnumerateObject().Select(property => property.Name).Order(StringComparer.Ordinal)));

        var sales = _harness.NewBrowser();
        await BffHarness.LoginAsync(sales, seller);
        Assert.Equal(HttpStatusCode.Forbidden, (await sales.GetAsync("/api/identity/members/names", Ct)).StatusCode);
    }

    [Fact]
    public async Task Member_names_keep_a_disabled_member_and_never_list_an_invitation_nobody_accepted()
    {
        var owner = await SignInAsync($"owner-{Guid.NewGuid():N}@example.com", "Acme");
        var former = $"former-{Guid.NewGuid():N}@example.com";
        var waiting = $"waiting-{Guid.NewGuid():N}@example.com";
        var withdrawn = $"withdrawn-{Guid.NewGuid():N}@example.com";
        foreach (var email in new[] { former, waiting, withdrawn })
        {
            Assert.Equal(HttpStatusCode.Created, (await _harness.InviteAsync(email, Roles("Sales"))).StatusCode);
        }

        await _harness.AcceptInvitationAsync(_harness.NewBrowser(), former);
        var disabled = await _harness.PostJsonAsync(
            $"/api/identity/members/{await MembershipOfAsync(_harness.Client, former)}/disable", new { });
        Assert.Equal(HttpStatusCode.NoContent, disabled.StatusCode);
        var revoked = await _harness.PostJsonAsync(
            $"/api/identity/members/{await MembershipOfAsync(_harness.Client, withdrawn)}/invitation/revoke", new { });
        Assert.Equal(HttpStatusCode.NoContent, revoked.StatusCode);

        // A disabled membership is listed, so disabling a pending invitation would put an address nobody accepted on the list.
        var refused = await _harness.PostJsonAsync(
            $"/api/identity/members/{await MembershipOfAsync(_harness.Client, waiting)}/disable", new { });
        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        Assert.Equal("identity.invitation_pending", Code(await refused.Content.ReadAsStringAsync(Ct)));

        var names = await _harness.Client.GetFromJsonAsync<JsonElement>("/api/identity/members/names", Ct);

        Assert.Equal(
            new[] { former, owner }.Order(StringComparer.Ordinal),
            names.EnumerateArray().Select(name => name.GetProperty("email").GetString()!).Order(StringComparer.Ordinal));
    }

    private static string[] Roles(params string[] roles) => roles;

    private async Task<string> SignInAsync(string email, string company)
    {
        await _harness.SignUpAsync(email, company);
        await _harness.ConfirmAsync(email);
        await _harness.LoginAsync(email);
        return email;
    }

    private static async Task<JsonElement> MemberAsync(HttpClient client, string email)
    {
        var members = await client.GetFromJsonAsync<JsonElement>("/api/identity/members", Ct);
        return members.EnumerateArray().Single(m => m.GetProperty("email").GetString() == email);
    }

    private static async Task<Guid> MembershipOfAsync(HttpClient client, string email)
    {
        var members = await client.GetFromJsonAsync<JsonElement>("/api/identity/members", Ct);
        return members.EnumerateArray().Single(m => m.GetProperty("email").GetString() == email).GetProperty("membershipId").GetGuid();
    }

    /// <summary>Disables a membership with an antiforgery token the caller fetched beforehand.</summary>
    private static async Task<(HttpStatusCode Status, string? Code)> DisableAsync(HttpClient client, Guid membership, string xsrfToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, $"/api/identity/members/{membership}/disable")
        {
            Content = JsonContent.Create(new { }),
        };
        request.Headers.Add("X-XSRF-TOKEN", xsrfToken);
        using var response = await client.SendAsync(request, Ct);
        var body = await response.Content.ReadAsStringAsync(Ct);
        return (response.StatusCode, body.Length == 0 ? null : Code(body));
    }

    /// <summary>Companies where both users are active administrators, seeded through the owner connection.</summary>
    private async Task<List<TenantId>> SeedAdminCompaniesAsync(string first, string second, int count)
    {
        var tenants = new List<TenantId>();
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        for (var index = 0; index < count; index++)
        {
            var tenant = TenantId.New();
            tenants.Add(tenant);
            await TestDatabase.ExecuteAsync(
                owner,
                $"INSERT INTO identity.tenants (id, name, country_code, base_currency, created_at) VALUES ('{tenant.Value}', 'Race {index + 2}', 'PL', 'PLN', now())",
                Ct);
            await TestDatabase.ExecuteAsync(
                owner,
                $"INSERT INTO identity.tenant_roles (id, tenant_id, name) VALUES (gen_random_uuid(), '{tenant.Value}', 'Admin')",
                Ct);
            await TestDatabase.ExecuteAsync(
                owner,
                $"INSERT INTO identity.tenant_role_permissions (role_id, permission, tenant_id) SELECT id, '*', '{tenant.Value}' FROM identity.tenant_roles WHERE tenant_id = '{tenant.Value}' AND name = 'Admin'",
                Ct);

            foreach (var email in new[] { first, second })
            {
                await TestDatabase.ExecuteAsync(
                    owner,
                    $"INSERT INTO identity.tenant_memberships (id, user_id, tenant_id, status, created_at) SELECT gen_random_uuid(), id, '{tenant.Value}', 'Active', now() FROM identity.\"AspNetUsers\" WHERE email = '{email}'",
                    Ct);
                await TestDatabase.ExecuteAsync(
                    owner,
                    $"INSERT INTO identity.membership_roles (membership_id, role_id, tenant_id) SELECT m.id, r.id, '{tenant.Value}' FROM identity.tenant_memberships m JOIN identity.tenant_roles r ON r.tenant_id = m.tenant_id AND r.name = 'Admin' WHERE m.tenant_id = '{tenant.Value}' AND m.user_id = (SELECT id FROM identity.\"AspNetUsers\" WHERE email = '{email}')",
                    Ct);
            }
        }

        return tenants;
    }

    /// <summary>
    /// Adds the role "Manager", with the two member permissions, to the roles the member already holds (Sales in these tests), so the
    /// manager holds everything a Sales member holds and nothing an administrator alone holds.
    /// </summary>
    private async Task GrantManagerAsync(string email)
    {
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        var user = $"SELECT id FROM identity.\"AspNetUsers\" WHERE email = '{email}'";
        var tenant = $"SELECT tenant_id FROM identity.tenant_memberships WHERE user_id = ({user})";
        await TestDatabase.ExecuteAsync(owner, $"SELECT set_config('app.tenant_id', ({tenant})::text, false)", Ct);
        await TestDatabase.ExecuteAsync(
            owner,
            $"INSERT INTO identity.tenant_roles (id, tenant_id, name) SELECT gen_random_uuid(), ({tenant}), 'Manager' WHERE NOT EXISTS (SELECT 1 FROM identity.tenant_roles r WHERE r.tenant_id = ({tenant}) AND r.name = 'Manager')",
            Ct);
        await TestDatabase.ExecuteAsync(
            owner,
            "INSERT INTO identity.tenant_role_permissions (role_id, permission, tenant_id) SELECT r.id, p.permission, r.tenant_id FROM identity.tenant_roles r CROSS JOIN (VALUES ('identity.members.read'), ('identity.members.manage')) AS p(permission) WHERE r.name = 'Manager' AND NOT EXISTS (SELECT 1 FROM identity.tenant_role_permissions x WHERE x.role_id = r.id AND x.permission = p.permission)",
            Ct);
        await TestDatabase.ExecuteAsync(
            owner,
            $"INSERT INTO identity.membership_roles (membership_id, role_id, tenant_id) SELECT m.id, r.id, m.tenant_id FROM identity.tenant_memberships m JOIN identity.tenant_roles r ON r.tenant_id = m.tenant_id AND r.name = 'Manager' WHERE m.user_id = ({user})",
            Ct);
    }

    private static string? Code(string problem)
    {
        using var json = JsonDocument.Parse(problem);
        return json.RootElement.TryGetProperty("code", out var code) ? code.GetString() : null;
    }
}
