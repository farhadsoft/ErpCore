using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using ErpCore.Api.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace ErpCore.IntegrationTests.Auth;

/// <summary>
/// ERPCO-310: a company emails invitations within limits it cannot lift itself, and the instance can stop taking new companies. Each
/// test starts its own host because the limits and the sign-up switch are host settings; the harness clock moves the application's time.
/// </summary>
public sealed class InvitationLimitTests(PostgresFixture postgres) : IClassFixture<PostgresFixture>
{
    private const string RateLimited = "identity.invitation_rate_limited";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_company_over_its_daily_invitations_is_refused_without_an_email_until_a_day_has_passed()
    {
        await using var harness = await StartAsync(new() { ["Identity__Invitations__PerCompanyPerDay"] = "2" });
        var admin = await AdminAsync(harness);

        Assert.Equal(HttpStatusCode.Created, (await harness.InviteAsync(Address("one"), ["Sales"])).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await harness.InviteAsync(Address("two"), ["Sales"])).StatusCode);
        var third = Address("three");
        await AssertProblemAsync(await harness.InviteAsync(third, ["Sales"]), HttpStatusCode.TooManyRequests, RateLimited);

        // Refused before anything was written: no account for the address, no email to it.
        Assert.DoesNotContain(harness.Emails.Messages, m => m.To == third);
        Assert.Equal("0", await ScalarAsync($"SELECT count(*)::text FROM identity.\"AspNetUsers\" WHERE email = '{third}'"));

        // Another company has a budget of its own.
        var other = harness.NewBrowser();
        var otherAdmin = Address("other-admin");
        await harness.SignUpAsync(otherAdmin, "Other");
        await harness.ConfirmAsync(otherAdmin);
        await BffHarness.LoginAsync(other, otherAdmin);
        Assert.Equal(HttpStatusCode.Created, (await BffHarness.InviteAsync(other, third, ["Sales"])).StatusCode);

