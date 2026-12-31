using System.Net;
using ErpCore.Infrastructure.Authorization;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.Extensions.DependencyInjection;

namespace ErpCore.IntegrationTests.Auth;

/// <summary>A company switch does not bring back a session that was ended while the switch ran (GH #1732).</summary>
public sealed class SwitchAfterResetTests(PostgresFixture postgres) : IAsyncLifetime, IClassFixture<PostgresFixture>
{
    private BffHarness _harness = null!;

    private readonly AfterTokens _afterTokens = new();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public ValueTask InitializeAsync()
    {
        _harness = new BffHarness(postgres, configureServices: services => services.PostConfigure<OpenIdConnectOptions>(
            AuthSchemes.BffOidc,
            options => options.Backchannel = new HttpClient(new AfterTokensHandler(options.BackchannelHttpHandler!, _afterTokens))));
        return _harness.InitializeAsync();
    }

    public async ValueTask DisposeAsync() => await _harness.DisposeAsync();

    [Fact]
    public async Task A_switch_that_a_password_reset_overtakes_is_refused_and_stores_no_session()
    {
        const string Email = "switch-after-reset@acme.test";
        var company = await _harness.SignUpAsync(Email);
        await _harness.ConfirmAsync(Email);
        using var browser = _harness.NewBrowser();
        using var login = await BffHarness.LoginAsync(browser, Email);
        var reset = false;
        _afterTokens.Run = async () =>
        {
            await ResetPasswordAsync(Email);
            reset = true;
        };

        using var switched = await BffHarness.SwitchAsync(browser, company);

        Assert.True(reset, "the reset did not run between the token call and the new session");
        Assert.Equal(HttpStatusCode.Conflict, switched.StatusCode);
        Assert.False(switched.Headers.Contains("Set-Cookie"), "a refused switch leaves the browser its cookie");
        using var after = await browser.GetAsync(new Uri("/bff/user", UriKind.Relative), Ct);
        Assert.Equal(HttpStatusCode.Unauthorized, after.StatusCode);
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(_harness.OwnerConnectionString, Ct);
        Assert.Equal(0, await TestDatabase.CountAsync(owner, "SELECT count(*) FROM identity.bff_sessions", Ct));
    }

    private async Task ResetPasswordAsync(string email)
    {
        using var browser = _harness.NewBrowser();
        var forgot = await browser.GetStringAsync(new Uri("/Account/ForgotPassword", UriKind.Relative), Ct);
        using var asked = await browser.PostAsync(new Uri("/Account/ForgotPassword", UriKind.Relative), new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["Email"] = email,
            ["__RequestVerificationToken"] = BffHarness.HiddenValue(forgot, "__RequestVerificationToken"),
        }), Ct);
        var link = BffHarness.Link(_harness.Emails.Messages.Last(m => m.To == email && m.Subject == "Reset your ErpCore password").Text);
        var query = System.Web.HttpUtility.ParseQueryString(link.Query);
        var html = await browser.GetStringAsync(new Uri(link.PathAndQuery, UriKind.Relative), Ct);
        using var saved = await browser.PostAsync(new Uri("/Account/ResetPassword", UriKind.Relative), new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["UserId"] = query["userId"]!,
            ["Code"] = query["code"]!,
            ["NewPassword"] = "An0ther!Passw0rd#",
            ["__RequestVerificationToken"] = BffHarness.HiddenValue(html, "__RequestVerificationToken"),
        }), Ct);
        Assert.Contains("The password is saved", await saved.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
    }

    private sealed class AfterTokens
    {
        /// <summary>Runs once, after the next token call has been answered.</summary>
        public Func<Task>? Run { get; set; }
    }

    private sealed class AfterTokensHandler(HttpMessageHandler inner, AfterTokens after) : DelegatingHandler(inner)
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var response = await base.SendAsync(request, cancellationToken);
            if (request.RequestUri!.AbsolutePath.EndsWith("/connect/token", StringComparison.Ordinal) && after.Run is { } run)
            {
                after.Run = null;
                await run();
            }

            return response;
        }
    }
}
