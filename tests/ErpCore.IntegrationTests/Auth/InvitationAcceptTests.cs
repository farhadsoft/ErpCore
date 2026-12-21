using System.Net;
using ErpCore.SharedKernel;
using Npgsql;

namespace ErpCore.IntegrationTests.Auth;

/// <summary>
/// An invitation is accepted from any browser, not only the inviter's: the accept publishes the invited company before the save, so
/// the membership change and its audit row are written for that company while the session names none. Row-level security is
/// unchanged: a row for a company other than the one the connection carries is still refused.
/// </summary>
public sealed class InvitationAcceptTests(PostgresFixture postgres) : IAsyncLifetime, IClassFixture<PostgresFixture>
{
    private BffHarness _harness = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public ValueTask InitializeAsync()
    {
        _harness = new BffHarness(postgres);
        return _harness.InitializeAsync();
    }

    public ValueTask DisposeAsync() => _harness.DisposeAsync();

    [Fact]
    public async Task An_invitation_is_accepted_in_a_fresh_browser_and_the_audit_row_names_the_invited_company()
    {
        var admin = $"invite-admin-{Guid.NewGuid():N}@example.com";
        await _harness.SignUpAsync(admin, "Acme");
        await _harness.ConfirmAsync(admin);
        await _harness.LoginAsync(admin);

        var invited = $"invite-fresh-{Guid.NewGuid():N}@example.com";
        Assert.Equal(HttpStatusCode.Created, (await _harness.InviteAsync(invited, ["Sales"])).StatusCode);
        var invitedUserId = _harness.InvitationLinkFor(invited).UserId;

        // A browser of the invited member's own: no cookie from the administrator's session, so the session names no company.
        var fresh = _harness.NewBrowser();
        await _harness.AcceptInvitationAsync(fresh, invited);

        await using var owner = new NpgsqlConnection(_harness.OwnerConnectionString);
        await owner.OpenAsync(Ct);
        var membership = await TestDatabase.StringsAsync(
            owner,
            $"SELECT tenant_id::text || '|' || status FROM identity.tenant_memberships WHERE user_id = '{invitedUserId}'",
            Ct);
        var accepted = Assert.Single(membership);
        var (tenantId, status) = (accepted.Split('|')[0], accepted.Split('|')[1]);
        Assert.Equal("Active", status);

        // The trail row names the invited company and the accepting user, which only holds when the save published the company.
        var audit = await TestDatabase.StringsAsync(
            owner,
            $"""
             SELECT tenant_id::text || '|' || coalesce(user_id::text, '') || '|' || action
               FROM audit.entries
              WHERE entity_type = 'TenantMembership' AND entity_id = (
                    SELECT id::text FROM identity.tenant_memberships WHERE user_id = '{invitedUserId}')
             """,
            Ct);
        Assert.Contains(audit, row => row == $"{tenantId}|{invitedUserId}|Updated");
    }

    [Fact]
    public async Task Accepting_another_users_invitation_is_refused()
    {
        var admin = $"invite-owner-{Guid.NewGuid():N}@example.com";
        await _harness.SignUpAsync(admin, "Acme");
        await _harness.ConfirmAsync(admin);
        await _harness.LoginAsync(admin);

        var mine = $"invite-mine-{Guid.NewGuid():N}@example.com";
        var theirs = $"invite-theirs-{Guid.NewGuid():N}@example.com";
        Assert.Equal(HttpStatusCode.Created, (await _harness.InviteAsync(mine, ["Sales"])).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await _harness.InviteAsync(theirs, ["Sales"])).StatusCode);
        var myLink = _harness.InvitationLinkFor(mine);
        var theirUserId = _harness.InvitationLinkFor(theirs).UserId;

        await using var owner = new NpgsqlConnection(_harness.OwnerConnectionString);
        await owner.OpenAsync(Ct);
        var theirInvitation = Assert.Single(await TestDatabase.StringsAsync(
            owner,
            $"SELECT id::text FROM identity.tenant_memberships WHERE user_id = '{theirUserId}'",
            Ct));

