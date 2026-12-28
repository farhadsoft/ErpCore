using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using ErpCore.Infrastructure.Tenancy;
using ErpCore.Modules.Identity.Domain;
using ErpCore.Modules.Identity.Infrastructure;
using ErpCore.SharedKernel;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace ErpCore.IntegrationTests.Auth;

/// <summary>
/// An invitation's life after it is sent: it expires on the database's clock, the company sends it again or withdraws it, and a
/// user without a password answers it through a link bound to that one invitation, which dies with it. The harness clock does not move,
/// so a resend or a re-invite keeps the expiry and changes only the nonce: the old link must die on the nonce alone. The tests move the expiry on the database side (inside the company, where the
/// guard trigger lets an administrator change it), never the application's clock.
/// </summary>
public sealed class InvitationLifecycleTests(PostgresFixture postgres) : IAsyncLifetime, IClassFixture<PostgresFixture>
{
    private const string LinkInvalid = "This link is no longer valid. Ask for a new invitation.";

    private static readonly string[] AzerbaijaniMonths =
        ["yanvar", "fevral", "mart", "aprel", "may", "iyun", "iyul", "avqust", "sentyabr", "oktyabr", "noyabr", "dekabr"];

    private BffHarness _harness = null!;

    /// <summary>The administrator <see cref="AdminAsync"/> signed in on the harness client.</summary>
    private string _admin = string.Empty;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public ValueTask InitializeAsync()
    {
        // The shortest gap between two emails to one address (ERPCO-310); a test that sends again first moves past it.
        _harness = new BffHarness(postgres, new Dictionary<string, string?> { ["Identity__Invitations__RecipientCooldownMinutes"] = "1" });
        return _harness.InitializeAsync();
    }

    public ValueTask DisposeAsync() => _harness.DisposeAsync();

