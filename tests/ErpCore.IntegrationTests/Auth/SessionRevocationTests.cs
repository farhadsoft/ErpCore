using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using ErpCore.Modules.Identity.Infrastructure;
using ErpCore.SharedKernel;
using Npgsql;

namespace ErpCore.IntegrationTests.Auth;

/// <summary>
/// Ending sessions on purpose (GH #6, PR 2): an administrator ends a member's sessions in their own company and nowhere else,
/// through the same gate as disabling the member (Security T78-15, T78-16); disabling a member ends that company's sessions in the
/// same transaction (T78-17); only the user's own password reset ends every session of the user, a lockout never does (T78-18);
/// and the audit row names the membership and the count, nothing secret or personal (T78-19).
/// </summary>
public sealed partial class SessionStoreTests
{
    private static readonly string[] TokenNames = ["refresh_token", "access_token", "id_token"];

    // ---- T78-15: company scope only ----

    [Fact]
    public async Task Revoking_a_member_ends_their_session_in_this_company_only_and_the_other_company_session_still_refreshes()
    {
        var scene = await TwoCompanyMemberAsync();

        var revoked = await RevokeAsync(scene.Admin, scene.MembershipA);

        Assert.Equal(HttpStatusCode.NoContent, revoked.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await scene.BrowserA.GetAsync("/bff/user", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await scene.BrowserB.GetAsync("/bff/user", Ct)).StatusCode);
        Assert.Equal([scene.TenantB.Value.ToString()], await SessionCompaniesAsync(scene.UserId));

        // Past the access token's life the host redeems the B session's refresh token: it was not revoked.
        _harness.Clock.Advance(TimeSpan.FromMinutes(20));
        Assert.Equal(HttpStatusCode.OK, (await scene.BrowserB.GetAsync("/bff/user", Ct)).StatusCode);
        Assert.Equal([scene.TenantB.Value.ToString()], await SessionCompaniesAsync(scene.UserId));
    }

    [Fact]
    public async Task Disabling_a_member_ends_their_session_in_this_company_at_once_and_the_other_company_session_stays()
    {
        var scene = await TwoCompanyMemberAsync();

        var disabled = await BffHarness.PostJsonAsync(scene.Admin, $"/api/identity/members/{scene.MembershipA}/disable", new { });

        // No clock change: the very next request is refused, on the host route and on the API alike (T78-17 c).
        Assert.Equal(HttpStatusCode.NoContent, disabled.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await scene.BrowserA.GetAsync("/bff/user", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await scene.BrowserA.GetAsync("/api/identity/me/tenants", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await scene.BrowserB.GetAsync("/bff/user", Ct)).StatusCode);
        Assert.Equal([scene.TenantB.Value.ToString()], await SessionCompaniesAsync(scene.UserId));
        _harness.Clock.Advance(TimeSpan.FromMinutes(20));
        Assert.Equal(HttpStatusCode.OK, (await scene.BrowserB.GetAsync("/bff/user", Ct)).StatusCode);
    }

    [Fact]
    public async Task Revoking_a_pending_invitation_is_refused_like_disabling_it_and_the_user_keeps_their_other_session()
    {
        var (adminEmail, _) = await NewCompanyAsync("revoke-admin");
        using var admin = _harness.NewBrowser();
        await BffHarness.LoginAsync(admin, adminEmail);
        var (userEmail, tenantB) = await NewCompanyAsync("revoke-invited");
        using var browserB = _harness.NewBrowser();
        await BffHarness.LoginAsync(browserB, userEmail);
        Assert.Equal(HttpStatusCode.NoContent, (await BffHarness.SwitchAsync(browserB, tenantB)).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await BffHarness.InviteAsync(admin, userEmail, ["Sales"])).StatusCode);
        var invitation = await MembershipOfAsync(admin, userEmail);

        var revoked = await RevokeAsync(admin, invitation);
        var disabled = await BffHarness.PostJsonAsync(admin, $"/api/identity/members/{invitation}/disable", new { });

        Assert.Equal(HttpStatusCode.Conflict, revoked.StatusCode);
        Assert.Equal(disabled.StatusCode, revoked.StatusCode);
        Assert.Equal("identity.invitation_pending", Code(await revoked.Content.ReadAsStringAsync(Ct)));
        Assert.Equal(Code(await disabled.Content.ReadAsStringAsync(Ct)), Code(await revoked.Content.ReadAsStringAsync(Ct)));
        Assert.Equal(HttpStatusCode.OK, (await browserB.GetAsync("/bff/user", Ct)).StatusCode);
        Assert.Equal([tenantB.Value.ToString()], await SessionCompaniesAsync(await UserIdAsync(userEmail)));
        Assert.Equal(0, await RevokedAuditRowsAsync(invitation));
    }

