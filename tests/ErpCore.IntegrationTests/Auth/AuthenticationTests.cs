using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ErpCore.Api.Bff;

namespace ErpCore.IntegrationTests.Auth;

/// <summary>
/// The host's session end to end: sign up, confirm, sign in through the account page and the authorize endpoint, and use the cookie.
/// Nothing here may hand a token to the browser.
/// </summary>
public sealed class AuthenticationTests(PostgresFixture postgres) : IAsyncLifetime, IClassFixture<PostgresFixture>
{
    private BffHarness _harness = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public ValueTask InitializeAsync()
    {
        _harness = new BffHarness(postgres);
        return _harness.InitializeAsync();
    }

    public async ValueTask DisposeAsync() => await _harness.DisposeAsync();

    private static string NewEmail() => $"user-{Guid.NewGuid():N}@example.com";

    [Fact]
    public async Task A_login_before_the_address_is_confirmed_is_refused_and_after_it_succeeds()
    {
        var email = NewEmail();
        var tenant = await _harness.SignUpAsync(email);

        var refused = await _harness.PostLoginAsync(email);
        Assert.Equal(HttpStatusCode.OK, refused.StatusCode);
        Assert.Contains("onfirm your email", await refused.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);

        await _harness.ConfirmAsync(email);
        await _harness.LoginAsync(email);

        var user = await _harness.UserAsync();
        Assert.Equal(email, user.GetProperty("email").GetString());
        Assert.Equal(tenant.Value, user.GetProperty("tenantId").GetGuid());
    }