        // A second company invites me too, so the signed-in invitations page has a form after my first acceptance.
        var other = _harness.NewBrowser();
        var otherAdmin = $"invite-other-admin-{Guid.NewGuid():N}@example.com";
        await _harness.SignUpAsync(otherAdmin, "Other");
        await _harness.ConfirmAsync(otherAdmin);
        await BffHarness.LoginAsync(other, otherAdmin);
        Assert.Equal(HttpStatusCode.Created, (await BffHarness.InviteAsync(other, mine, ["Sales"])).StatusCode);

        // My own link sets my password, accepts my invitation and signs me in. The invitations page, with its form token, is then the
        // place to post the other member's invitation id, which it must refuse: that id is not mine.
        var browser = _harness.NewBrowser();
        var mineAccepted = await BffHarness.PostInvitationLinkAsync(browser, myLink);
        Assert.Contains(BffHarness.InvitationAccepted, await mineAccepted.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
        var invitations = await browser.GetAsync("/Account/Invitations", Ct);
        Assert.Equal(HttpStatusCode.OK, invitations.StatusCode);
        var invitationsHtml = await invitations.Content.ReadAsStringAsync(Ct);

        var refused = await browser.PostAsync(
            "/Account/Invitations",
            new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["invitationId"] = theirInvitation,
                ["__RequestVerificationToken"] = Hidden(invitationsHtml, "__RequestVerificationToken"),
            }),
            Ct);
        Assert.Equal(HttpStatusCode.OK, refused.StatusCode);
        Assert.Contains("This invitation is not valid any more.", await refused.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);

        var statuses = await TestDatabase.StringsAsync(
            owner,
            $"""
             SELECT u.email || ':' || m.status
               FROM identity.tenant_memberships m
               JOIN identity."AspNetUsers" u ON u.id = m.user_id
              WHERE u.email IN ('{mine}', '{theirs}')
             """,
            Ct);
        Assert.Contains($"{theirs}:Invited", statuses);
        Assert.Contains($"{mine}:Active", statuses);
        Assert.DoesNotContain($"{theirs}:Active", statuses);
    }

    [Fact]
    public async Task The_audit_row_of_another_company_is_still_refused()
    {
        var admin = $"invite-rls-{Guid.NewGuid():N}@example.com";
        await _harness.SignUpAsync(admin, "Acme");
        await _harness.ConfirmAsync(admin);
        await _harness.LoginAsync(admin);

        var invited = $"invite-rls-user-{Guid.NewGuid():N}@example.com";
        Assert.Equal(HttpStatusCode.Created, (await _harness.InviteAsync(invited, ["Sales"])).StatusCode);
        var invitedUserId = _harness.InvitationLinkFor(invited).UserId;
        await _harness.AcceptInvitationAsync(_harness.NewBrowser(), invited);

        await using var owner = new NpgsqlConnection(_harness.OwnerConnectionString);
        await owner.OpenAsync(Ct);
        var invitedTenant = Assert.Single(await TestDatabase.StringsAsync(
            owner,
            $"SELECT tenant_id::text FROM identity.tenant_memberships WHERE user_id = '{invitedUserId}'",
            Ct));

        // A second company, so the connection below carries a company that is not the one the row names.
        var otherTenant = (await _harness.SignUpAsync(
            $"invite-other-{Guid.NewGuid():N}@example.com",
            $"Other-{Guid.NewGuid():N}")).Value.ToString();

        await using var app = await TestDatabase.OpenAppConnectionAsync(
            postgres.AppConnectionString,
            new TenantId(Guid.Parse(otherTenant)),
            Ct);
        var refused = await Assert.ThrowsAsync<PostgresException>(() => TestDatabase.ExecuteAsync(
            app,
            $"""
             INSERT INTO audit.entries (id, tenant_id, entity_type, entity_id, action, changes, user_id, occurred_at)
             VALUES (gen_random_uuid(), '{invitedTenant}', 'TenantMembership', '{Guid.NewGuid()}', 'Updated', '[]'::jsonb, NULL, now())
             """,
            Ct));
        Assert.Equal("42501", refused.SqlState);
    }

    private static string Hidden(string html, string name)
    {
        var match = System.Text.RegularExpressions.Regex.Match(html, "name=\"" + System.Text.RegularExpressions.Regex.Escape(name) + "\"[^>]*value=\"([^\"]*)\"");
        Assert.True(match.Success, $"The page has no hidden field {name}.");
        return match.Groups[1].Value;
    }
}
