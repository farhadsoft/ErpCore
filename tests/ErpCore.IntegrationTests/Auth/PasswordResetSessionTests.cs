using System.Net;
using System.Security.Cryptography;
using System.Text;
using Npgsql;

namespace ErpCore.IntegrationTests.Auth;

/// <summary>
/// A password reset ends every other session of the user: the refresh tokens issued before it, the host's
/// session at once (its rows in every company are deleted), and the token server's own login cookie. The person who reset stays signed in, and
/// another user's session is not touched.
/// </summary>
public sealed class PasswordResetSessionTests(PostgresFixture postgres) : IAsyncLifetime, IClassFixture<PostgresFixture>
{
    private const string NewPassword = "N3w!Passw0rd#ABC";

    private BffHarness _harness = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public ValueTask InitializeAsync()
    {
        _harness = new BffHarness(postgres);
        return _harness.InitializeAsync();
    }

    public async ValueTask DisposeAsync() => await _harness.DisposeAsync();

    [Fact]
    public async Task A_refresh_token_issued_before_the_reset_is_refused()
    {
        var email = await SignedInUserAsync("reset-refresh");
        var refreshToken = await PkceRefreshTokenAsync(_harness.Client);

        await ResetPasswordAsync(email);

        await AssertInvalidGrantAsync(await _harness.RefreshAsync(refreshToken));
        var userId = await UserIdAsync(email);
        Assert.Equal(0, await CountAsync($"SELECT count(*) FROM identity.\"OpenIddictTokens\" WHERE subject = '{userId}' AND status = 'valid'"));
        Assert.Equal(0, await CountAsync($"SELECT count(*) FROM identity.\"OpenIddictAuthorizations\" WHERE subject = '{userId}' AND status = 'valid'"));
    }

    [Fact]
    public async Task The_host_session_ends_at_once_after_the_reset()
    {
        var email = await SignedInUserAsync("reset-bff");

        await ResetPasswordAsync(email);

        // The reset deletes the host session rows, so the cookie finds no ticket: no clock advance, no refresh needed (GH #6).
        Assert.Equal(HttpStatusCode.Unauthorized, (await _harness.Client.GetAsync("/bff/user", Ct)).StatusCode);
    }

