using System.Net;
using System.Text.RegularExpressions;
using ErpCore.Modules.Identity.Contracts;
using Microsoft.Extensions.DependencyInjection;

namespace ErpCore.IntegrationTests.Auth;

/// <summary>
/// GH #1719: a confirmation link proves the mailbox, not who chose the password. Opening it confirms nothing; the password chosen at
/// sign-up confirms, and whoever does not know it resets the password, which confirms too.
/// </summary>
public sealed class ConfirmLinkTests(PostgresFixture postgres) : IAsyncLifetime, IClassFixture<PostgresFixture>
{
    private const string StrangersPassword = "Str4nger!Passw0rd#";
    private const string OwnersPassword = "0wner!Passw0rd#123";
    private const string Refused = "That is not the password chosen at sign-up.";

    private BffHarness _harness = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public ValueTask InitializeAsync()
    {
        _harness = new BffHarness(postgres);
        return _harness.InitializeAsync();
    }

    public ValueTask DisposeAsync() => _harness.DisposeAsync();

    [Fact]
    public async Task Somebody_elses_sign_up_never_becomes_the_owners_account_through_the_link()
    {
        await AdministratorAsync();
        var address = NewAddress("owner");
        await _harness.SignUpAsync(address, "Stranger Co", StrangersPassword);
        Assert.Equal(HttpStatusCode.Created, (await _harness.InviteAsync(address, ["Sales"])).StatusCode);
        var link = _harness.ConfirmationLinkFor(address);

        // The owner of the mailbox opens the link: nothing is confirmed, and the stranger still cannot sign in.
        using var owners = _harness.NewBrowser();
        var opened = await PageAsync(await owners.GetAsync(link.PathAndQuery, Ct));
        Assert.Contains("name=\"Password\"", opened, StringComparison.Ordinal);
        Assert.Contains("/Account/ForgotPassword", opened, StringComparison.Ordinal);
        Assert.Equal("false", await ConfirmedAsync(address));
        using var strangers = _harness.NewBrowser();
        Assert.Contains("Confirm your email address first", await RefusedSignInAsync(strangers, address), StringComparison.Ordinal);

        // The owner does not know the password, so the link gives nothing.
        Assert.Contains(Refused, await PageAsync(await BffHarness.PostConfirmationLinkAsync(owners, link, OwnersPassword)), StringComparison.Ordinal);
        Assert.Equal("false", await ConfirmedAsync(address));
        Assert.Equal(0, await ConfirmationsAsync(address));

        // The reset reaches the mailbox: it sets the owner's password and confirms the address.
        await PostAsync(owners, "/Account/ForgotPassword", new() { ["Email"] = address });
        var reset = BffHarness.Link(_harness.Emails.Messages.Last(m => m.To == address && m.Subject == "Reset your ErpCore password").Text);
        var saved = await PostAsync(owners, reset.PathAndQuery, new()
        {
            ["UserId"] = BffHarness.QueryValue(reset, "userId"),
            ["Code"] = BffHarness.QueryValue(reset, "code"),
            ["NewPassword"] = OwnersPassword,
        });
        Assert.Contains("The password is saved.", saved, StringComparison.Ordinal);
        Assert.Equal("true", await ConfirmedAsync(address));
        Assert.Equal(1, await ConfirmationsAsync(address));

        using var after = _harness.NewBrowser();
        Assert.Contains("name=\"Password\"", await RefusedSignInAsync(after, address), StringComparison.Ordinal);

        // Only now does the owner join the company.
        var invitations = await PageAsync(await owners.GetAsync("/Account/Invitations", Ct));
        Assert.Equal(1, await InvitedAsync(address));
        await PostAsync(owners, "/Account/Invitations", new() { ["invitationId"] = BffHarness.HiddenValue(invitations, "invitationId") });
        Assert.Equal(0, await InvitedAsync(address));
    }

