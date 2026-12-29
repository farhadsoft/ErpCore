using System.Net;

namespace ErpCore.IntegrationTests.Auth;

/// <summary>
/// The limits that make guessing expensive: per account (many addresses, one account), per address (one address, many accounts) and
/// per user for refresh grants, and per address on the confirmation link, each independent of the others.
/// </summary>
public sealed class AuthRateLimitTests(PostgresFixture postgres) : IAsyncLifetime, IClassFixture<PostgresFixture>
{
    private BffHarness _harness = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public ValueTask InitializeAsync()
    {
        _harness = new BffHarness(postgres);
        return _harness.InitializeAsync();
    }

    public async ValueTask DisposeAsync() => await _harness.DisposeAsync();

    [Fact]
    public async Task The_email_limit_stops_a_fourth_attempt_for_one_account_but_not_for_another()
    {
        await using var harness = new BffHarness(postgres, new Dictionary<string, string?>
        {
            ["RateLimiting__StrictEmail__PermitLimit"] = "3",
        });
        await harness.InitializeAsync();

        var email = $"limit-{Guid.NewGuid():N}@example.com";
        var other = $"other-{Guid.NewGuid():N}@example.com";
        await harness.SignUpAsync(email);
        await harness.ConfirmAsync(email);
        await harness.SignUpAsync(other);
        await harness.ConfirmAsync(other);

        for (var attempt = 0; attempt < 3; attempt++)
        {
            Assert.NotEqual(HttpStatusCode.TooManyRequests, (await harness.PostLoginAsync(email, "wrong-password-1A!")).StatusCode);
        }

        var limited = await harness.PostLoginAsync(email, "wrong-password-1A!");
        Assert.Equal(HttpStatusCode.TooManyRequests, limited.StatusCode);
        Assert.Contains("Too many attempts", await limited.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);

        // Another account from the same address is unaffected: the limit is about the account and the caller together.
        Assert.NotEqual(HttpStatusCode.TooManyRequests, (await harness.PostLoginAsync(other, "wrong-password-1A!")).StatusCode);
    }

    [Fact]
    public async Task The_address_limit_stops_a_fourth_request_to_the_sign_in_page()
    {
        await using var harness = new BffHarness(postgres, new Dictionary<string, string?>
        {
            ["RateLimiting__SignIn__PermitLimit"] = "3",
        });
        await harness.InitializeAsync();

        for (var request = 0; request < 3; request++)
        {
            Assert.Equal(HttpStatusCode.OK, (await harness.Client.GetAsync("/Account/Login", Ct)).StatusCode);
        }

        Assert.Equal(HttpStatusCode.TooManyRequests, (await harness.Client.GetAsync("/Account/Login", Ct)).StatusCode);
    }