    [Fact]
    public async Task The_session_cookie_is_httponly_secure_and_strict_and_no_token_is_handed_to_the_browser()
    {
        var email = NewEmail();
        await _harness.SignUpAsync(email);
        await _harness.ConfirmAsync(email);
        await _harness.LoginAsync(email, returnUrl: "/customers");

        // A fresh login, read step by step, so the header that sets the cookie can be inspected.
        using var anonymous = _harness.Factory.CreateClient(new()
        {
            BaseAddress = new Uri(BffHarness.PublicOrigin),
            AllowAutoRedirect = false,
            HandleCookies = true,
        });
        await SignInAsync(anonymous, email);

        var response = await _harness.Client.GetAsync("/bff/user", Ct);
        var body = await response.Content.ReadAsStringAsync(Ct);
        using var json = JsonDocument.Parse(body);
        Assert.DoesNotContain("access_token", body, StringComparison.Ordinal);
        Assert.DoesNotContain("refresh_token", body, StringComparison.Ordinal);
        Assert.DoesNotContain("id_token", body, StringComparison.Ordinal);
        Assert.Equal(["email", "permissions", "restrictLocations", "tenantId", "userId", "warehouseIds"], json.RootElement.EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task Signing_out_ends_the_session_and_the_next_request_is_anonymous()
    {
        var email = NewEmail();
        await _harness.SignUpAsync(email);
        await _harness.ConfirmAsync(email);
        await _harness.LoginAsync(email);
        var token = await _harness.XsrfTokenAsync();

        var logout = await _harness.Client.PostAsync(
            "/bff/logout",
            new FormUrlEncodedContent(new Dictionary<string, string> { ["__RequestVerificationToken"] = token }),
            Ct);

        Assert.Equal(HttpStatusCode.Redirect, logout.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await _harness.Client.GetAsync("/bff/user", Ct)).StatusCode);
    }

    [Fact]
    public async Task Logging_out_revokes_the_refresh_token_at_the_token_server()
    {
        var email = NewEmail();
        await _harness.SignUpAsync(email);
        await _harness.ConfirmAsync(email);

        // Two sessions of the same user: one signs out, the other shows that a live refresh token still works (the control).
        await _harness.LoginAsync(email);
        var signingOut = _harness.HostRefreshToken();
        var other = _harness.NewBrowser();
        await BffHarness.LoginAsync(other, email);
        var stillValid = _harness.HostRefreshToken();
        Assert.NotEqual(signingOut, stillValid);
        Assert.Equal(HttpStatusCode.OK, (await _harness.RefreshAsBffAsync(stillValid)).StatusCode);

        var logout = await _harness.Client.PostAsync(
            "/bff/logout",
            new FormUrlEncodedContent(new Dictionary<string, string> { ["__RequestVerificationToken"] = await _harness.XsrfTokenAsync() }),
            Ct);
        Assert.Equal(HttpStatusCode.Redirect, logout.StatusCode);

        var replay = await _harness.RefreshAsBffAsync(signingOut);
        Assert.Equal(HttpStatusCode.BadRequest, replay.StatusCode);
        Assert.Equal("invalid_grant", BffHarness.Json(await replay.Content.ReadAsStringAsync(Ct)).GetProperty("error").GetString());
    }

    [Fact]
    public async Task A_login_by_an_unconfirmed_account_says_so_only_with_the_right_password()
    {
        var email = NewEmail();
        await _harness.SignUpAsync(email);

        var wrong = await _harness.PostLoginAsync(email, "Wrong-password-1A!");
        var wrongBody = await wrong.Content.ReadAsStringAsync(Ct);
        // The same generic answer as any bad password: nothing here says the address exists.
        Assert.Contains("not correct", wrongBody, StringComparison.Ordinal);
        Assert.DoesNotContain("Confirm your email", wrongBody, StringComparison.Ordinal);

        var right = await _harness.PostLoginAsync(email);
        Assert.Contains("onfirm your email", await right.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_state_changing_request_without_the_antiforgery_token_is_a_400_problem()
    {
        var email = NewEmail();
        await _harness.SignUpAsync(email);
        await _harness.ConfirmAsync(email);
        await _harness.LoginAsync(email);

        var response = await _harness.Client.PostAsync("/bff/logout", new FormUrlEncodedContent([]), Ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync(Ct);
        using var problem = JsonDocument.Parse(body);
        Assert.Equal("bff.antiforgery", problem.RootElement.GetProperty("code").GetString());
        Assert.Equal(HttpStatusCode.OK, (await _harness.Client.GetAsync("/bff/user", Ct)).StatusCode);
    }

    [Theory]
    [InlineData("Basic eDp5")]
    [InlineData("bearer x")]
    public async Task A_cookie_request_with_another_authorization_header_still_needs_the_antiforgery_token(string authorization)
    {
        var email = NewEmail();
        await _harness.SignUpAsync(email);
        await _harness.ConfirmAsync(email);
        await _harness.LoginAsync(email);
        using var request = new HttpRequestMessage(HttpMethod.Post, "/bff/logout") { Content = new FormUrlEncodedContent([]) };
        request.Headers.TryAddWithoutValidation("Authorization", authorization);

        var response = await _harness.Client.SendAsync(request, Ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        using var problem = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct));
        Assert.Equal("bff.antiforgery", problem.RootElement.GetProperty("code").GetString());
        Assert.Equal(HttpStatusCode.OK, (await _harness.Client.GetAsync("/bff/user", Ct)).StatusCode);
    }

    [Theory]
    [InlineData("/bff/logout")]
    [InlineData("/bff/tenant")]
    public async Task A_session_endpoint_always_needs_the_antiforgery_token(string path)
    {
        var email = NewEmail();
        await _harness.SignUpAsync(email);
        await _harness.ConfirmAsync(email);
        await _harness.LoginAsync(email);
        using var request = new HttpRequestMessage(HttpMethod.Post, path)
        {
            Content = JsonContent.Create(new { tenantId = Guid.NewGuid() }),
        };
        request.Headers.TryAddWithoutValidation("Authorization", "Bearer x");

        var response = await _harness.Client.SendAsync(request, Ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        using var problem = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct));
        Assert.Equal("bff.antiforgery", problem.RootElement.GetProperty("code").GetString());
        Assert.Equal(HttpStatusCode.OK, (await _harness.Client.GetAsync("/bff/user", Ct)).StatusCode);
    }

    [Fact]
    public async Task The_password_grant_is_disabled()
    {
        var response = await _harness.PostTokenAsync(new Dictionary<string, string>
        {
            ["grant_type"] = "password",
            ["client_id"] = TestCallbacks.PkceClientId,
            ["username"] = NewEmail(),
            ["password"] = BffHarness.Password,
        });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(
            "unsupported_grant_type",
            BffHarness.Json(await response.Content.ReadAsStringAsync(Ct)).GetProperty("error").GetString());
    }

    [Fact]
    public async Task An_authorization_request_without_a_code_challenge_is_refused()
    {
        var email = NewEmail();
        await _harness.SignUpAsync(email);
        await _harness.ConfirmAsync(email);
        await _harness.LoginAsync(email);

        var response = await _harness.Client.GetAsync(
            $"/connect/authorize?client_id={TestCallbacks.PkceClientId}&redirect_uri={Uri.EscapeDataString(TestCallbacks.RedirectUri)}&response_type=code&scope=openid%20email%20profile",
            Ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("invalid_request", await response.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
    }

    /// <summary>The cookie attributes on the response that sets the session, walked step by step.</summary>
    private static async Task SignInAsync(HttpClient client, string email)
    {
        var login = await client.GetAsync("/bff/login", Ct);
        var authorize = await client.GetAsync(BffHarness.PathOf(login), Ct);
        var page = await client.GetAsync(BffHarness.PathOf(authorize), Ct);
        var html = await page.Content.ReadAsStringAsync(Ct);

        var posted = await client.PostAsync(
            "/Account/Login",
            new FormUrlEncodedContent(BffHarness.LoginForm(html, email, BffHarness.Password)),
            Ct);
        var formPage = await client.GetAsync(BffHarness.PathOf(posted), Ct);
        var form = await formPage.Content.ReadAsStringAsync(Ct);
        var callback = await client.PostAsync(
            BffHarness.AutoPostAction(form),
            new FormUrlEncodedContent(BffHarness.AutoPostFields(form)),
            Ct);

        // Development runs over plain http, so the cookie has a plain name there; production uses the __Host- prefix.
        var cookie = callback.Headers.TryGetValues("Set-Cookie", out var values)
            ? values.Single(value => value.StartsWith(BffAuthentication.DevelopmentSessionCookie + "=", StringComparison.Ordinal))
            : throw new InvalidOperationException("The login did not set the session cookie.");

        Assert.Contains("httponly", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("secure", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("samesite=strict", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("path=/", cookie, StringComparison.OrdinalIgnoreCase);
    }
}