        harness.Clock.Advance(TimeSpan.FromDays(1) + TimeSpan.FromSeconds(1));
        await harness.LoginAsync(admin);
        Assert.Equal(HttpStatusCode.Created, (await harness.InviteAsync(third, ["Sales"])).StatusCode);
    }

    [Fact]
    public async Task The_same_address_is_not_emailed_again_within_the_cooldown_by_resend_or_by_a_new_invitation()
    {
        await using var harness = await StartAsync(new() { ["Identity__Invitations__RecipientCooldownMinutes"] = "60" });
        var admin = await AdminAsync(harness);
        var invited = Address("cooldown");
        Assert.Equal(HttpStatusCode.Created, (await harness.InviteAsync(invited, ["Sales"])).StatusCode);
        var membership = await MembershipOfAsync(invited);

        await AssertProblemAsync(await ResendAsync(harness, membership), HttpStatusCode.TooManyRequests, RateLimited);

        // A withdrawal does not reset it: the new invitation of the same address waits as well.
        Assert.True((await RevokeAsync(harness, membership)).IsSuccessStatusCode);
        await AssertProblemAsync(await harness.InviteAsync(invited, ["Sales"]), HttpStatusCode.TooManyRequests, RateLimited);
        Assert.Equal("Revoked", await ScalarAsync($"SELECT status FROM identity.tenant_memberships WHERE id = '{membership}'"));
        Assert.Single(harness.Emails.Messages, m => m.To == invited);

        harness.Clock.Advance(TimeSpan.FromMinutes(61));
        await harness.LoginAsync(admin);
        Assert.Equal(HttpStatusCode.Created, (await harness.InviteAsync(invited, ["Sales"])).StatusCode);
        await AssertProblemAsync(await ResendAsync(harness, membership), HttpStatusCode.TooManyRequests, RateLimited);

        harness.Clock.Advance(TimeSpan.FromMinutes(61));
        await harness.LoginAsync(admin);
        Assert.True((await ResendAsync(harness, membership)).IsSuccessStatusCode);
        Assert.Equal(3, harness.Emails.Messages.Count(m => m.To == invited));
    }

    [Fact]
    public async Task A_closed_sign_up_shows_no_form_refuses_a_posted_one_and_is_not_linked()
    {
        await using var harness = await StartAsync(new() { ["Identity__SignUp__Enabled"] = "false" });
        var browser = harness.NewBrowser();

        var login = await (await browser.GetAsync("/Account/Login", Ct)).Content.ReadAsStringAsync(Ct);
        Assert.DoesNotContain("/Account/SignUp", login, StringComparison.Ordinal);

        var page = await browser.GetAsync("/Account/SignUp", Ct);
        var html = await page.Content.ReadAsStringAsync(Ct);
        Assert.Equal(HttpStatusCode.OK, page.StatusCode);
        Assert.Contains("This server does not take new company accounts.", html, StringComparison.Ordinal);
        Assert.DoesNotContain("name=\"CompanyName\"", html, StringComparison.Ordinal);

        // A form posted anyway (an old tab, a script) with a valid antiforgery token: refused, nothing created, nothing emailed.
        var email = Address("closed");
        var posted = await browser.PostAsync("/Account/SignUp", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["CompanyName"] = "Closed Co",
            ["CountryCode"] = "DE",
            ["BaseCurrency"] = "EUR",
            ["Email"] = email,
            ["Password"] = BffHarness.Password,
            ["__RequestVerificationToken"] = Hidden(login, "__RequestVerificationToken"),
        }), Ct);
        Assert.Equal(HttpStatusCode.Forbidden, posted.StatusCode);
        Assert.Contains("This server does not take new company accounts.", await posted.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
        Assert.Equal("0", await ScalarAsync($"SELECT count(*)::text FROM identity.\"AspNetUsers\" WHERE email = '{email}'"));
        Assert.DoesNotContain(harness.Emails.Messages, m => m.To == email);
    }

    [Fact]
    public async Task Sign_up_stays_open_and_linked_by_default()
    {
        await using var harness = await StartAsync([]);
        var browser = harness.NewBrowser();

        var login = await (await browser.GetAsync("/Account/Login", Ct)).Content.ReadAsStringAsync(Ct);
        Assert.Contains("/Account/SignUp", login, StringComparison.Ordinal);
        var html = await (await browser.GetAsync("/Account/SignUp", Ct)).Content.ReadAsStringAsync(Ct);
        Assert.Contains("name=\"CompanyName\"", html, StringComparison.Ordinal);
        Assert.DoesNotContain("This server does not take new company accounts.", html, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("no")]
    [InlineData("0")]
    [InlineData("")]
    [InlineData("yes")]
    public async Task A_sign_up_switch_that_is_not_true_or_false_is_refused_at_startup(string value)
    {
        // The host logs and swallows a startup failure, so the check is made on the options the host registers (as for the HSTS age).
        await using var provider = SwitchProvider(value);
        var validation = Assert.Throws<OptionsValidationException>(() => provider.GetRequiredService<IOptions<SignUpSwitchOptions>>().Value);
        Assert.Contains(SignUpSwitch.Key, validation.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_sign_up_switch_is_checked_when_the_host_starts_not_first_on_use()
    {
        // The host runs IStartupValidator before it serves; without ValidateOnStart a bad value would wait for the first sign-in.
        await using var provider = SwitchProvider("no");
        var startup = provider.GetService<IStartupValidator>();
        Assert.NotNull(startup);
        var validation = Assert.Throws<OptionsValidationException>(startup.Validate);
        Assert.Contains(SignUpSwitch.Key, validation.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("true", true)]
    [InlineData("False", false)]
    [InlineData(null, true)]
    public async Task A_sign_up_switch_of_true_false_or_unset_is_accepted(string? value, bool open)
    {
        await using var provider = SwitchProvider(value);
        Assert.True(provider.GetRequiredService<IOptions<SignUpSwitchOptions>>().Value.IsValid);
        Assert.Equal(open, provider.GetRequiredService<SignUpSwitch>().IsOpen);
    }

    private static ServiceProvider SwitchProvider(string? value)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { [SignUpSwitch.Key] = value })
            .Build();
        var services = new ServiceCollection();
        services.AddSingleton<IConfiguration>(configuration);
        services.AddHostRateLimiting(configuration);
        return services.BuildServiceProvider();
    }

    private async Task<BffHarness> StartAsync(Dictionary<string, string?> settings)
    {
        var harness = new BffHarness(postgres, settings);
        await harness.InitializeAsync();
        return harness;
    }

    private static async Task<string> AdminAsync(BffHarness harness)
    {
        var admin = Address("admin");
        await harness.SignUpAsync(admin, "Acme");
        await harness.ConfirmAsync(admin);
        await harness.LoginAsync(admin);
        return admin;
    }

    private static string Address(string label) => $"limit-{label}-{Guid.NewGuid():N}@example.com";

    private static Task<HttpResponseMessage> ResendAsync(BffHarness harness, Guid membership) =>
        harness.PostJsonAsync($"/api/identity/members/{membership}/invitation/resend", new { });

    private static Task<HttpResponseMessage> RevokeAsync(BffHarness harness, Guid membership) =>
        harness.PostJsonAsync($"/api/identity/members/{membership}/invitation/revoke", new { });

    private async Task<Guid> MembershipOfAsync(string email) =>
        Guid.Parse(await ScalarAsync(
            $"""
             SELECT m.id::text FROM identity.tenant_memberships m JOIN identity."AspNetUsers" u ON u.id = m.user_id
              WHERE u.email = '{email}'
             """));

    private async Task<string> ScalarAsync(string sql)
    {
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        return Assert.Single(await TestDatabase.StringsAsync(owner, sql, Ct));
    }

    private static async Task AssertProblemAsync(HttpResponseMessage response, HttpStatusCode status, string code)
    {
        var body = await response.Content.ReadAsStringAsync(Ct);
        Assert.True(response.StatusCode == status, $"expected {(int) status} {code}, got {(int) response.StatusCode}: {body}");
        Assert.Equal(code, JsonDocument.Parse(body).RootElement.GetProperty("code").GetString());
    }

    private static string Hidden(string html, string name)
    {
        var match = Regex.Match(html, "name=\"" + Regex.Escape(name) + "\"[^>]*value=\"([^\"]*)\"");
        Assert.True(match.Success, $"The page has no hidden field {name}.");
        return match.Groups[1].Value;
    }
}