    [Fact]
    public async Task An_expired_invitation_is_marked_and_cannot_be_accepted_by_a_signed_in_user()
    {
        var company = await AdminAsync();
        var invited = $"life-expired-{Guid.NewGuid():N}@example.com";
        await _harness.SignUpAsync(invited, "Elsewhere");
        await _harness.ConfirmAsync(invited);
        Assert.Equal(HttpStatusCode.Created, (await _harness.InviteAsync(invited, ["Sales"])).StatusCode);
        var membership = await MembershipOfAsync(invited, company);
        await ExpireAsync(company, membership);

        // A second company's invitation, still valid: the page lists both, and only the valid one has an Accept button.
        var other = _harness.NewBrowser();
        var otherAdmin = $"life-other-{Guid.NewGuid():N}@example.com";
        await _harness.SignUpAsync(otherAdmin, "Other");
        await _harness.ConfirmAsync(otherAdmin);
        await BffHarness.LoginAsync(other, otherAdmin);
        Assert.Equal(HttpStatusCode.Created, (await BffHarness.InviteAsync(other, invited, ["Sales"])).StatusCode);

        var browser = _harness.NewBrowser();
        await BffHarness.LoginAsync(browser, invited);
        var page = await browser.GetAsync("/Account/Invitations", Ct);
        var html = await page.Content.ReadAsStringAsync(Ct);
        Assert.Contains("This invitation has expired", html, StringComparison.Ordinal);
        Assert.DoesNotContain($"value=\"{membership}\"", html, StringComparison.Ordinal);
        Assert.Single(Regex.Matches(html, "name=\"invitationId\""));

        // A form posted anyway (an old tab) is refused with the specific reason, and the row stays pending.
        var accepted = await browser.PostAsync(
            "/Account/Invitations",
            new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["invitationId"] = membership.ToString(),
                ["__RequestVerificationToken"] = Hidden(html, "__RequestVerificationToken"),
            }),
            Ct);
        Assert.Equal(HttpStatusCode.OK, accepted.StatusCode);
        Assert.Contains("This invitation has expired.", await accepted.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
        Assert.Equal("Invited", await StatusAsync(membership));
    }

    [Fact]
    public async Task A_new_user_sets_a_password_and_joins_through_a_link_that_is_not_a_reset_token()
    {
        await AdminAsync();
        var invited = $"life-new-{Guid.NewGuid():N}@example.com";
        Assert.Equal(HttpStatusCode.Created, (await _harness.InviteAsync(invited, ["Sales"])).StatusCode);
        var link = _harness.InvitationLinkFor(invited);
        Assert.Equal("/Account/AcceptInvitation", link.Uri.AbsolutePath);

        // The code is an invitation token: the reset page does not take it, and no password is set through it.
        var browser = _harness.NewBrowser();
        var resetPage = await browser.GetAsync($"/Account/ResetPassword?userId={link.UserId}&code={Uri.EscapeDataString(link.Code)}", Ct);
        var reset = await browser.PostAsync(
            "/Account/ResetPassword",
            new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["UserId"] = link.UserId.ToString(),
                ["Code"] = link.Code,
                ["NewPassword"] = BffHarness.Password,
                ["__RequestVerificationToken"] = Hidden(await resetPage.Content.ReadAsStringAsync(Ct), "__RequestVerificationToken"),
            }),
            Ct);
        Assert.DoesNotContain("The password is saved", await reset.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
        Assert.Equal("", await PasswordHashAsync(invited));

        await _harness.AcceptInvitationAsync(_harness.NewBrowser(), invited);

        Assert.Equal("Active", await StatusAsync(link.MembershipId));
        await BffHarness.LoginAsync(_harness.NewBrowser(), invited);
    }

    [Fact]
    public async Task The_link_page_names_the_company_the_address_and_the_roles_only_while_the_link_works()
    {
        var company = await AdminAsync();
        var invited = $"life-names-{Guid.NewGuid():N}@example.com";
        var lapsed = $"life-names-lapsed-{Guid.NewGuid():N}@example.com";
        Assert.Equal(HttpStatusCode.Created, (await _harness.InviteAsync(invited, ["Cashier"])).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await _harness.InviteAsync(lapsed, ["Cashier"])).StatusCode);
        var link = _harness.InvitationLinkFor(invited);
        var expired = _harness.InvitationLinkFor(lapsed);
        await ExpireAsync(company, expired.MembershipId);
        var browser = _harness.NewBrowser();
        async Task<string> PageAsync(Uri uri) => WebUtility.HtmlDecode(await browser.GetStringAsync(uri.PathAndQuery, Ct));
        static void Names(string page, string email)
        {
            Assert.Contains("Company: Acme", page, StringComparison.Ordinal);
            Assert.Contains($"Email: {email}", page, StringComparison.Ordinal);
            Assert.Contains("Roles: Cashier", page, StringComparison.Ordinal);
        }

        static void NamesNothing(string page)
        {
            Assert.DoesNotContain("Acme", page, StringComparison.Ordinal);
            Assert.DoesNotContain("life-names", page, StringComparison.Ordinal);
            Assert.DoesNotContain("Roles:", page, StringComparison.Ordinal);
        }

        Names(await PageAsync(link.Uri), invited);
        // A password the rules refuse leaves the invitation as it was, and the page still says whose it is.
        var weak = await BffHarness.PostInvitationLinkAsync(browser, link, password: "short");
        Names(WebUtility.HtmlDecode(await weak.Content.ReadAsStringAsync(Ct)), invited);

        // Somebody else's token, and an invitation that has run out: the form, and not a word about either.
        NamesNothing(await PageAsync(new Uri(link.Uri.AbsoluteUri.Replace(Uri.EscapeDataString(link.Code), Uri.EscapeDataString(expired.Code), StringComparison.Ordinal))));
        NamesNothing(await PageAsync(expired.Uri));
        Assert.Equal("Invited", await StatusAsync(link.MembershipId));
    }

    [Fact]
    public async Task An_existing_user_gets_a_link_that_carries_no_token()
    {
        await AdminAsync();
        var existing = $"life-existing-{Guid.NewGuid():N}@example.com";
        await _harness.SignUpAsync(existing, "Own company");
        await _harness.ConfirmAsync(existing);

        Assert.Equal(HttpStatusCode.Created, (await _harness.InviteAsync(existing, ["Sales"])).StatusCode);

        var message = _harness.Emails.Messages.Last(m => m.To == existing);
        Assert.Equal(["https://localhost/Account/Invitations"], Regex.Matches(message.Text, "https://[^\\s\"]+").Select(match => match.Value));
        Assert.DoesNotContain("code=", message.Html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Every_dead_link_gets_the_same_answer()
    {
        var company = await AdminAsync();
        var addresses = Enumerable.Range(0, 4).Select(index => $"life-dead-{index}-{Guid.NewGuid():N}@example.com").ToArray();
        foreach (var address in addresses)
        {
            Assert.Equal(HttpStatusCode.Created, (await _harness.InviteAsync(address, ["Sales"])).StatusCode);
        }

        var (pending, expired, revoked, used) = (
            _harness.InvitationLinkFor(addresses[0]),
            _harness.InvitationLinkFor(addresses[1]),
            _harness.InvitationLinkFor(addresses[2]),
            _harness.InvitationLinkFor(addresses[3]));
        await ExpireAsync(company, expired.MembershipId);
        await RevokeInDatabaseAsync(company, revoked.MembershipId);
        await _harness.AcceptInvitationAsync(_harness.NewBrowser(), addresses[3]);

        // Another invitation's token, an invitation nobody sent, an expired one, a revoked one and a link already used: one answer.
        var answers = new Dictionary<string, HttpResponseMessage>
        {
            ["wrong token"] = await BffHarness.PostInvitationLinkAsync(_harness.NewBrowser(), pending, code: expired.Code),
            ["unknown invitation"] = await BffHarness.PostInvitationLinkAsync(_harness.NewBrowser(), pending, membershipId: Guid.NewGuid()),
            ["expired"] = await BffHarness.PostInvitationLinkAsync(_harness.NewBrowser(), expired),
            ["revoked"] = await BffHarness.PostInvitationLinkAsync(_harness.NewBrowser(), revoked),
            ["used"] = await BffHarness.PostInvitationLinkAsync(_harness.NewBrowser(), used, password: "An0ther!Passw0rd#"),
        };

        var bodies = new Dictionary<string, string>();
        foreach (var (name, answer) in answers)
        {
            Assert.True(answer.StatusCode == HttpStatusCode.OK, $"{name}: {(int) answer.StatusCode}");
            bodies[name] = await answer.Content.ReadAsStringAsync(Ct);
        }

        Assert.Contains(LinkInvalid, bodies["wrong token"], StringComparison.Ordinal);
        Assert.DoesNotContain("NewPassword", bodies["wrong token"], StringComparison.Ordinal);
        Assert.All(bodies, body => Assert.Equal(bodies["wrong token"], body.Value));

        Assert.Equal("Invited", await StatusAsync(pending.MembershipId));
        Assert.Equal("Invited", await StatusAsync(expired.MembershipId));
        Assert.Equal("Revoked", await StatusAsync(revoked.MembershipId));
        foreach (var address in addresses[..3])
        {
            Assert.Equal("", await PasswordHashAsync(address));
        }
    }

    [Fact]
    public async Task A_wrong_token_is_refused_without_waiting_for_the_row_lock()
    {
        await AdminAsync();
        var invited = $"life-lock-{Guid.NewGuid():N}@example.com";
        var other = $"life-lock-other-{Guid.NewGuid():N}@example.com";
        Assert.Equal(HttpStatusCode.Created, (await _harness.InviteAsync(invited, ["Sales"])).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await _harness.InviteAsync(other, ["Sales"])).StatusCode);
        var link = _harness.InvitationLinkFor(invited);

        // The row is locked by someone else. A link whose token does not verify must be answered without touching that lock: the
        // token is checked first, and only a verified link waits for the row.
        await using var holder = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        await using var transaction = await holder.BeginTransactionAsync(Ct);
        await TestDatabase.ExecuteAsync(holder, $"SELECT 1 FROM identity.tenant_memberships WHERE id = '{link.MembershipId}' FOR UPDATE", Ct);
        HttpResponseMessage answer;
        try
        {
            answer = await BffHarness.PostInvitationLinkAsync(_harness.NewBrowser(), link, code: _harness.InvitationLinkFor(other).Code)
                .WaitAsync(TestTimeouts.Default, Ct);
        }
        finally
        {
            await transaction.RollbackAsync(Ct);
        }

        Assert.Contains(LinkInvalid, await answer.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
        Assert.Equal("Invited", await StatusAsync(link.MembershipId));
    }

    [Fact]
    public async Task Two_companies_invite_one_new_address_and_using_one_link_ends_the_other()
    {
        var first = await AdminAsync();
        var second = _harness.NewBrowser();
        var secondAdmin = $"life-second-{Guid.NewGuid():N}@example.com";
        await _harness.SignUpAsync(secondAdmin, "Second");
        await _harness.ConfirmAsync(secondAdmin);
        await BffHarness.LoginAsync(second, secondAdmin);
        var invited = $"life-both-{Guid.NewGuid():N}@example.com";

        // The address lock serialises the two: one account, two invitations, two links.
        var invites = await Task.WhenAll(_harness.InviteAsync(invited, ["Sales"]), BffHarness.InviteAsync(second, invited, ["Sales"]));
        Assert.All(invites, invite => Assert.Equal(HttpStatusCode.Created, invite.StatusCode));
        var links = _harness.InvitationLinksFor(invited);
        Assert.Equal(2, links.Count);
        Assert.Single(links.Select(link => link.UserId).Distinct());
        var firstMembership = await MembershipOfAsync(invited, first);
        var (used, other) = links[0].MembershipId == firstMembership ? (links[0], links[1]) : (links[1], links[0]);

        var browser = _harness.NewBrowser();
        var accepted = await BffHarness.PostInvitationLinkAsync(browser, used);
        Assert.Contains(BffHarness.InvitationAccepted, await accepted.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);

        // Setting the password ended the other link (the account has one now); the signed-in user accepts the second invitation there.
        var dead = await BffHarness.PostInvitationLinkAsync(_harness.NewBrowser(), other);
        Assert.Contains(LinkInvalid, await dead.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);

        var page = await browser.GetAsync("/Account/Invitations", Ct);
        var html = await page.Content.ReadAsStringAsync(Ct);
        var answered = await browser.PostAsync(
            "/Account/Invitations",
            new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["invitationId"] = other.MembershipId.ToString(),
                ["__RequestVerificationToken"] = Hidden(html, "__RequestVerificationToken"),
            }),
            Ct);
        Assert.Contains("The invitation is accepted.", await answered.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
        Assert.Equal("Active", await StatusAsync(firstMembership));
        Assert.Equal("Active", await StatusAsync(other.MembershipId));
    }

    [Fact]
    public async Task Sending_again_ends_the_old_link_and_the_new_one_works()
    {
        await AdminAsync();
        var invited = $"life-resend-{Guid.NewGuid():N}@example.com";
        Assert.Equal(HttpStatusCode.Created, (await _harness.InviteAsync(invited, ["Sales"])).StatusCode);
        var old = _harness.InvitationLinkFor(invited);

        PassCooldown();
        Assert.Equal(HttpStatusCode.NoContent, (await ResendAsync(old.MembershipId)).StatusCode);

        var links = _harness.InvitationLinksFor(invited);
        Assert.Equal(2, links.Count);
        var fresh = links[^1];
        Assert.Equal(old.MembershipId, fresh.MembershipId);
        Assert.Contains(LinkInvalid, await (await BffHarness.PostInvitationLinkAsync(_harness.NewBrowser(), old)).Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
        Assert.Equal("Invited", await StatusAsync(old.MembershipId));

        await _harness.AcceptInvitationAsync(_harness.NewBrowser(), invited);
        Assert.Equal("Active", await StatusAsync(old.MembershipId));
    }

    [Fact]
    public async Task Sending_an_expired_invitation_again_makes_it_acceptable()
    {
        var company = await AdminAsync();
        var invited = $"life-revive-{Guid.NewGuid():N}@example.com";
        Assert.Equal(HttpStatusCode.Created, (await _harness.InviteAsync(invited, ["Sales"])).StatusCode);
        var membership = _harness.InvitationLinkFor(invited).MembershipId;
        await ExpireAsync(company, membership);

        Assert.Equal(HttpStatusCode.NoContent, (await ResendAsync(membership)).StatusCode);

        await _harness.AcceptInvitationAsync(_harness.NewBrowser(), invited);
        Assert.Equal("Active", await StatusAsync(membership));
    }

    [Fact]
    public async Task An_answered_invitation_is_neither_sent_again_nor_revoked()
    {
        await AdminAsync();
        var invited = $"life-answered-{Guid.NewGuid():N}@example.com";
        Assert.Equal(HttpStatusCode.Created, (await _harness.InviteAsync(invited, ["Sales"])).StatusCode);
        var membership = _harness.InvitationLinkFor(invited).MembershipId;
        await _harness.AcceptInvitationAsync(_harness.NewBrowser(), invited);
        var mails = _harness.Emails.Messages.Count(m => m.To == invited);

        await AssertProblemAsync(await ResendAsync(membership), HttpStatusCode.Conflict, "identity.invitation_not_pending");
        await AssertProblemAsync(await RevokeAsync(membership), HttpStatusCode.Conflict, "identity.invitation_not_pending");

        Assert.Equal("Active", await StatusAsync(membership));
        Assert.Equal(mails, _harness.Emails.Messages.Count(m => m.To == invited));
    }

    [Fact]
    public async Task A_resend_waits_for_an_accept_that_holds_the_row_and_then_finds_it_answered()
    {
        await AdminAsync();
        var invited = $"life-race-{Guid.NewGuid():N}@example.com";
        Assert.Equal(HttpStatusCode.Created, (await _harness.InviteAsync(invited, ["Sales"])).StatusCode);
        var membership = _harness.InvitationLinkFor(invited).MembershipId;

        // An accept in progress: it holds the row, and commits the acceptance once the resend is seen waiting for that row.
        await using var accept = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        await using var transaction = await accept.BeginTransactionAsync(Ct);
        await TestDatabase.ExecuteAsync(accept, $"SELECT 1 FROM identity.tenant_memberships WHERE id = '{membership}' FOR UPDATE", Ct);
        var resend = ResendAsync(membership);
        await Eventually.UntilAsync(
            async cancellationToken => await TestDatabase.CountAsync(
                accept,
                "SELECT count(*) FROM pg_locks l JOIN pg_stat_activity a ON a.pid = l.pid WHERE NOT l.granted AND a.datname = current_database()",
                cancellationToken),
            waiting => waiting > 0,
            "the resend waiting for the row lock",
            Ct);
        await TestDatabase.ExecuteAsync(accept, $"UPDATE identity.tenant_memberships SET status = 'Active' WHERE id = '{membership}'", Ct);
        await transaction.CommitAsync(Ct);

        await AssertProblemAsync(await resend, HttpStatusCode.Conflict, "identity.invitation_not_pending");
        Assert.Single(_harness.Emails.Messages, m => m.To == invited);
    }

    [Fact]
    public async Task A_signed_in_accept_that_waits_for_the_row_until_the_invitation_expires_is_refused_as_expired()
    {
        var company = await AdminAsync();
        var invited = $"life-wait-{Guid.NewGuid():N}@example.com";
        await _harness.SignUpAsync(invited, "Elsewhere");
        await _harness.ConfirmAsync(invited);
        Assert.Equal(HttpStatusCode.Created, (await _harness.InviteAsync(invited, ["Sales"])).StatusCode);
        var membership = await MembershipOfAsync(invited, company);
        var browser = _harness.NewBrowser();
        await BffHarness.LoginAsync(browser, invited);
        var html = await (await browser.GetAsync("/Account/Invitations", Ct)).Content.ReadAsStringAsync(Ct);
        await ExpireSoonAsync(company, membership);

        var accepted = await AcceptAcrossExpiryAsync(membership, () => browser.PostAsync(
            "/Account/Invitations",
            new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["invitationId"] = membership.ToString(),
                ["__RequestVerificationToken"] = Hidden(html, "__RequestVerificationToken"),
            }),
            Ct));

        Assert.True(accepted.StatusCode == HttpStatusCode.OK, $"the accept answered {(int) accepted.StatusCode}");
        Assert.Contains("This invitation has expired.", await accepted.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
        Assert.Equal("Invited", await StatusAsync(membership));
    }

    [Fact]
    public async Task A_link_that_waits_for_the_row_until_the_invitation_expires_is_a_dead_link()
    {
        var company = await AdminAsync();
        var invited = $"life-link-wait-{Guid.NewGuid():N}@example.com";
        Assert.Equal(HttpStatusCode.Created, (await _harness.InviteAsync(invited, ["Sales"])).StatusCode);
        var link = _harness.InvitationLinkFor(invited);
        await ExpireSoonAsync(company, link.MembershipId);

        // A link is bound to the expiry, so the emailed one died with that change: this code is issued for the new expiry.
        var code = await InvitationCodeAsync(link);
        var answer = await AcceptAcrossExpiryAsync(
            link.MembershipId,
            () => BffHarness.PostInvitationLinkAsync(_harness.NewBrowser(), link, code: code));

        Assert.True(answer.StatusCode == HttpStatusCode.OK, $"the link answered {(int) answer.StatusCode}");
        Assert.Contains(LinkInvalid, await answer.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
        Assert.Equal("Invited", await StatusAsync(link.MembershipId));
        Assert.Equal("", await PasswordHashAsync(invited));
    }

    [Fact]
    public async Task Revoking_ends_the_link_and_hides_the_invitation_and_a_re_invite_reuses_the_row()
    {
        await AdminAsync();
        var invited = $"life-revoke-{Guid.NewGuid():N}@example.com";
        Assert.Equal(HttpStatusCode.Created, (await _harness.InviteAsync(invited, ["Sales"])).StatusCode);
        var old = _harness.InvitationLinkFor(invited);

        Assert.Equal(HttpStatusCode.NoContent, (await RevokeAsync(old.MembershipId)).StatusCode);
        Assert.Equal("Revoked", await StatusAsync(old.MembershipId));
        Assert.Contains(LinkInvalid, await (await BffHarness.PostInvitationLinkAsync(_harness.NewBrowser(), old)).Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);

        // A revoked invitation is not a member to disable, and it is not revoked twice.
        await AssertProblemAsync(await _harness.PostJsonAsync($"/api/identity/members/{old.MembershipId}/disable", new { }), HttpStatusCode.Conflict, "identity.invitation_revoked");
        await AssertProblemAsync(await RevokeAsync(old.MembershipId), HttpStatusCode.Conflict, "identity.invitation_not_pending");

        // Inviting the address again reuses the row: same id, a new nonce, so the link from before the revoke stays dead.
        PassCooldown();
        var reinvited = await _harness.InviteAsync(invited, ["Accountant"]);
        Assert.Equal(HttpStatusCode.Created, reinvited.StatusCode);
        Assert.Equal(old.MembershipId, (await reinvited.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("membershipId").GetGuid());
        Assert.Equal("Invited", await StatusAsync(old.MembershipId));
        Assert.Contains(LinkInvalid, await (await BffHarness.PostInvitationLinkAsync(_harness.NewBrowser(), old)).Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);

        await _harness.AcceptInvitationAsync(_harness.NewBrowser(), invited);
        Assert.Equal("Active", await StatusAsync(old.MembershipId));
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        Assert.Equal(
            ["Accountant"],
            await TestDatabase.StringsAsync(
                owner,
                $"SELECT r.name FROM identity.membership_roles m JOIN identity.tenant_roles r ON r.id = m.role_id WHERE m.membership_id = '{old.MembershipId}'",
                Ct));
    }

    [Fact]
    public async Task A_signed_in_user_no_longer_sees_a_revoked_invitation_and_cannot_accept_it()
    {
        await AdminAsync();
        var invited = $"life-revoked-user-{Guid.NewGuid():N}@example.com";
        await _harness.SignUpAsync(invited, "Elsewhere");
        await _harness.ConfirmAsync(invited);
        Assert.Equal(HttpStatusCode.Created, (await _harness.InviteAsync(invited, ["Sales"])).StatusCode);
        var membership = await MembershipOfAsync(invited, await TenantOfAsync(_admin));

        // The user opens the page while the invitation is pending, then the company revokes it before they press Accept.
        var browser = _harness.NewBrowser();
        await BffHarness.LoginAsync(browser, invited);
        var html = await (await browser.GetAsync("/Account/Invitations", Ct)).Content.ReadAsStringAsync(Ct);
        Assert.Contains($"value=\"{membership}\"", html, StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.NoContent, (await RevokeAsync(membership)).StatusCode);

        var answered = await browser.PostAsync(
            "/Account/Invitations",
            new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["invitationId"] = membership.ToString(),
                ["__RequestVerificationToken"] = Hidden(html, "__RequestVerificationToken"),
            }),
            Ct);
        var body = await answered.Content.ReadAsStringAsync(Ct);
        Assert.Contains("This invitation was withdrawn by the company.", body, StringComparison.Ordinal);
        Assert.DoesNotContain($"value=\"{membership}\"", body, StringComparison.Ordinal);
        Assert.Equal("Revoked", await StatusAsync(membership));
    }

    [Fact]
    public async Task Another_company_cannot_send_again_or_revoke()
    {
        await AdminAsync();
        var invited = $"life-foreign-{Guid.NewGuid():N}@example.com";
        Assert.Equal(HttpStatusCode.Created, (await _harness.InviteAsync(invited, ["Sales"])).StatusCode);
        var membership = _harness.InvitationLinkFor(invited).MembershipId;

        var other = _harness.NewBrowser();
        var otherAdmin = $"life-foreign-admin-{Guid.NewGuid():N}@example.com";
        await _harness.SignUpAsync(otherAdmin, "Other");
        await _harness.ConfirmAsync(otherAdmin);
        await BffHarness.LoginAsync(other, otherAdmin);

        await AssertProblemAsync(
            await BffHarness.PostJsonAsync(other, $"/api/identity/members/{membership}/invitation/resend", new { }),
            HttpStatusCode.NotFound,
            "identity.member_not_found");
        await AssertProblemAsync(
            await BffHarness.PostJsonAsync(other, $"/api/identity/members/{membership}/invitation/revoke", new { }),
            HttpStatusCode.NotFound,
            "identity.member_not_found");
        Assert.Equal("Invited", await StatusAsync(membership));
        Assert.Single(_harness.Emails.Messages, m => m.To == invited);
    }

    [Fact]
    public async Task Inviting_an_address_whose_invitation_is_pending_asks_for_a_resend()
    {
        var company = await AdminAsync();
        var invited = $"life-pending-{Guid.NewGuid():N}@example.com";
        Assert.Equal(HttpStatusCode.Created, (await _harness.InviteAsync(invited, ["Sales"])).StatusCode);
        var membership = _harness.InvitationLinkFor(invited).MembershipId;

        // Pending, then pending and expired: the answer points at Resend, and no second message goes out.
        await AssertProblemAsync(await _harness.InviteAsync(invited, ["Sales"]), HttpStatusCode.Conflict, "identity.invitation_pending");
        await ExpireAsync(company, membership);
        await AssertProblemAsync(await _harness.InviteAsync(invited, ["Sales"]), HttpStatusCode.Conflict, "identity.invitation_pending");
        Assert.Single(_harness.Emails.Messages, m => m.To == invited);
        Assert.Equal("Invited", await StatusAsync(membership));

        // A member, active or disabled, is still "already belongs to this company".
        Assert.Equal(HttpStatusCode.NoContent, (await ResendAsync(membership)).StatusCode);
        await _harness.AcceptInvitationAsync(_harness.NewBrowser(), invited);
        await AssertProblemAsync(await _harness.InviteAsync(invited, ["Sales"]), HttpStatusCode.Conflict, "identity.member_exists");
        Assert.Equal(HttpStatusCode.NoContent, (await _harness.PostJsonAsync($"/api/identity/members/{membership}/disable", new { })).StatusCode);
        await AssertProblemAsync(await _harness.InviteAsync(invited, ["Sales"]), HttpStatusCode.Conflict, "identity.member_exists");
    }

    [Fact]
    public async Task The_link_page_tells_the_browser_to_send_no_referrer()
    {
        await AdminAsync();
        var invited = $"life-referrer-{Guid.NewGuid():N}@example.com";
        Assert.Equal(HttpStatusCode.Created, (await _harness.InviteAsync(invited, ["Sales"])).StatusCode);
        var link = _harness.InvitationLinkFor(invited);

        // The token is in the query string: no page reached from here may learn it from the Referer header.
        AssertNoReferrer(await _harness.NewBrowser().GetAsync(link.Uri.PathAndQuery, Ct));
        AssertNoReferrer(await BffHarness.PostInvitationLinkAsync(_harness.NewBrowser(), link, code: _harness.InvitationLinkFor(invited).Code + "x"));
        var accepted = await BffHarness.PostInvitationLinkAsync(_harness.NewBrowser(), link);
        Assert.Contains(BffHarness.InvitationAccepted, await accepted.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
        AssertNoReferrer(accepted);
    }

    [Fact]
    public async Task The_expiry_is_stated_on_the_Baku_clock_in_Azerbaijani_in_the_email_and_on_the_invitations_page()
    {
        var company = await AdminAsync();
        var invited = $"life-date-{Guid.NewGuid():N}@example.com";
        await _harness.SignUpAsync(invited, "Elsewhere");
        await _harness.ConfirmAsync(invited);
        Assert.Equal(HttpStatusCode.Created, (await _harness.InviteAsync(invited, ["Sales"])).StatusCode);

        // The oracle is PostgreSQL's own zone data and an Azerbaijani month table, not the code under test.
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        var parts = Assert.Single(await TestDatabase.StringsAsync(
            owner,
            $"SELECT to_char(expires_at AT TIME ZONE 'Asia/Baku', 'FMDD|FMMM|YYYY|HH24:MI') FROM identity.tenant_memberships WHERE id = '{await MembershipOfAsync(invited, company)}'",
            Ct)).Split('|');
        var date = $"{parts[0]} {AzerbaijaniMonths[int.Parse(parts[1], System.Globalization.CultureInfo.InvariantCulture) - 1]} {parts[2]}";
        var time = parts[3];

        var message = _harness.Emails.Messages.Last(m => m.To == invited);
        Assert.Contains("Dəvət " + date, message.Text, StringComparison.Ordinal);
        Assert.Contains("(Asia/Baku) tarixinə qədər etibarlıdır.", message.Text, StringComparison.Ordinal);
        Assert.Contains(time + " (Asia/Baku)", message.Text, StringComparison.Ordinal);

        var browser = _harness.NewBrowser();
        await BffHarness.LoginAsync(browser, invited);
        var html = await (await browser.GetAsync("/Account/Invitations", Ct)).Content.ReadAsStringAsync(Ct);
        Assert.Contains("valid until " + date, html, StringComparison.Ordinal);
        Assert.Contains(time + " (Asia/Baku)", html, StringComparison.Ordinal);
        Assert.DoesNotContain(" UTC", html, StringComparison.Ordinal);
    }

    private static void AssertNoReferrer(HttpResponseMessage response) =>
        Assert.Equal(["no-referrer"], response.Headers.TryGetValues("Referrer-Policy", out var values) ? values : []);

    [Fact]
    public async Task Revoke_resend_and_re_invite_are_audited_for_the_company_and_the_administrator()
    {
        var company = await AdminAsync();
        var invited = $"life-audit-{Guid.NewGuid():N}@example.com";
        Assert.Equal(HttpStatusCode.Created, (await _harness.InviteAsync(invited, ["Sales"])).StatusCode);
        var membership = _harness.InvitationLinkFor(invited).MembershipId;

        PassCooldown();
        Assert.Equal(HttpStatusCode.NoContent, (await ResendAsync(membership)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await RevokeAsync(membership)).StatusCode);
        PassCooldown();
        Assert.Equal(HttpStatusCode.Created, (await _harness.InviteAsync(invited, ["Sales"])).StatusCode);

        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        var admin = Assert.Single(await TestDatabase.StringsAsync(owner, $"SELECT id::text FROM identity.\"AspNetUsers\" WHERE email = '{_admin}'", Ct));
        var updates = await TestDatabase.StringsAsync(
            owner,
            $$"""
             SELECT tenant_id::text || '|' || coalesce(user_id::text, '') || '|'
                    || (changes @> '[{"field": "InvitationNonce", "old": "***", "new": "***"}]')::text || '|'
                    || coalesce((SELECT (e->>'old') || '>' || (e->>'new') FROM jsonb_array_elements(changes) e WHERE e->>'field' = 'Status'), '')
               FROM audit.entries
              WHERE entity_type = 'TenantMembership' AND entity_id = '{{membership}}' AND action = 'Updated'
             """,
            Ct);

        // Resend: a new nonce, never written out; revoke: the status and the cleared nonce; re-invite: the status back, a new nonce.
        var prefix = $"{company.Value}|{admin}|true|";
        Assert.Equal(
            new[] { prefix, prefix + "Invited>Revoked", prefix + "Revoked>Invited" }.Order(StringComparer.Ordinal),
            updates.Order(StringComparer.Ordinal));
    }

    private async Task<TenantId> AdminAsync()
    {
        var admin = $"life-admin-{Guid.NewGuid():N}@example.com";
        _admin = admin;
        var company = await _harness.SignUpAsync(admin, "Acme");
        await _harness.ConfirmAsync(admin);
        await _harness.LoginAsync(admin);
        return company;
    }

    private async Task<Guid> MembershipOfAsync(string email, TenantId company)
    {
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        return Guid.Parse(Assert.Single(await TestDatabase.StringsAsync(
            owner,
            $"""
             SELECT m.id::text FROM identity.tenant_memberships m JOIN identity."AspNetUsers" u ON u.id = m.user_id
              WHERE u.email = '{email}' AND m.tenant_id = '{company.Value}'
             """,
            Ct)));
    }

    /// <summary>Moves the expiry a minute into the past of the database's clock, as an administrator of the company may.</summary>
    private async Task ExpireAsync(TenantId company, Guid membership)
    {
        await using var app = await TestDatabase.OpenAppConnectionAsync(postgres.AppConnectionString, company, Ct);
        Assert.Equal(
            1,
            await TestDatabase.ExecuteAsync(
                app,
                $"UPDATE identity.tenant_memberships SET expires_at = statement_timestamp() - interval '1 minute' WHERE id = '{membership}'",
                Ct));
    }

    /// <summary>
    /// Moves the expiry a few seconds past the database's clock, as an administrator of the company may: time enough for an accept to
    /// queue behind a held row lock before it, little enough to pass while that accept waits.
    /// </summary>
    private async Task ExpireSoonAsync(TenantId company, Guid membership)
    {
        var seconds = TestTimeouts.Scaled(TimeSpan.FromSeconds(3)).TotalSeconds.ToString(CultureInfo.InvariantCulture);
        await using var app = await TestDatabase.OpenAppConnectionAsync(postgres.AppConnectionString, company, Ct);
        Assert.Equal(
            1,
            await TestDatabase.ExecuteAsync(
                app,
                $"UPDATE identity.tenant_memberships SET expires_at = statement_timestamp() + interval '{seconds} seconds' WHERE id = '{membership}'",
                Ct));
    }

    /// <summary>
    /// Holds the invitation's row while <paramref name="accept"/> runs. Once the accept is seen queued for the row, having started before
    /// the expiry, the holder sleeps on the database's clock until the expiry has passed and lets go: the accept then decides on an
    /// invitation that expired while it waited.
    /// </summary>
    private async Task<HttpResponseMessage> AcceptAcrossExpiryAsync(Guid membership, Func<Task<HttpResponseMessage>> accept)
    {
        await using var holder = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        await using var transaction = await holder.BeginTransactionAsync(Ct);
        await TestDatabase.ExecuteAsync(holder, $"SELECT 1 FROM identity.tenant_memberships WHERE id = '{membership}' FOR UPDATE", Ct);
        var answer = accept();
        await Eventually.UntilAsync(
            async cancellationToken => await TestDatabase.CountAsync(
                holder,
                $"""
                 SELECT count(*) FROM pg_locks l JOIN pg_stat_activity a ON a.pid = l.pid
                  WHERE NOT l.granted AND a.datname = current_database()
                    AND a.query_start < (SELECT expires_at FROM identity.tenant_memberships WHERE id = '{membership}')
                 """,
                cancellationToken),
            waiting => waiting > 0,
            "the accept queued for the row lock before the expiry",
            Ct);
        await TestDatabase.ExecuteAsync(holder, $"SELECT pg_sleep_until(expires_at) FROM identity.tenant_memberships WHERE id = '{membership}'", Ct);
        await transaction.RollbackAsync(Ct);
        return await answer.WaitAsync(TestTimeouts.Default, Ct);
    }

    /// <summary>A link code for the invitation as it stands now, issued the way the invitation email issues one.</summary>
    private async Task<string> InvitationCodeAsync(InvitationLink link)
    {
        await using var scope = _harness.Factory.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<TenantContext>().UserId = link.UserId;
        var id = new TenantMembershipId(link.MembershipId);
        var membership = await scope.ServiceProvider.GetRequiredService<IdentityDbContext>().Memberships.SingleAsync(m => m.Id == id, Ct);
        var users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
        var user = await users.FindByIdAsync(link.UserId.ToString()) ?? throw new InvalidOperationException("The invited user does not exist.");
        var token = await users.GenerateUserTokenAsync(user, InvitationTokenProvider.ProviderName, InvitationTokenProvider.Purpose(membership));
        return WebEncoders.Base64UrlEncode(Encoding.UTF8.GetBytes(token));
    }

    private Task<HttpResponseMessage> ResendAsync(Guid membership) =>
        _harness.PostJsonAsync($"/api/identity/members/{membership}/invitation/resend", new { });

    /// <summary>Moves the application's clock past the one-minute gap between two emails to the same address.</summary>
    private void PassCooldown() => _harness.Clock.Advance(TimeSpan.FromSeconds(61));

    private Task<HttpResponseMessage> RevokeAsync(Guid membership) =>
        _harness.PostJsonAsync($"/api/identity/members/{membership}/invitation/revoke", new { });

    private static async Task AssertProblemAsync(HttpResponseMessage response, HttpStatusCode status, string code)
    {
        var body = await response.Content.ReadAsStringAsync(Ct);
        Assert.True(response.StatusCode == status, $"expected {(int) status} {code}, got {(int) response.StatusCode}: {body}");
        Assert.Equal(code, JsonDocument.Parse(body).RootElement.GetProperty("code").GetString());
    }

    private async Task<TenantId> TenantOfAsync(string admin)
    {
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        return new TenantId(Guid.Parse(Assert.Single(await TestDatabase.StringsAsync(
            owner,
            $"""
             SELECT m.tenant_id::text FROM identity.tenant_memberships m JOIN identity."AspNetUsers" u ON u.id = m.user_id
              WHERE u.email = '{admin}'
             """,
            Ct))));
    }

    /// <summary>Withdraws an invitation on the database side, as the company may: the status and the link's nonce go together.</summary>
    private async Task RevokeInDatabaseAsync(TenantId company, Guid membership)
    {
        await using var app = await TestDatabase.OpenAppConnectionAsync(postgres.AppConnectionString, company, Ct);
        Assert.Equal(
            1,
            await TestDatabase.ExecuteAsync(
                app,
                $"UPDATE identity.tenant_memberships SET status = 'Revoked', invitation_nonce = NULL WHERE id = '{membership}'",
                Ct));
    }

    private async Task<string> PasswordHashAsync(string email)
    {
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        return Assert.Single(await TestDatabase.StringsAsync(owner, $"SELECT coalesce(password_hash, '') FROM identity.\"AspNetUsers\" WHERE email = '{email}'", Ct));
    }

    private async Task<string> StatusAsync(Guid membership)
    {
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        return Assert.Single(await TestDatabase.StringsAsync(owner, $"SELECT status FROM identity.tenant_memberships WHERE id = '{membership}'", Ct));
    }

    private static string Hidden(string html, string name)
    {
        var match = Regex.Match(html, "name=\"" + Regex.Escape(name) + "\"[^>]*value=\"([^\"]*)\"");
        Assert.True(match.Success, $"The page has no hidden field {name}.");
        return match.Groups[1].Value;
    }
}