    [Fact]
    public async Task Only_a_good_link_with_the_sign_up_password_confirms()
    {
        var address = NewAddress("signer");
        await _harness.SignUpAsync(address);
        var link = _harness.ConfirmationLinkFor(address);
        using var browser = _harness.NewBrowser();

        Assert.Contains(Refused, await PageAsync(await BffHarness.PostConfirmationLinkAsync(browser, link, OwnersPassword)), StringComparison.Ordinal);

        var spoiled = new Uri(link.AbsoluteUri + "x");
        var invalid = await PageAsync(await BffHarness.PostConfirmationLinkAsync(browser, spoiled));
        Assert.Contains("The link is not valid any more.", invalid, StringComparison.Ordinal);
        Assert.Equal("false", await ConfirmedAsync(address));

        Assert.Contains("Your email address is confirmed.", await PageAsync(await BffHarness.PostConfirmationLinkAsync(browser, link)), StringComparison.Ordinal);
        Assert.Equal("true", await ConfirmedAsync(address));
        Assert.Equal(1, await ConfirmationsAsync(address));
    }

    [Fact]
    public async Task An_unconfirmed_account_does_not_become_a_member()
    {
        await AdministratorAsync();
        var address = NewAddress("unconfirmed");
        await _harness.SignUpAsync(address, "Stranger Co", StrangersPassword);
        Assert.Equal(HttpStatusCode.Created, (await _harness.InviteAsync(address, ["Sales"])).StatusCode);
        var userId = Guid.Parse(await UserAsync(address, "id::text"));
        var invitationId = Guid.Parse((await OwnerAsync($"SELECT id::text FROM identity.tenant_memberships WHERE user_id = '{userId}' AND status = 'Invited'"))[0]);

        await using var scope = _harness.Factory.Services.CreateAsyncScope();
        var result = await scope.ServiceProvider.GetRequiredService<IAccountService>().AcceptInvitationAsync(invitationId, userId, null, Ct);

        Assert.Equal("identity.invitation_not_found", result.Error?.Code);
        Assert.Equal(1, await InvitedAsync(address));
    }

    [Fact]
    public async Task An_invited_address_without_a_password_is_sent_no_confirmation_or_reset_link()
    {
        await AdministratorAsync();
        var address = NewAddress("invited");
        Assert.Equal(HttpStatusCode.Created, (await _harness.InviteAsync(address, ["Sales"])).StatusCode);
        var sent = _harness.Emails.Messages.Count(m => m.To == address);
        using var browser = _harness.NewBrowser();

        await PostAsync(browser, "/Account/ResendConfirmation", new() { ["Email"] = address });
        await PostAsync(browser, "/Account/ForgotPassword", new() { ["Email"] = address });

        Assert.Equal(sent, _harness.Emails.Messages.Count(m => m.To == address));
    }

    [Fact]
    public async Task Wrong_passwords_for_one_account_are_limited_and_the_password_reset_stays_open()
    {
        await using var harness = new BffHarness(postgres, new Dictionary<string, string?>
        {
            ["RateLimiting__StrictEmail__PermitLimit"] = "3",
        });
        await harness.InitializeAsync();
        var address = NewAddress("limited");
        await harness.SignUpAsync(address);
        var link = harness.ConfirmationLinkFor(address);
        using var browser = harness.NewBrowser();

        for (var attempt = 0; attempt < 3; attempt++)
        {
            Assert.Contains(Refused, await PageAsync(await BffHarness.PostConfirmationLinkAsync(browser, link, OwnersPassword)), StringComparison.Ordinal);
        }

        // Even the right password now waits: the limit is about the account, whatever is typed.
        Assert.Equal(HttpStatusCode.TooManyRequests, (await BffHarness.PostConfirmationLinkAsync(browser, link)).StatusCode);

        var sent = harness.Emails.Messages.Count(m => m.To == address);
        await PostAsync(browser, "/Account/ForgotPassword", new() { ["Email"] = address });
        Assert.Equal(sent + 1, harness.Emails.Messages.Count(m => m.To == address));
    }

