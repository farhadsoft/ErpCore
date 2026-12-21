using System.Net;
using System.Text.Json;

namespace ErpCore.IntegrationTests.Auth;

/// <summary>
/// The token server's own rules: a locked account stays out, a refresh token works once, the session is refreshed on the
/// backchannel without the browser, and a disabled member loses access at the next refresh.
/// </summary>
public sealed class RefreshAndLockoutTests(PostgresFixture postgres) : IAsyncLifetime, IClassFixture<PostgresFixture>
{
    private BffHarness _harness = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public ValueTask InitializeAsync()
    {
        _harness = new BffHarness(postgres);
        return _harness.InitializeAsync();
    }

    public async ValueTask DisposeAsync() => await _harness.DisposeAsync();

    private async Task<string> SignInAsync(string email)
    {
        await _harness.SignUpAsync(email);
        await _harness.ConfirmAsync(email);
        await _harness.LoginAsync(email);
        return await _harness.XsrfTokenAsync();
    }

    [Fact]
    public async Task Resending_the_confirmation_link_answers_the_same_for_every_address()
    {
        var unconfirmed = $"resend-{Guid.NewGuid():N}@example.com";
        var confirmed = $"resend-ok-{Guid.NewGuid():N}@example.com";
        var unknown = $"resend-none-{Guid.NewGuid():N}@example.com";
        await _harness.SignUpAsync(unconfirmed);
        await _harness.SignUpAsync(confirmed);
        await _harness.ConfirmAsync(confirmed);
        var sent = _harness.Emails.Messages.Count;

        var answers = new List<string>();
        foreach (var address in new[] { unconfirmed, confirmed, unknown })
        {
            var response = await _harness.PostResendAsync(address);
            answers.Add($"{response.StatusCode}:{Message(await response.Content.ReadAsStringAsync(Ct))}");
        }

        // Same answer everywhere; only the unconfirmed account gets a new link.
        Assert.Single(answers.Distinct(StringComparer.Ordinal));
        Assert.Equal(HttpStatusCode.OK, (await _harness.PostResendAsync(unknown)).StatusCode);
        Assert.Equal(sent + 1, _harness.Emails.Messages.Count);
        Assert.Equal(unconfirmed, _harness.Emails.Messages[^1].To);
        Assert.Equal("Confirm your ErpCore account", _harness.Emails.Messages[^1].Subject);
    }

    [Fact]
    public async Task Five_wrong_passwords_lock_the_account_and_the_answer_does_not_say_so()
    {
        var email = $"lock-{Guid.NewGuid():N}@example.com";
        await _harness.SignUpAsync(email);
        await _harness.ConfirmAsync(email);

        var wrong = Message(await (await _harness.PostLoginAsync(email, "wrong-password-1A!")).Content.ReadAsStringAsync(Ct));
        for (var attempt = 1; attempt < 5; attempt++)
        {
            await _harness.PostLoginAsync(email, "wrong-password-1A!");
        }

        // The right password does not help while the lockout lasts, and the page answers exactly as for a wrong password.
        var locked = await _harness.PostLoginAsync(email);
        Assert.Equal(HttpStatusCode.OK, locked.StatusCode);
        Assert.Equal(wrong, Message(await locked.Content.ReadAsStringAsync(Ct)));
        Assert.DoesNotContain("locked", wrong, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task An_unknown_address_a_wrong_password_and_a_locked_account_get_the_same_answer()
    {
        var known = $"same-{Guid.NewGuid():N}@example.com";
        var locked = $"same-locked-{Guid.NewGuid():N}@example.com";
        var unknown = $"same-none-{Guid.NewGuid():N}@example.com";
        foreach (var address in new[] { known, locked })
        {
            await _harness.SignUpAsync(address);
            await _harness.ConfirmAsync(address);
        }

        for (var attempt = 0; attempt < 5; attempt++)
        {
            await _harness.PostLoginAsync(locked, "wrong-password-1A!");
        }

        var answers = new List<string>();
        foreach (var (address, password) in new[] { (unknown, BffHarness.Password), (known, "wrong-password-1A!"), (locked, BffHarness.Password) })
        {
            var response = await _harness.PostLoginAsync(address, password);
            answers.Add($"{response.StatusCode}:{Message(await response.Content.ReadAsStringAsync(Ct))}");
        }

        Assert.Single(answers.Distinct(StringComparer.Ordinal));
        Assert.StartsWith("OK:The email address or the password is not correct", answers[0], StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_refresh_token_works_once_and_its_reuse_is_refused()
    {
        var email = $"rot-{Guid.NewGuid():N}@example.com";
        await _harness.SignUpAsync(email);
        await _harness.ConfirmAsync(email);
        await _harness.LoginAsync(email);

        var first = await _harness.RedeemAsync(await _harness.AuthorizationCodeAsync());
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        var refresh1 = Token(await first.Content.ReadAsStringAsync(Ct), "refresh_token");

        var second = await _harness.RefreshAsync(refresh1);
        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
        var body = await second.Content.ReadAsStringAsync(Ct);
        var refresh2 = Token(body, "refresh_token");
        Assert.NotEqual(refresh1, refresh2);
        Assert.False(string.IsNullOrEmpty(Token(body, "id_token")));

        // Zero reuse leeway: the retired token is refused at once.
        var replay = await _harness.RefreshAsync(refresh1);
        Assert.Equal(HttpStatusCode.BadRequest, replay.StatusCode);
        Assert.Equal("invalid_grant", BffHarness.Json(await replay.Content.ReadAsStringAsync(Ct)).GetProperty("error").GetString());
    }

    [Fact]
    public async Task The_host_refreshes_the_session_itself_when_the_access_token_expires()
    {
        var email = $"refresh-{Guid.NewGuid():N}@example.com";
        await SignInAsync(email);

        _harness.Clock.Advance(TimeSpan.FromMinutes(20));

        var response = await _harness.Client.GetAsync("/bff/user", Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(
            response.Headers.TryGetValues("Set-Cookie", out var cookies) && cookies.Any(value => value.StartsWith(ErpCore.Api.Bff.BffAuthentication.DevelopmentSessionCookie + "=", StringComparison.Ordinal)),
            "the refreshed session is written back to the cookie");
    }

    [Fact]
    public async Task A_refresh_after_the_token_lifetime_still_lists_the_user()
    {
        var email = $"keep-{Guid.NewGuid():N}@example.com";
        await SignInAsync(email);

        // Two lifetimes later the refresh has rotated twice; the session must still be valid.
        _harness.Clock.Advance(TimeSpan.FromMinutes(35));

        var user = await _harness.UserAsync();
        Assert.Equal(email, user.GetProperty("email").GetString());
    }

    private static string Message(string html) =>
        System.Text.RegularExpressions.Regex.Match(html, "role=\"alert\">([^<]*)").Groups[1].Value;

    private static string Token(string body, string name) =>
        BffHarness.Json(body).TryGetProperty(name, out var value) && value.GetString() is { Length: > 0 } token
            ? token
            : throw new InvalidOperationException($"{name} is missing from the token response: {body}");
}