    [Fact]
    public async Task A_membership_of_another_company_is_the_same_not_found_as_an_unknown_id_and_its_sessions_stay()
    {
        var scene = await TwoCompanyMemberAsync();
        var foreign = await MembershipIdAsync(scene.UserId, scene.TenantB);

        var refused = await RevokeAsync(scene.Admin, foreign);
        var unknown = await RevokeAsync(scene.Admin, Guid.CreateVersion7());

        Assert.Equal(HttpStatusCode.NotFound, refused.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
        Assert.Equal(Problem(await unknown.Content.ReadAsStringAsync(Ct)), Problem(await refused.Content.ReadAsStringAsync(Ct)));
        Assert.Equal(HttpStatusCode.OK, (await scene.BrowserB.GetAsync("/bff/user", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await scene.BrowserA.GetAsync("/bff/user", Ct)).StatusCode);
        Assert.Equal(2, (await SessionCompaniesAsync(scene.UserId)).Count);
        Assert.Equal(0, await RevokedAuditRowsAsync(foreign));
    }

    // ---- T78-16: the gate of DisableAsync ----

    [Fact]
    public async Task A_member_manager_cannot_revoke_the_sessions_of_a_member_who_holds_more()
    {
        var (adminEmail, _) = await NewCompanyAsync("revoke-owner");
        using var admin = _harness.NewBrowser();
        await BffHarness.LoginAsync(admin, adminEmail);
        var managerEmail = $"revoke-manager-{Guid.NewGuid():N}@example.com";
        var accountantEmail = $"revoke-accountant-{Guid.NewGuid():N}@example.com";
        foreach (var (email, role) in new[] { (managerEmail, "Sales"), (accountantEmail, "Accountant") })
        {
            Assert.Equal(HttpStatusCode.Created, (await BffHarness.InviteAsync(admin, email, [role])).StatusCode);
            await _harness.AcceptInvitationAsync(_harness.NewBrowser(), email);
        }

        await GrantManagerAsync(managerEmail);
        using var accountant = _harness.NewBrowser();
        await BffHarness.LoginAsync(accountant, accountantEmail);
        using var manager = _harness.NewBrowser();
        await BffHarness.LoginAsync(manager, managerEmail);
        var target = await MembershipOfAsync(manager, accountantEmail);

        var refused = await RevokeAsync(manager, target);

        Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
        Assert.Equal("identity.cannot_manage_higher_member", Code(await refused.Content.ReadAsStringAsync(Ct)));
        Assert.Equal(HttpStatusCode.OK, (await accountant.GetAsync("/bff/user", Ct)).StatusCode);
        Assert.Single(await RowIdsAsync(accountantEmail));
        Assert.Equal(0, await RevokedAuditRowsAsync(target));
    }

    [Fact]
    public async Task An_administrator_cannot_revoke_their_own_sessions_through_the_member_route()
    {
        var (adminEmail, _) = await NewCompanyAsync("revoke-self");
        using var admin = _harness.NewBrowser();
        await BffHarness.LoginAsync(admin, adminEmail);
        var own = await MembershipOfAsync(admin, adminEmail);

        var refused = await RevokeAsync(admin, own);

        Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
        Assert.Equal("identity.cannot_revoke_own_sessions", Code(await refused.Content.ReadAsStringAsync(Ct)));
        Assert.Equal(HttpStatusCode.OK, (await admin.GetAsync("/bff/user", Ct)).StatusCode);
        Assert.Single(await RowIdsAsync(adminEmail));
        Assert.Equal(0, await RevokedAuditRowsAsync(own));
    }

    [Fact]
    public async Task Revoking_needs_members_manage_and_a_session()
    {
        var (adminEmail, _) = await NewCompanyAsync("revoke-perm");
        using var admin = _harness.NewBrowser();
        await BffHarness.LoginAsync(admin, adminEmail);
        var sellerEmail = $"revoke-seller-{Guid.NewGuid():N}@example.com";
        Assert.Equal(HttpStatusCode.Created, (await BffHarness.InviteAsync(admin, sellerEmail, ["Sales"])).StatusCode);
        await _harness.AcceptInvitationAsync(_harness.NewBrowser(), sellerEmail);
        using var seller = _harness.NewBrowser();
        await BffHarness.LoginAsync(seller, sellerEmail);
        var adminMembership = await MembershipOfAsync(admin, adminEmail);

        // A colleague with the same roles: the "holds more" rule lets the seller act on them, so only the permission refuses it.
        var colleagueEmail = $"revoke-colleague-{Guid.NewGuid():N}@example.com";
        Assert.Equal(HttpStatusCode.Created, (await BffHarness.InviteAsync(admin, colleagueEmail, ["Sales"])).StatusCode);
        await _harness.AcceptInvitationAsync(_harness.NewBrowser(), colleagueEmail);
        using var colleague = _harness.NewBrowser();
        await BffHarness.LoginAsync(colleague, colleagueEmail);
        var colleagueMembership = await MembershipOfAsync(admin, colleagueEmail);

        var forbidden = await RevokeAsync(seller, adminMembership);
        var forbiddenPeer = await RevokeAsync(seller, colleagueMembership);
        // A POST with no session and no Authorization header meets antiforgery first (400 bff.antiforgery, as for every POST); a
        // bearer token that is not one skips it and is refused by authentication.
        using var stranger = _harness.NewBrowser();
        using var anonymous = new HttpRequestMessage(HttpMethod.Post, $"/api/identity/members/{adminMembership}/sessions/revoke") { Content = JsonContent.Create(new { }) };
        anonymous.Headers.Authorization = new AuthenticationHeaderValue("Bearer", "not-a-token");
        var unauthorized = await stranger.SendAsync(anonymous, Ct);

        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, forbiddenPeer.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, unauthorized.StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await admin.GetAsync("/bff/user", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await colleague.GetAsync("/bff/user", Ct)).StatusCode);
        Assert.Equal(0, await RevokedAuditRowsAsync(adminMembership));
        Assert.Equal(0, await RevokedAuditRowsAsync(colleagueMembership));
    }

    [Fact]
    public async Task A_bearer_token_of_one_company_gets_not_found_for_a_membership_of_another()
    {
        var scene = await TwoCompanyMemberAsync();
        var foreign = await MembershipIdAsync(scene.UserId, scene.TenantB);
        var code = await _harness.AuthorizationCodeAsync(scene.Admin, "openid email profile offline_access");
        var redeemed = await _harness.RedeemAsync(code);
        Assert.Equal(HttpStatusCode.OK, redeemed.StatusCode);
        var accessToken = BffHarness.Json(await redeemed.Content.ReadAsStringAsync(Ct)).GetProperty("access_token").GetString()!;

        using var api = _harness.Factory.CreateClient(new() { BaseAddress = new Uri(BffHarness.PublicOrigin), AllowAutoRedirect = false, HandleCookies = false });
        using var request = new HttpRequestMessage(HttpMethod.Post, $"/api/identity/members/{foreign}/sessions/revoke") { Content = JsonContent.Create(new { }) };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        using var refused = await api.SendAsync(request, Ct);

        Assert.Equal(HttpStatusCode.NotFound, refused.StatusCode);
        Assert.Equal("identity.member_not_found", Code(await refused.Content.ReadAsStringAsync(Ct)));
        Assert.Equal(HttpStatusCode.OK, (await scene.BrowserB.GetAsync("/bff/user", Ct)).StatusCode);
        Assert.Equal(2, (await SessionCompaniesAsync(scene.UserId)).Count);
    }

    // ---- T78-17: both or neither ----

    [Fact]
    public async Task A_disable_whose_session_delete_fails_leaves_the_member_active_and_the_session_alive()
    {
        var scene = await TwoCompanyMemberAsync();

        HttpResponseMessage disabled;
        await using (var owner = await OwnerAsync())
        {
            await TestDatabase.ExecuteAsync(
                owner,
                $"""
                CREATE FUNCTION test_fail_session_delete() RETURNS trigger AS $$
                BEGIN RAISE EXCEPTION 'fault injection: the session cannot be deleted'; END;
                $$ LANGUAGE plpgsql;
                CREATE TRIGGER test_fail_session_delete BEFORE DELETE ON identity.bff_sessions
                  FOR EACH ROW WHEN (OLD.user_id = '{scene.UserId}') EXECUTE FUNCTION test_fail_session_delete();
                """,
                Ct);
            try
            {
                disabled = await BffHarness.PostJsonAsync(scene.Admin, $"/api/identity/members/{scene.MembershipA}/disable", new { });
            }
            finally
            {
                await TestDatabase.ExecuteAsync(
                    owner,
                    "DROP TRIGGER IF EXISTS test_fail_session_delete ON identity.bff_sessions; DROP FUNCTION IF EXISTS test_fail_session_delete();",
                    Ct);
            }
        }

        Assert.Equal(HttpStatusCode.InternalServerError, disabled.StatusCode);
        Assert.Equal(["Active"], await MembershipStatusAsync(scene.MembershipA));
        Assert.Equal(2, (await SessionCompaniesAsync(scene.UserId)).Count);
        Assert.Equal(HttpStatusCode.OK, (await scene.BrowserA.GetAsync("/bff/user", Ct)).StatusCode);
    }

    [Fact]
    public async Task A_revoke_whose_audit_row_fails_keeps_the_sessions_and_writes_no_row()
    {
        var scene = await TwoCompanyMemberAsync();

        HttpResponseMessage revoked;
        await using (var owner = await OwnerAsync())
        {
            await TestDatabase.ExecuteAsync(
                owner,
                """
                CREATE FUNCTION test_fail_session_audit() RETURNS trigger AS $$
                BEGIN RAISE EXCEPTION 'fault injection: the audit row cannot be written'; END;
                $$ LANGUAGE plpgsql;
                CREATE TRIGGER test_fail_session_audit BEFORE INSERT ON audit.entries
                  FOR EACH ROW WHEN (NEW.entity_type = 'identity.session' AND NEW.action = 'revoked') EXECUTE FUNCTION test_fail_session_audit();
                """,
                Ct);
            try
            {
                revoked = await RevokeAsync(scene.Admin, scene.MembershipA);
            }
            finally
            {
                await TestDatabase.ExecuteAsync(
                    owner,
                    "DROP TRIGGER IF EXISTS test_fail_session_audit ON audit.entries; DROP FUNCTION IF EXISTS test_fail_session_audit();",
                    Ct);
            }
        }

        Assert.Equal(HttpStatusCode.InternalServerError, revoked.StatusCode);
        Assert.Equal(2, (await SessionCompaniesAsync(scene.UserId)).Count);
        Assert.Equal(HttpStatusCode.OK, (await scene.BrowserA.GetAsync("/bff/user", Ct)).StatusCode);
        Assert.Equal(0, await RevokedAuditRowsAsync(scene.MembershipA));
    }

    [Fact]
    public async Task A_disable_whose_audit_row_fails_after_the_session_delete_keeps_the_member_active_and_their_sessions()
    {
        // Security L-3: the fault comes after the session delete has run, on the membership change's own audit row, so the
        // delete must roll back with it (T78-17: both or neither).
        var scene = await TwoCompanyMemberAsync();

        HttpResponseMessage disabled;
        await using (var owner = await OwnerAsync())
        {
            await TestDatabase.ExecuteAsync(
                owner,
                $"""
                CREATE FUNCTION test_fail_disable_audit() RETURNS trigger AS $$
                BEGIN RAISE EXCEPTION 'fault injection: the disable audit row cannot be written'; END;
                $$ LANGUAGE plpgsql;
                CREATE TRIGGER test_fail_disable_audit BEFORE INSERT ON audit.entries
                  FOR EACH ROW WHEN (NEW.entity_type = 'TenantMembership' AND NEW.action = 'Updated' AND NEW.entity_id = '{scene.MembershipA}')
                  EXECUTE FUNCTION test_fail_disable_audit();
                """,
                Ct);
            try
            {
                disabled = await BffHarness.PostJsonAsync(scene.Admin, $"/api/identity/members/{scene.MembershipA}/disable", new { });
            }
            finally
            {
                await TestDatabase.ExecuteAsync(
                    owner,
                    "DROP TRIGGER IF EXISTS test_fail_disable_audit ON audit.entries; DROP FUNCTION IF EXISTS test_fail_disable_audit();",
                    Ct);
            }
        }

        Assert.Equal(HttpStatusCode.InternalServerError, disabled.StatusCode);
        Assert.Equal(["Active"], await MembershipStatusAsync(scene.MembershipA));
        var companies = await SessionCompaniesAsync(scene.UserId);
        Assert.Contains(scene.TenantA.Value.ToString(), companies);
        Assert.Contains(scene.TenantB.Value.ToString(), companies);
        Assert.Equal(HttpStatusCode.OK, (await scene.BrowserA.GetAsync("/bff/user", Ct)).StatusCode);
    }

    [Fact]
    public async Task Renewing_a_session_a_disable_ended_brings_no_row_back()
    {
        var scene = await TwoCompanyMemberAsync();
        var ticket = await StoredTicketAsync(scene.SessionA);

        Assert.Equal(
            HttpStatusCode.NoContent,
            (await BffHarness.PostJsonAsync(scene.Admin, $"/api/identity/members/{scene.MembershipA}/disable", new { })).StatusCode);
        await AppStore().RenewAsync(scene.SessionA, ticket, Ct);

        Assert.Equal([scene.TenantB.Value.ToString()], await SessionCompaniesAsync(scene.UserId));
        Assert.Equal(HttpStatusCode.Unauthorized, (await scene.BrowserA.GetAsync("/bff/user", Ct)).StatusCode);
    }

    // ---- T78-18: the reset ends everything, a lockout nothing ----

    [Fact]
    public async Task A_password_reset_ends_the_users_sessions_in_every_company_at_once_and_refuses_their_refresh_tokens()
    {
        var scene = await TwoCompanyMemberAsync();
        var hostRefreshToken = _harness.HostRefreshToken();
        var (otherEmail, _) = await NewCompanyAsync("reset-bystander");
        using var other = _harness.NewBrowser();
        await BffHarness.LoginAsync(other, otherEmail);

        await ResetPasswordAsync(scene.UserEmail);

        Assert.Equal(HttpStatusCode.Unauthorized, (await scene.BrowserA.GetAsync("/bff/user", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await scene.BrowserB.GetAsync("/bff/user", Ct)).StatusCode);
        Assert.Empty(await SessionCompaniesAsync(scene.UserId));
        var refused = await _harness.RefreshAsBffAsync(hostRefreshToken);
        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        Assert.Equal("invalid_grant", BffHarness.Json(await refused.Content.ReadAsStringAsync(Ct)).GetProperty("error").GetString());

        // Nobody else is touched: the administrator and a stranger keep their sessions.
        Assert.Equal(HttpStatusCode.OK, (await scene.Admin.GetAsync("/bff/user", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await other.GetAsync("/bff/user", Ct)).StatusCode);
        Assert.Single(await RowIdsAsync(otherEmail));

        var (tenant, actor, changes) = Assert.Single(await SessionAuditAsync("audit.global_entries", "revoked_all", scene.UserId));
        Assert.Null(tenant);
        Assert.Equal(scene.UserId, actor);
        Assert.Equal(scene.UserId.ToString(), Field(changes, "userId"));
        Assert.Equal("2", Field(changes, "count"));
        Assert.DoesNotContain(scene.UserEmail, changes, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_reset_whose_audit_row_fails_keeps_the_sessions_and_the_refresh_token_because_openiddict_joins_its_transaction()
    {
        var scene = await TwoCompanyMemberAsync();
        var hostRefreshToken = _harness.HostRefreshToken();

        HttpResponseMessage reset;
        await using (var owner = await OwnerAsync())
        {
            await TestDatabase.ExecuteAsync(
                owner,
                """
                CREATE FUNCTION test_fail_reset_audit() RETURNS trigger AS $$
                BEGIN RAISE EXCEPTION 'fault injection: the reset audit row cannot be written'; END;
                $$ LANGUAGE plpgsql;
                CREATE TRIGGER test_fail_reset_audit BEFORE INSERT ON audit.global_entries
                  FOR EACH ROW WHEN (NEW.entity_type = 'identity.session' AND NEW.action = 'revoked_all') EXECUTE FUNCTION test_fail_reset_audit();
                """,
                Ct);
            try
            {
                reset = await PostResetAsync(scene.UserEmail);
            }
            finally
            {
                await TestDatabase.ExecuteAsync(
                    owner,
                    "DROP TRIGGER IF EXISTS test_fail_reset_audit ON audit.global_entries; DROP FUNCTION IF EXISTS test_fail_reset_audit();",
                    Ct);
            }
        }

        Assert.DoesNotContain("The password is saved", await reset.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
        Assert.Equal(2, (await SessionCompaniesAsync(scene.UserId)).Count);
        // The token revokes ran on the reset's own connection and transaction (Security C1, question 1): rolled back, the refresh
        // token still works. Had OpenIddict used a context of its own, they would have committed and this would be invalid_grant.
        Assert.Equal(HttpStatusCode.OK, (await _harness.RefreshAsBffAsync(hostRefreshToken)).StatusCode);
        Assert.Empty(await SessionAuditAsync("audit.global_entries", "revoked_all", scene.UserId));
    }

    [Fact]
    public async Task A_session_of_no_company_stays_after_a_company_revoke_and_ends_on_a_password_reset()
    {
        var scene = await TwoCompanyMemberAsync();
        await InsertRowAsync("no-company-row", scene.UserId, _harness.Clock.UtcNow.AddHours(1));

        Assert.Equal(HttpStatusCode.NoContent, (await RevokeAsync(scene.Admin, scene.MembershipA)).StatusCode);
        Assert.Equal([string.Empty, scene.TenantB.Value.ToString()], (await SessionCompaniesAsync(scene.UserId)).Order(StringComparer.Ordinal));

        await ResetPasswordAsync(scene.UserEmail);

        Assert.Empty(await SessionCompaniesAsync(scene.UserId));
    }

    [Fact]
    public async Task Revoking_a_member_with_no_session_left_is_a_204_with_an_audit_row_of_count_zero()
    {
        var scene = await TwoCompanyMemberAsync();

        Assert.Equal(HttpStatusCode.NoContent, (await RevokeAsync(scene.Admin, scene.MembershipA)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await RevokeAsync(scene.Admin, scene.MembershipA)).StatusCode);

        var rows = await SessionAuditAsync("audit.entries", "revoked", scene.MembershipA);
        Assert.Equal(["1", "0"], rows.Select(row => Field(row.Changes, "count")));
        Assert.Equal([scene.TenantB.Value.ToString()], await SessionCompaniesAsync(scene.UserId));
    }

    /// <summary>
    /// A sign-in and a revoke of the same user in the same company take their locks in one order (company row, user lock, rows), so
    /// running them side by side many times never deadlocks (Reviewer, PR 2): every store returns and every revoke answers 204.
    /// </summary>
    [Fact]
    public async Task Sign_ins_and_revokes_of_one_user_in_one_company_side_by_side_never_deadlock()
    {
        var scene = await TwoCompanyMemberAsync();
        var ticket = await StoredTicketAsync(scene.SessionA);
        var store = AppStore();

        for (var round = 0; round < 25; round++)
        {
            var stores = Enumerable.Range(0, 4).Select(_ => store.StoreAsync(ticket, Ct)).ToArray();
            var revoke = RevokeAsync(scene.Admin, scene.MembershipA);
            await Task.WhenAll(stores);
            Assert.True((await revoke).StatusCode == HttpStatusCode.NoContent, $"round {round}: the revoke answered {(int) (await revoke).StatusCode}");
        }
    }

    [Fact]
    public async Task Five_failed_sign_ins_that_lock_the_account_leave_its_session_alive()
    {
        var (victimEmail, _) = await NewCompanyAsync("lock-victim");
        using var victim = _harness.NewBrowser();
        await BffHarness.LoginAsync(victim, victimEmail);

        for (var attempt = 0; attempt < 5; attempt++)
        {
            await _harness.PostLoginAsync(victimEmail, "wrong-password-1A!");
        }

        await using (var owner = await OwnerAsync())
        {
            Assert.Equal(
                1,
                await TestDatabase.CountAsync(owner, $"SELECT count(*) FROM identity.\"AspNetUsers\" WHERE email = '{victimEmail}' AND lockout_end IS NOT NULL", Ct));
        }

        Assert.Equal(HttpStatusCode.OK, (await victim.GetAsync("/bff/user", Ct)).StatusCode);
        Assert.Single(await RowIdsAsync(victimEmail));
    }

    // ---- T78-19: the audit row ----

    [Fact]
    public async Task The_revoke_audit_row_names_the_membership_and_the_count_and_nothing_secret_or_personal()
    {
        var scene = await TwoCompanyMemberAsync("victim", "example.test");
        var rowKey = HostSessionCodec.Hash(scene.SessionA);
        var tokens = _harness.TokenResponses
            .SelectMany(response => TokenNames
                .Select(name => BffHarness.Json(response).TryGetProperty(name, out var token) ? token.GetString() : null))
            .OfType<string>()
            .ToList();
        var adminId = await UserIdAsync(scene.AdminEmail);

        Assert.Equal(HttpStatusCode.NoContent, (await RevokeAsync(scene.Admin, scene.MembershipA)).StatusCode);

        var (tenant, actor, changes) = Assert.Single(await SessionAuditAsync("audit.entries", "revoked", scene.MembershipA));
        Assert.Equal(scene.TenantA.Value, tenant);
        Assert.Equal(adminId, actor);
        Assert.Equal(scene.MembershipA.ToString(), Field(changes, "membershipId"));
        Assert.Equal("1", Field(changes, "count"));
        foreach (var forbidden in tokens.Concat([scene.UserEmail, scene.AdminEmail, scene.SessionA, rowKey, "eyJ", "@"]))
        {
            Assert.DoesNotContain(forbidden, changes, StringComparison.Ordinal);
        }

        // A second call ends nothing and still writes its own row; a refused call writes none (the gate tests above).
        Assert.Equal(HttpStatusCode.NoContent, (await RevokeAsync(scene.Admin, scene.MembershipA)).StatusCode);
        Assert.Equal(["1", "0"], (await SessionAuditAsync("audit.entries", "revoked", scene.MembershipA)).Select(row => Field(row.Changes, "count")));
    }

    // ---- helpers ----

    /// <summary>
    /// An administrator of company A (signed in, in their own browser) and a user who owns company B and is an Active Sales member
    /// of A, with one session in each company, each in its own browser.
    /// </summary>
    private async Task<TwoCompanyScene> TwoCompanyMemberAsync(string userPrefix = "revoke-user", string domain = "example.com")
    {
        var (adminEmail, tenantA) = await NewCompanyAsync("revoke-admin");
        var admin = _harness.NewBrowser();
        await BffHarness.LoginAsync(admin, adminEmail);

        var (userEmail, tenantB) = await NewCompanyAsync(userPrefix, domain);
        var browserB = _harness.NewBrowser();
        await BffHarness.LoginAsync(browserB, userEmail);
        Assert.Equal(HttpStatusCode.Created, (await BffHarness.InviteAsync(admin, userEmail, ["Sales"])).StatusCode);
        await AcceptOnInvitationsPageAsync(browserB);
        Assert.Equal(HttpStatusCode.NoContent, (await BffHarness.SwitchAsync(browserB, tenantB)).StatusCode);

        var browserA = _harness.NewBrowser();
        await BffHarness.LoginAsync(browserA, userEmail);
        var switchedA = await BffHarness.SwitchAsync(browserA, tenantA);
        Assert.Equal(HttpStatusCode.NoContent, switchedA.StatusCode);

        var userId = await UserIdAsync(userEmail);
        var companies = await SessionCompaniesAsync(userId);
        Assert.Equal(new[] { tenantA.Value.ToString(), tenantB.Value.ToString() }.Order(StringComparer.Ordinal), companies.Order(StringComparer.Ordinal));

        return new TwoCompanyScene(
            admin,
            adminEmail,
            tenantA,
            userEmail,
            userId,
            tenantB,
            browserA,
            SessionIdOf(LastCookie(switchedA)),
            browserB,
            await MembershipIdAsync(userId, tenantA));
    }

    /// <summary>A confirmed user who signed up their own company: its owner and administrator.</summary>
    private async Task<(string Email, TenantId Tenant)> NewCompanyAsync(string prefix, string domain = "example.com")
    {
        var email = $"{prefix}-{Guid.NewGuid():N}@{domain}";
        var tenant = await _harness.SignUpAsync(email, $"Co {prefix}");
        await _harness.ConfirmAsync(email);
        return (email, tenant);
    }

    /// <summary>A user who already has a password accepts their one pending invitation on the invitations page, in their own session.</summary>
    private static async Task AcceptOnInvitationsPageAsync(HttpClient browser)
    {
        var page = await browser.GetAsync("/Account/Invitations", Ct);
        Assert.Equal(HttpStatusCode.OK, page.StatusCode);
        var html = await page.Content.ReadAsStringAsync(Ct);
        var accepted = await browser.PostAsync("/Account/Invitations", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["invitationId"] = BffHarness.HiddenValue(html, "invitationId"),
            ["__RequestVerificationToken"] = BffHarness.HiddenValue(html, "__RequestVerificationToken"),
        }), Ct);
        Assert.Contains("The invitation is accepted", await accepted.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
    }

    private static Task<HttpResponseMessage> RevokeAsync(HttpClient browser, Guid membership) =>
        BffHarness.PostJsonAsync(browser, $"/api/identity/members/{membership}/sessions/revoke", new { });

    private static async Task<Guid> MembershipOfAsync(HttpClient client, string email)
    {
        var members = await client.GetFromJsonAsync<JsonElement>("/api/identity/members", Ct);
        return members.EnumerateArray().Single(m => m.GetProperty("email").GetString() == email).GetProperty("membershipId").GetGuid();
    }

    private async Task<Guid> MembershipIdAsync(Guid userId, TenantId tenant)
    {
        await using var owner = await OwnerAsync();
        return Guid.Parse(Assert.Single(await TestDatabase.StringsAsync(
            owner,
            $"SELECT id::text FROM identity.tenant_memberships WHERE user_id = '{userId}' AND tenant_id = '{tenant.Value}'",
            Ct)));
    }

    private async Task<List<string>> MembershipStatusAsync(Guid membership)
    {
        await using var owner = await OwnerAsync();
        return await TestDatabase.StringsAsync(owner, $"SELECT status FROM identity.tenant_memberships WHERE id = '{membership}'", Ct);
    }

    /// <summary>The company of every session row of the user.</summary>
    private async Task<List<string>> SessionCompaniesAsync(Guid userId)
    {
        await using var owner = await OwnerAsync();
        return await TestDatabase.StringsAsync(
            owner,
            $"SELECT coalesce(tenant_id::text, '') FROM identity.bff_sessions WHERE user_id = '{userId}' ORDER BY created_at",
            Ct);
    }

    private async Task<long> RevokedAuditRowsAsync(Guid target)
    {
        await using var owner = await OwnerAsync();
        return await TestDatabase.CountAsync(
            owner,
            $"SELECT count(*) FROM audit.entries WHERE entity_type = 'identity.session' AND action = 'revoked' AND entity_id = '{target}'",
            Ct);
    }

    private async Task<List<(Guid? Tenant, Guid? Actor, string Changes)>> SessionAuditAsync(string table, string action, Guid target)
    {
        await using var owner = await OwnerAsync();
        await using var command = new NpgsqlCommand(
            $"SELECT {(table == "audit.entries" ? "tenant_id" : "NULL::uuid")}, user_id, changes::text FROM {table} WHERE entity_type = 'identity.session' AND action = @action AND entity_id = @target ORDER BY occurred_at, id",
            owner);
        command.Parameters.AddWithValue("action", action);
        command.Parameters.AddWithValue("target", target.ToString());
        var rows = new List<(Guid?, Guid?, string)>();
        await using var reader = await command.ExecuteReaderAsync(Ct);
        while (await reader.ReadAsync(Ct))
        {
            rows.Add((
                reader.IsDBNull(0) ? null : reader.GetGuid(0),
                reader.IsDBNull(1) ? null : reader.GetGuid(1),
                reader.GetString(2)));
        }

        return rows;
    }

    private static string? Field(string changes, string field)
    {
        using var json = JsonDocument.Parse(changes);
        return json.RootElement.EnumerateArray()
            .Where(change => change.GetProperty("field").GetString() == field)
            .Select(change => change.GetProperty("new").GetString())
            .Single();
    }

    /// <summary>Adds a "Manager" role (members.read and members.manage) to the roles the member holds in their one company.</summary>
    private async Task GrantManagerAsync(string email)
    {
        await using var owner = await OwnerAsync();
        var user = $"SELECT id FROM identity.\"AspNetUsers\" WHERE email = '{email}'";
        var tenant = $"SELECT tenant_id FROM identity.tenant_memberships WHERE user_id = ({user})";
        await TestDatabase.ExecuteAsync(owner, $"SELECT set_config('app.tenant_id', ({tenant})::text, false)", Ct);
        await TestDatabase.ExecuteAsync(
            owner,
            $"INSERT INTO identity.tenant_roles (id, tenant_id, name) SELECT gen_random_uuid(), ({tenant}), 'Manager' WHERE NOT EXISTS (SELECT 1 FROM identity.tenant_roles r WHERE r.tenant_id = ({tenant}) AND r.name = 'Manager')",
            Ct);
        await TestDatabase.ExecuteAsync(
            owner,
            $"INSERT INTO identity.tenant_role_permissions (role_id, permission, tenant_id) SELECT r.id, p.permission, r.tenant_id FROM identity.tenant_roles r CROSS JOIN (VALUES ('identity.members.read'), ('identity.members.manage')) AS p(permission) WHERE r.name = 'Manager' AND r.tenant_id = ({tenant}) AND NOT EXISTS (SELECT 1 FROM identity.tenant_role_permissions x WHERE x.role_id = r.id AND x.permission = p.permission)",
            Ct);
        await TestDatabase.ExecuteAsync(
            owner,
            $"INSERT INTO identity.membership_roles (membership_id, role_id, tenant_id) SELECT m.id, r.id, m.tenant_id FROM identity.tenant_memberships m JOIN identity.tenant_roles r ON r.tenant_id = m.tenant_id AND r.name = 'Manager' WHERE m.user_id = ({user})",
            Ct);
    }

    /// <summary>"Forgot password" and the emailed link, in a browser of its own.</summary>
    private async Task ResetPasswordAsync(string email) =>
        Assert.Contains("The password is saved", await (await PostResetAsync(email)).Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);

    private async Task<HttpResponseMessage> PostResetAsync(string email)
    {
        using var browser = _harness.NewBrowser();
        var forgot = await (await browser.GetAsync("/Account/ForgotPassword", Ct)).Content.ReadAsStringAsync(Ct);
        Assert.Equal(HttpStatusCode.OK, (await browser.PostAsync("/Account/ForgotPassword", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["Email"] = email,
            ["__RequestVerificationToken"] = BffHarness.HiddenValue(forgot, "__RequestVerificationToken"),
        }), Ct)).StatusCode);

        var link = BffHarness.Link(_harness.Emails.Messages.Last(m => m.To == email && m.Subject == "Reset your ErpCore password").Text);
        var query = System.Web.HttpUtility.ParseQueryString(link.Query);
        var html = await (await browser.GetAsync(link.PathAndQuery, Ct)).Content.ReadAsStringAsync(Ct);
        var reset = await browser.PostAsync("/Account/ResetPassword", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["UserId"] = query["userId"]!,
            ["Code"] = query["code"]!,
            ["NewPassword"] = "N3w!Passw0rd#ABC",
            ["__RequestVerificationToken"] = BffHarness.HiddenValue(html, "__RequestVerificationToken"),
        }), Ct);
        await reset.Content.LoadIntoBufferAsync(Ct);
        return reset;
    }

    private static string? Code(string problem)
    {
        using var json = JsonDocument.Parse(problem);
        return json.RootElement.TryGetProperty("code", out var code) ? code.GetString() : null;
    }

    /// <summary>A problem body without its per-request trace id: what an outsider could compare.</summary>
    private static string Problem(string problem)
    {
        using var json = JsonDocument.Parse(problem);
        return string.Join(
            "|",
            json.RootElement.EnumerateObject()
                .Where(property => property.Name is not ("traceId" or "instance"))
                .OrderBy(property => property.Name, StringComparer.Ordinal)
                .Select(property => $"{property.Name}={property.Value.GetRawText()}"));
    }

    private sealed record TwoCompanyScene(
        HttpClient Admin,
        string AdminEmail,
        TenantId TenantA,
        string UserEmail,
        Guid UserId,
        TenantId TenantB,
        HttpClient BrowserA,
        string SessionA,
        HttpClient BrowserB,
        Guid MembershipA);
}