    [Theory]
    [InlineData("az-AZ,az;q=0.9", "Həddən artıq cəhd edildi. Sonra yenidən yoxlayın.", "Daxil olma səhifəsinə qayıt")]
    [InlineData("en-US,en;q=0.9", "Too many attempts. Try again later.", "Back to sign in")]
    public async Task A_browser_over_the_limit_gets_a_page_in_its_language(string language, string message, string back)
    {
        await using var harness = new BffHarness(postgres, new Dictionary<string, string?>
        {
            ["RateLimiting__SignIn__PermitLimit"] = "1",
        });
        await harness.InitializeAsync();
        Assert.Equal(HttpStatusCode.OK, (await harness.Client.GetAsync("/Account/Login", Ct)).StatusCode);

        using var request = new HttpRequestMessage(HttpMethod.Get, "/Account/Login");
        request.Headers.TryAddWithoutValidation("Accept", "text/html,application/xhtml+xml,*/*;q=0.8");
        request.Headers.TryAddWithoutValidation("Accept-Language", language);
        var limited = await harness.Client.SendAsync(request, Ct);

        Assert.Equal(HttpStatusCode.TooManyRequests, limited.StatusCode);
        Assert.Equal("text/html", limited.Content.Headers.ContentType?.MediaType);
        var html = WebUtility.HtmlDecode(await limited.Content.ReadAsStringAsync(Ct));
        Assert.Contains(message, html, StringComparison.Ordinal);
        Assert.Contains(back, html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_sign_in_page_and_the_other_account_pages_count_apart()
    {
        await using var harness = new BffHarness(postgres, new Dictionary<string, string?>
        {
            ["RateLimiting__Strict__PermitLimit"] = "2",
            ["RateLimiting__SignIn__PermitLimit"] = "4",
        });
        await harness.InitializeAsync();

        for (var request = 0; request < 2; request++)
        {
            Assert.Equal(HttpStatusCode.OK, (await harness.Client.GetAsync("/Account/ForgotPassword", Ct)).StatusCode);
        }

        Assert.Equal(HttpStatusCode.TooManyRequests, (await harness.Client.GetAsync("/Account/ForgotPassword", Ct)).StatusCode);

        // A shop's cashiers share one address: the sign-in pages allow them more than the other account pages do.
        for (var request = 0; request < 4; request++)
        {
            Assert.Equal(HttpStatusCode.OK, (await harness.Client.GetAsync("/Account/Login", Ct)).StatusCode);
        }

        Assert.Equal(HttpStatusCode.TooManyRequests, (await harness.Client.GetAsync("/Account/Login", Ct)).StatusCode);
    }

    [Fact]
    public async Task The_address_limit_stops_a_fourth_request_to_the_confirmation_page()
    {
        await using var harness = new BffHarness(postgres, new Dictionary<string, string?>
        {
            ["RateLimiting__Confirm__PermitLimit"] = "3",
        });
        await harness.InitializeAsync();

        for (var request = 0; request < 3; request++)
        {
            Assert.Equal(HttpStatusCode.OK, (await harness.Client.GetAsync(ConfirmationLink(), Ct)).StatusCode);
        }

        var limited = await harness.Client.GetAsync(ConfirmationLink(), Ct);
        Assert.Equal(HttpStatusCode.TooManyRequests, limited.StatusCode);
        Assert.Contains("Too many attempts", await limited.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
        Assert.Equal("no-referrer", string.Join(",", limited.Headers.GetValues("Referrer-Policy")));
    }

    [Fact]
    public async Task The_confirmation_page_has_its_own_bucket()
    {
        await using var harness = new BffHarness(postgres, new Dictionary<string, string?>
        {
            ["RateLimiting__SignIn__PermitLimit"] = "3",
            ["RateLimiting__Confirm__PermitLimit"] = "3",
        });
        await harness.InitializeAsync();

        // Spending the sign-in bucket leaves the confirmation page with all of its permits.
        for (var request = 0; request < 3; request++)
        {
            Assert.Equal(HttpStatusCode.OK, (await harness.Client.GetAsync("/Account/Login", Ct)).StatusCode);
        }

        Assert.Equal(HttpStatusCode.TooManyRequests, (await harness.Client.GetAsync("/Account/Login", Ct)).StatusCode);

        for (var request = 0; request < 3; request++)
        {
            Assert.Equal(HttpStatusCode.OK, (await harness.Client.GetAsync(ConfirmationLink(), Ct)).StatusCode);
        }

        Assert.Equal(HttpStatusCode.TooManyRequests, (await harness.Client.GetAsync(ConfirmationLink(), Ct)).StatusCode);

        // And the other way round: confirmation requests never touch the sign-in bucket.
        await using var fresh = new BffHarness(postgres, new Dictionary<string, string?>
        {
            ["RateLimiting__SignIn__PermitLimit"] = "3",
            ["RateLimiting__Confirm__PermitLimit"] = "3",
        });
        await fresh.InitializeAsync();

        for (var request = 0; request < 4; request++)
        {
            await fresh.Client.GetAsync(ConfirmationLink(), Ct);
        }

        for (var request = 0; request < 3; request++)
        {
            Assert.Equal(HttpStatusCode.OK, (await fresh.Client.GetAsync("/Account/Login", Ct)).StatusCode);
        }
    }

    [Fact]
    public async Task The_refresh_limit_counts_per_user()
    {
        await using var harness = new BffHarness(postgres, new Dictionary<string, string?>
        {
            ["RateLimiting__Refresh__PermitLimit"] = "2",
        });
        await harness.InitializeAsync();

        var first = $"peruser-a-{Guid.NewGuid():N}@example.com";
        var second = $"peruser-b-{Guid.NewGuid():N}@example.com";

        // Two browsers: one per user, each with its own session.
        var browserA = harness.NewBrowser();
        var browserB = harness.NewBrowser();
        foreach (var (browser, email) in new[] { (browserA, first), (browserB, second) })
        {
            await harness.SignUpAsync(email);
            await harness.ConfirmAsync(email);
            await BffHarness.LoginAsync(browser, email);
        }

        var firstRefresh = await RefreshTokenAsync(harness, browserA, first);
        var secondRefresh = await RotateAsync(harness, firstRefresh);
        var thirdRefresh = await RotateAsync(harness, secondRefresh);
        Assert.Equal(HttpStatusCode.TooManyRequests, (await harness.RefreshAsync(thirdRefresh)).StatusCode);

        // The other user's own bucket is untouched.
        var refreshB = await RefreshTokenAsync(harness, browserB, second);
        Assert.Equal(HttpStatusCode.OK, (await harness.RefreshAsync(refreshB)).StatusCode);
    }

    /// <summary>A confirmation link for an account that does not exist; the page answers it with its own message.</summary>
    private static string ConfirmationLink() => $"/Account/ConfirmEmail?userId={Guid.NewGuid()}&code=made-up-token";

    private static async Task<string> RefreshTokenAsync(BffHarness harness, HttpClient browser, string email)
    {
        var code = await harness.AuthorizationCodeAsync(browser, "openid email profile offline_access");
        var tokens = await harness.RedeemAsync(code);
        Assert.Equal(HttpStatusCode.OK, tokens.StatusCode);
        return BffHarness.Json(await tokens.Content.ReadAsStringAsync(Ct)).GetProperty("refresh_token").GetString()!;
    }

    /// <summary>One refresh: the old token is spent, the returned one is the next.</summary>
    private static async Task<string> RotateAsync(BffHarness harness, string refreshToken)
    {
        var response = await harness.RefreshAsync(refreshToken);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return BffHarness.Json(await response.Content.ReadAsStringAsync(Ct)).GetProperty("refresh_token").GetString()!;
    }
}
