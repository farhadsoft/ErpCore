using System.Net;
using ErpCore.Infrastructure.RateLimiting;

namespace ErpCore.IntegrationTests.Auth;

/// <summary>
/// ERPCO-931: what the account pages must not give away or take over. Their mail leaves behind the answer, a form on another page
/// cannot use up somebody's sign-in, and a second account signing in ends the app session the browser held.
/// </summary>
public sealed class AccountPageLowsTests(PostgresFixture postgres) : IAsyncLifetime, IClassFixture<PostgresFixture>
{
    private const string ResetAnswer = "If that address belongs to an account, a reset link is on its way.";

    private BffHarness _harness = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public ValueTask InitializeAsync()
    {
        _harness = new BffHarness(postgres);
        return _harness.InitializeAsync();
    }

    public ValueTask DisposeAsync() => _harness.DisposeAsync();

    [Fact]
    public async Task The_reset_page_answers_without_waiting_for_the_mail_server_and_without_its_failures()
    {
        var address = NewAddress("known");
        await _harness.SignUpAsync(address);
        var sent = _harness.Emails.Messages.Count;

        // The server does not answer: the page does, and the message follows once the server is back.
        var held = new TaskCompletionSource();
        _harness.Emails.Hold = held.Task;
        var answered = await ForgotAsync(address).WaitAsync(TimeSpan.FromSeconds(20), Ct);
        Assert.Contains(ResetAnswer, answered, StringComparison.Ordinal);
        held.SetResult();
        Assert.Equal(sent + 1, _harness.Emails.Messages.Count);

        // The server is down: an address with an account is answered as one without.
        _harness.Emails.Fails = true;
        Assert.Contains(ResetAnswer, await ForgotAsync(address), StringComparison.Ordinal);
        Assert.Contains(ResetAnswer, await ForgotAsync(NewAddress("unknown")), StringComparison.Ordinal);
        Assert.Equal(sent + 1, _harness.Emails.Messages.Count);
    }

    /// <summary>
    /// The other account forms count under the typed address. One that spelled the sign-in's key would use up somebody's attempts;
    /// those forms refuse control characters, so a key that holds one cannot be typed.
    /// </summary>
    [Fact]
    public void No_typed_address_spells_a_sign_in_key()
    {
        var key = AuthRateLimits.SignInKey("victim@example.com", "203.0.113.7");

        Assert.NotEqual(AuthRateLimits.EmailKey("victim@example.com|203.0.113.7"), key);
        Assert.Contains(key, char.IsControl);
    }

    [Fact]
    public async Task Another_account_signing_in_ends_the_app_session_and_the_same_one_keeps_it()
    {
        var first = NewAddress("first");
        var second = NewAddress("second");
        foreach (var address in new[] { first, second })
        {
            await _harness.SignUpAsync(address);
            await _harness.ConfirmAsync(address);
        }

        await _harness.LoginAsync(first);
        var tokens = $"SELECT count(*) FROM identity.\"OpenIddictTokens\" t JOIN identity.\"AspNetUsers\" u ON t.subject = u.id::text WHERE u.email = '{first}' AND t.type = 'urn:ietf:params:oauth:token-type:refresh_token' AND t.status = 'valid'";
        Assert.Equal(1, await CountAsync(tokens));
        Assert.Equal(HttpStatusCode.OK, (await _harness.Client.GetAsync("/bff/user", Ct)).StatusCode);

        Assert.Equal(HttpStatusCode.Redirect, (await _harness.PostLoginAsync(first)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await _harness.Client.GetAsync("/bff/user", Ct)).StatusCode);

        Assert.Equal(HttpStatusCode.Redirect, (await _harness.PostLoginAsync(second)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await _harness.Client.GetAsync("/bff/user", Ct)).StatusCode);
        Assert.Equal(0, await CountAsync(tokens));
    }

    private async Task<long> CountAsync(string sql)
    {
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(_harness.OwnerConnectionString, Ct);
        return await TestDatabase.CountAsync(owner, sql, Ct);
    }

    private static string NewAddress(string name) => $"{name}-{Guid.NewGuid():N}@example.com";

    private async Task<string> ForgotAsync(string address)
    {
        using var page = await _harness.Client.GetAsync("/Account/ForgotPassword", Ct);
        var html = await page.Content.ReadAsStringAsync(Ct);
        using var posted = await _harness.Client.PostAsync(
            "/Account/ForgotPassword",
            new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["Email"] = address,
                ["__RequestVerificationToken"] = BffHarness.HiddenValue(html, "__RequestVerificationToken"),
            }),
            Ct);
        Assert.Equal(HttpStatusCode.OK, posted.StatusCode);
        return await posted.Content.ReadAsStringAsync(Ct);
    }
}
