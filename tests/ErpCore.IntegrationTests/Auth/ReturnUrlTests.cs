using System.Net;
using ErpCore.Api.Pages;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace ErpCore.IntegrationTests.Auth;

/// <summary>
/// After sign-in the browser goes back to the <c>returnUrl</c> it came with, and only ever to a path of this app; anything else falls back
/// to the home page, both on the sign-in page and on <c>/bff/login</c> (the same check). A path with characters outside ASCII is kept,
/// percent-encoded, because it ends up in a <c>Location</c> header. Only the page sets that header: the login cookie's own redirect to
/// the query's <c>ReturnUrl</c> is turned off.
/// </summary>
public sealed class ReturnUrlTests(PostgresFixture postgres) : IAsyncLifetime, IClassFixture<PostgresFixture>
{
    private BffHarness _harness = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public ValueTask InitializeAsync()
    {
        _harness = new BffHarness(postgres);
        return _harness.InitializeAsync();
    }

    public async ValueTask DisposeAsync() => await _harness.DisposeAsync();

    [Theory]
    [InlineData("//evil.example")]
    [InlineData("/\\evil.example")]
    [InlineData("/\t/evil.example")]
    [InlineData("/\r/evil.example")]
    [InlineData("/\n/evil.example")]
    [InlineData("/\t\\evil.example")]
    [InlineData("/\r\n/evil.example")]
    [InlineData("/customers\t")]
    [InlineData("/\u0000/evil.example")]
    [InlineData("/\u007f/evil.example")]
    [InlineData("/\u0085/evil.example")]
    [InlineData("https://evil.example/")]
    [InlineData("evil.example")]
    [InlineData("")]
    [InlineData(null)]
    public void A_return_url_that_is_not_a_plain_path_of_this_app_falls_back_home(string? returnUrl) =>
        Assert.Equal("/", PageUrls.Local(returnUrl));

    [Theory]
    [InlineData("/customers")]
    [InlineData("/sales/invoices?status=draft#top")]
    [InlineData("/%2F/evil.example")]
    [InlineData("/%09/evil.example")]
    [InlineData("/%5Cevil.example")]
    public void A_path_of_this_app_is_kept_as_it_is(string returnUrl) =>
        // Percent-encoded slashes and tabs stay encoded in the redirect, so the browser reads them as one path segment of this app.
        Assert.Equal(returnUrl, PageUrls.Local(returnUrl));

    [Theory]
    [InlineData("/kataloq/məhsullar", "/kataloq/m%C9%99hsullar")]
    [InlineData("/customers?q=Əli Şirin", "/customers?q=%C6%8Fli %C5%9Eirin")]
    [InlineData("/notes/😀", "/notes/%F0%9F%98%80")]
    public void A_path_with_non_ascii_characters_is_kept_percent_encoded(string returnUrl, string expected) =>
        Assert.Equal(expected, PageUrls.Local(returnUrl));

    [Fact]
    public void A_return_url_that_is_not_valid_text_falls_back_home() =>
        Assert.Equal("/", PageUrls.Local("/notes/\uD83D"));

    [Fact]
    public async Task Signing_in_with_a_non_ascii_return_url_redirects_to_it()
    {
        var email = $"user-{Guid.NewGuid():N}@example.com";
        await _harness.SignUpAsync(email);
        await _harness.ConfirmAsync(email);

        var page = await _harness.Client.GetAsync("/Account/Login?returnUrl=%2Fkataloq%2Fm%C9%99hsullar", Ct);
        var form = BffHarness.LoginForm(await page.Content.ReadAsStringAsync(Ct), email, BffHarness.Password);
        form["ReturnUrl"] = "/kataloq/məhsullar";
        var posted = await _harness.Client.PostAsync("/Account/Login", new FormUrlEncodedContent(form), Ct);

        Assert.Equal(HttpStatusCode.Redirect, posted.StatusCode);
        Assert.Equal("/kataloq/m%C9%99hsullar", posted.Headers.Location?.OriginalString);
    }

    [Fact]
    public async Task Signing_in_from_the_page_as_a_browser_posts_it_redirects_to_the_encoded_return_url()
    {
        var email = $"user-{Guid.NewGuid():N}@example.com";
        await _harness.SignUpAsync(email);
        await _harness.ConfirmAsync(email);

        // A browser posts the form back to the address it came from, query string included.
        const string address = "/Account/Login?returnUrl=%2Fkataloq%2Fm%C9%99hsullar";
        var page = await _harness.Client.GetAsync(address, Ct);
        var form = BffHarness.LoginForm(await page.Content.ReadAsStringAsync(Ct), email, BffHarness.Password);
        var posted = await _harness.Client.PostAsync(address, new FormUrlEncodedContent(form), Ct);

        Assert.Equal(HttpStatusCode.Redirect, posted.StatusCode);
        Assert.Equal("/kataloq/m%C9%99hsullar", posted.Headers.Location?.OriginalString);
    }

    [Fact]
    public async Task The_login_cookie_leaves_the_redirect_to_the_page_and_keeps_the_security_stamp_check()
    {
        var options = _harness.Factory.Services.GetRequiredService<IOptionsMonitor<CookieAuthenticationOptions>>()
            .Get(IdentityConstants.ApplicationScheme);
        var http = new DefaultHttpContext { RequestServices = _harness.Factory.Services };
        var scheme = new AuthenticationScheme(IdentityConstants.ApplicationScheme, null, typeof(CookieAuthenticationHandler));

        await options.Events.RedirectToReturnUrl(
            new RedirectContext<CookieAuthenticationOptions>(http, scheme, options, new AuthenticationProperties(), "/kataloq/məhsullar"));

        Assert.Equal(StatusCodes.Status200OK, http.Response.StatusCode);
        Assert.False(http.Response.Headers.ContainsKey("Location"));
        Assert.Equal(nameof(SecurityStampValidator.ValidatePrincipalAsync), options.Events.OnValidatePrincipal.Method.Name);
    }

    [Fact]
    public async Task Signing_in_with_a_tab_hidden_second_slash_lands_on_the_home_page()
    {
        var email = $"user-{Guid.NewGuid():N}@example.com";
        await _harness.SignUpAsync(email);
        await _harness.ConfirmAsync(email);

        // The link as sent: returnUrl=%2F%09%2Fevil.example.
        var page = await _harness.Client.GetAsync("/Account/Login?returnUrl=%2F%09%2Fevil.example", Ct);
        var html = await page.Content.ReadAsStringAsync(Ct);
        Assert.Equal("/", WebUtility.HtmlDecode(BffHarness.HiddenValue(html, "ReturnUrl")));

        // The form posted with the value put back by hand.
        var form = BffHarness.LoginForm(html, email, BffHarness.Password);
        form["ReturnUrl"] = "/\t/evil.example";
        var posted = await _harness.Client.PostAsync("/Account/Login", new FormUrlEncodedContent(form), Ct);

        Assert.Equal(HttpStatusCode.Redirect, posted.StatusCode);
        Assert.Equal("/", posted.Headers.Location?.OriginalString);
    }
}