    [Fact]
    public async Task The_confirmation_page_shows_the_address_and_the_reset_it_offers_has_it_filled_in()
    {
        var address = NewAddress("shown");
        await _harness.SignUpAsync(address);
        var link = _harness.ConfirmationLinkFor(address);
        using var browser = _harness.NewBrowser();
        var filled = $"value=\"{address}\"";

        var opened = await PageAsync(await browser.GetAsync(link.PathAndQuery, Ct));
        Assert.Contains(filled, opened, StringComparison.Ordinal);

        // A wrong password leaves the address on the page.
        var refused = await PageAsync(await BffHarness.PostConfirmationLinkAsync(browser, link, OwnersPassword));
        Assert.Contains(filled, refused, StringComparison.Ordinal);

        var reset = await PageAsync(await browser.GetAsync(ForgotPasswordLink(opened), Ct));
        Assert.Contains(filled, reset, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_link_that_does_not_verify_names_no_address()
    {
        var address = NewAddress("hidden");
        await _harness.SignUpAsync(address);
        var link = _harness.ConfirmationLinkFor(address);
        using var browser = _harness.NewBrowser();
        var query = $"?userId={BffHarness.QueryValue(link, "userId")}&code={BffHarness.QueryValue(link, "code")}x";

        foreach (var path in new[] { link.PathAndQuery + "x", "/Account/ForgotPassword" + query })
        {
            var page = await PageAsync(await browser.GetAsync(path, Ct));
            Assert.DoesNotContain(address, page, StringComparison.Ordinal);
        }
    }

    private static string ForgotPasswordLink(string page) =>
        WebUtility.HtmlDecode(Regex.Match(page, "href=\"(/Account/ForgotPassword[^\"]*)\"").Groups[1].Value);

    private static string NewAddress(string name) => $"{name}-{Guid.NewGuid():N}@example.com";

    private static async Task<string> PageAsync(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await response.Content.ReadAsStringAsync(Ct);
    }

    /// <summary>Opens a page and posts its form, with the page's own antiforgery token.</summary>
    private static async Task<string> PostAsync(HttpClient browser, string path, Dictionary<string, string> fields)
    {
        var page = await PageAsync(await browser.GetAsync(path, Ct));
        fields["__RequestVerificationToken"] = BffHarness.HiddenValue(page, "__RequestVerificationToken");
        return await PageAsync(await browser.PostAsync(path, new FormUrlEncodedContent(fields), Ct));
    }

    /// <summary>The stranger's password on the sign-in page: the page answers again; a sign-in would redirect.</summary>
    private static Task<string> RefusedSignInAsync(HttpClient browser, string address) =>
        PostAsync(browser, "/Account/Login", new() { ["Email"] = address, ["Password"] = StrangersPassword });

    private async Task AdministratorAsync()
    {
        var admin = NewAddress("admin");
        await _harness.SignUpAsync(admin, "Acme");
        await _harness.ConfirmAsync(admin);
        await _harness.LoginAsync(admin);
    }

    private async Task<IReadOnlyList<string>> OwnerAsync(string sql)
    {
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(_harness.OwnerConnectionString, Ct);
        return await TestDatabase.StringsAsync(owner, sql, Ct);
    }

    private async Task<string> UserAsync(string address, string column) =>
        (await OwnerAsync($"SELECT {column} FROM identity.\"AspNetUsers\" WHERE email = '{address}'"))[0];

    private Task<string> ConfirmedAsync(string address) => UserAsync(address, "email_confirmed::text");

    private async Task<int> ConfirmationsAsync(string address) =>
        (await OwnerAsync($"SELECT e.action FROM audit.global_entries e JOIN identity.\"AspNetUsers\" u ON u.id = e.user_id WHERE u.email = '{address}' AND e.action = 'email_confirmed'")).Count;

    private async Task<int> InvitedAsync(string address) =>
        (await OwnerAsync($"SELECT m.id::text FROM identity.tenant_memberships m JOIN identity.\"AspNetUsers\" u ON u.id = m.user_id WHERE u.email = '{address}' AND m.status = 'Invited'")).Count;
}