    [Fact]
    public async Task The_token_server_login_cookie_from_before_the_reset_gets_no_new_code()
    {
        var email = await SignedInUserAsync("reset-cookie");

        await ResetPasswordAsync(email);

        var authorize = await _harness.Client.GetAsync(AuthorizePath(), Ct);
        Assert.Equal(HttpStatusCode.Redirect, authorize.StatusCode);
        Assert.StartsWith("/Account/Login", authorize.Headers.Location!.PathAndQuery, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_changed_security_stamp_alone_refuses_the_refresh_token_and_the_login_cookie()
    {
        // Revocation is not what refuses here: the tokens stay valid in the database, only the stamp changes (any future password
        // or two-factor change does the same).
        var email = await SignedInUserAsync("stamp");
        var refreshToken = await PkceRefreshTokenAsync(_harness.Client);
        var userId = await UserIdAsync(email);

        await ExecuteAsync($"UPDATE identity.\"AspNetUsers\" SET security_stamp = '{Guid.NewGuid():N}' WHERE id = '{userId}'");

        await AssertInvalidGrantAsync(await _harness.RefreshAsync(refreshToken));
        Assert.Equal(0, await CountAsync($"SELECT count(*) FROM identity.\"OpenIddictTokens\" WHERE subject = '{userId}' AND status = 'revoked'"));
        Assert.Equal(1, await CountAsync($"SELECT count(*) FROM audit.entries WHERE action = 'refresh_denied' AND user_id = '{userId}' AND entity_type = 'identity.session' AND changes::text LIKE '%security_stamp_changed%'"));

        var authorize = await _harness.Client.GetAsync(AuthorizePath(), Ct);
        Assert.Equal(HttpStatusCode.Redirect, authorize.StatusCode);
        Assert.StartsWith("/Account/Login", authorize.Headers.Location!.PathAndQuery, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_person_who_reset_stays_signed_in_and_other_users_keep_their_sessions()
    {
        var email = await SignedInUserAsync("reset-self");
        var other = $"reset-other-{Guid.NewGuid():N}@example.com";
        await _harness.SignUpAsync(other);
        await _harness.ConfirmAsync(other);
        var otherBrowser = _harness.NewBrowser();
        await BffHarness.LoginAsync(otherBrowser, other);
        var otherRefresh = await PkceRefreshTokenAsync(otherBrowser);

        var resetBrowser = await ResetPasswordAsync(email);

        // The new login cookie carries the new stamp: it gets a code, and the code and its refresh token work.
        var code = await _harness.AuthorizationCodeAsync(resetBrowser, "openid email profile offline_access");
        var redeemed = await _harness.RedeemAsync(code);
        Assert.Equal(HttpStatusCode.OK, redeemed.StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await _harness.RefreshAsync(Token(await redeemed.Content.ReadAsStringAsync(Ct)))).StatusCode);

        // Another user's refresh token and host session are untouched.
        Assert.Equal(HttpStatusCode.OK, (await _harness.RefreshAsync(otherRefresh)).StatusCode);
        _harness.Clock.Advance(TimeSpan.FromMinutes(20));
        Assert.Equal(HttpStatusCode.OK, (await otherBrowser.GetAsync("/bff/user", Ct)).StatusCode);
    }

    [Fact]
    public async Task A_code_issued_before_the_reset_is_refused()
    {
        var email = await SignedInUserAsync("code-before");
        var code = await _harness.AuthorizationCodeAsync(_harness.Client, "openid email profile offline_access");

        await ResetPasswordAsync(email);

        await AssertInvalidGrantAsync(await _harness.RedeemAsync(code));
    }

    [Fact]
    public async Task The_security_stamp_is_in_no_client_readable_token()
    {
        await SignedInUserAsync("stamp-leak");
        var redeemed = await _harness.RedeemAsync(await _harness.AuthorizationCodeAsync(_harness.Client, "openid email profile offline_access"));
        var body = BffHarness.Json(await redeemed.Content.ReadAsStringAsync(Ct));
        foreach (var name in new[] { "access_token", "id_token" })
        {
            var part = body.GetProperty(name).GetString()!.Split('.')[1].Replace('-', '+').Replace('_', '/');
            var payload = Encoding.UTF8.GetString(Convert.FromBase64String(part.PadRight((part.Length + 3) / 4 * 4, '=')));
            Assert.Contains("sub", payload, StringComparison.Ordinal);
            Assert.DoesNotContain("security_stamp", payload, StringComparison.Ordinal);
        }
    }

    private async Task<string> SignedInUserAsync(string prefix)
    {
        var email = $"{prefix}-{Guid.NewGuid():N}@example.com";
        await _harness.SignUpAsync(email);
        await _harness.ConfirmAsync(email);
        await _harness.LoginAsync(email);
        Assert.Equal(HttpStatusCode.OK, (await _harness.Client.GetAsync("/bff/user", Ct)).StatusCode);
        return email;
    }

    /// <summary>A code from the browser's token server session, redeemed by the public test client: its refresh token.</summary>
    private async Task<string> PkceRefreshTokenAsync(HttpClient browser)
    {
        var redeemed = await _harness.RedeemAsync(await _harness.AuthorizationCodeAsync(browser, "openid email profile offline_access"));
        Assert.Equal(HttpStatusCode.OK, redeemed.StatusCode);
        return Token(await redeemed.Content.ReadAsStringAsync(Ct));
    }

    /// <summary>"Forgot password" and the emailed link, in a second browser; returns that browser, now signed in.</summary>
    private async Task<HttpClient> ResetPasswordAsync(string email)
    {
        var browser = _harness.NewBrowser();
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
            ["NewPassword"] = NewPassword,
            ["__RequestVerificationToken"] = BffHarness.HiddenValue(html, "__RequestVerificationToken"),
        }), Ct);
        Assert.Contains("The password is saved", await reset.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
        return browser;
    }

    private static string AuthorizePath()
    {
        var verifier = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        var challenge = Convert.ToBase64String(SHA256.HashData(Encoding.ASCII.GetBytes(verifier))).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        return "/connect/authorize?" + string.Join('&',
            $"client_id={TestCallbacks.PkceClientId}",
            $"redirect_uri={Uri.EscapeDataString(TestCallbacks.RedirectUri)}",
            "response_type=code",
            $"scope={Uri.EscapeDataString("openid email profile offline_access")}",
            $"code_challenge={challenge}",
            "code_challenge_method=S256",
            "state=test");
    }

    private static async Task AssertInvalidGrantAsync(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("invalid_grant", BffHarness.Json(await response.Content.ReadAsStringAsync(Ct)).GetProperty("error").GetString());
    }

    private static string Token(string body) =>
        BffHarness.Json(body).TryGetProperty("refresh_token", out var value) && value.GetString() is { Length: > 0 } token
            ? token
            : throw new InvalidOperationException($"refresh_token is missing from the token response: {body}");

    private async Task<Guid> UserIdAsync(string email)
    {
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(_harness.OwnerConnectionString, Ct);
        await using var command = new NpgsqlCommand("SELECT id FROM identity.\"AspNetUsers\" WHERE email = @email", owner);
        command.Parameters.AddWithValue("email", email);
        return (Guid)(await command.ExecuteScalarAsync(Ct))!;
    }

    private async Task<long> CountAsync(string sql)
    {
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(_harness.OwnerConnectionString, Ct);
        return await TestDatabase.CountAsync(owner, sql, Ct);
    }

    private async Task ExecuteAsync(string sql)
    {
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(_harness.OwnerConnectionString, Ct);
        await TestDatabase.ExecuteAsync(owner, sql, Ct);
    }
}
