using System.Net;
using ErpCore.Modules.Identity.Domain;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace ErpCore.IntegrationTests.Auth;

/// <summary>
/// Failed sign-ins with the shipped limits: a client that used up its allowance for an account is refused for that account, but
/// cannot lock it for the owner; only failures from several clients together lock the account.
/// </summary>
public sealed class SignInFailureLimitTests(PostgresFixture postgres) : IAsyncLifetime, IClassFixture<PostgresFixture>
{
    private const string ClientHeader = "X-Test-Client";
    private const string NewPassword = "N3w!Passw0rd#ABC";

    private BffHarness _harness = null!;

    public ValueTask InitializeAsync()
    {
        // The shipped values (5 per client and account, 20 per account), not the harness's short ones.
        _harness = new BffHarness(
            postgres,
            new Dictionary<string, string?>
            {
                ["RateLimiting__SignInFailures__PermitLimit"] = "5",
                ["RateLimiting__AccountFailures__PermitLimit"] = "20",
            },
            services =>
            {
                services.AddSingleton<IStartupFilter>(new ClientAddressStartupFilter());
                services.AddSingleton<CountingPasswordHasher>();
                services.AddSingleton<IPasswordHasher<AppUser>>(provider => provider.GetRequiredService<CountingPasswordHasher>());
            });
        return _harness.InitializeAsync();
    }

    public async ValueTask DisposeAsync() => await _harness.DisposeAsync();

    [Fact]
    public async Task One_client_with_many_wrong_passwords_cannot_lock_the_account_for_its_owner()
    {
        var email = await AccountAsync();

        UseClient("198.51.100.1");
        for (var attempt = 0; attempt < 30; attempt++)
        {
            Assert.Equal(HttpStatusCode.OK, (await _harness.PostLoginAsync(email, "wrong-password-1A!")).StatusCode);
        }

        // That client is refused for the account even with the right password ...
        Assert.Equal(HttpStatusCode.OK, (await _harness.PostLoginAsync(email)).StatusCode);

        // ... while the owner, from their own address, signs in.
        UseClient("198.51.100.2");
        Assert.Equal(HttpStatusCode.Redirect, (await _harness.PostLoginAsync(email)).StatusCode);
    }

    [Fact]
    public async Task Failures_from_several_clients_together_lock_the_account()
    {
        var email = await AccountAsync();

        for (var client = 1; client <= 4; client++)
        {
            UseClient($"198.51.100.{client}");
            for (var attempt = 0; attempt < 5; attempt++)
            {
                await _harness.PostLoginAsync(email, "wrong-password-1A!");
            }
        }

        UseClient("198.51.100.9");
        Assert.Equal(HttpStatusCode.OK, (await _harness.PostLoginAsync(email)).StatusCode);
    }

    [Fact]
    public async Task Another_spelling_of_the_address_shares_the_client_allowance()
    {
        var email = await AccountAsync();
        var kelvin = KelvinSpelling(email);

        UseClient("198.51.100.1");
        for (var attempt = 0; attempt < 5; attempt++)
        {
            await _harness.PostLoginAsync(email, "wrong-password-1A!");
        }

        // The Kelvin sign finds the same account, so it is refused like the plain spelling.
        Assert.Equal(HttpStatusCode.OK, (await _harness.PostLoginAsync(kelvin)).StatusCode);
    }

    [Fact]
    public async Task Failures_under_several_spellings_together_lock_the_account()
    {
        var email = await AccountAsync();
        var kelvin = KelvinSpelling(email);

        for (var client = 1; client <= 4; client++)
        {
            UseClient($"198.51.100.{client}");
            for (var attempt = 0; attempt < 5; attempt++)
            {
                await _harness.PostLoginAsync(attempt % 2 == 0 ? kelvin : email, "wrong-password-1A!");
            }
        }

        UseClient("198.51.100.9");
        Assert.Equal(HttpStatusCode.OK, (await _harness.PostLoginAsync(kelvin)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await _harness.PostLoginAsync(email)).StatusCode);
    }

    [Fact]
    public async Task An_invited_address_without_a_password_costs_one_password_check_like_any_other()
    {
        var admin = await AccountAsync();
        UseClient("198.51.100.20");
        await _harness.LoginAsync(admin);
        var invited = $"invited-{Guid.NewGuid():N}@example.com";
        Assert.Equal(HttpStatusCode.Created, (await _harness.InviteAsync(invited, ["Warehouse"])).StatusCode);
        var hasher = _harness.Factory.Services.GetRequiredService<CountingPasswordHasher>();

        var before = hasher.Verifications;
        await _harness.PostLoginAsync(invited, "wrong-password-1A!");

        Assert.Equal(1, hasher.Verifications - before);
    }

    [Fact]
    public async Task A_password_reset_ends_the_lockout()
    {
        var email = await AccountAsync();
        for (var client = 1; client <= 4; client++)
        {
            UseClient($"198.51.100.{client}");
            for (var attempt = 0; attempt < 5; attempt++)
            {
                await _harness.PostLoginAsync(email, "wrong-password-1A!");
            }
        }

        await ResetPasswordAsync(email);

        UseClient("198.51.100.9");
        Assert.Equal(HttpStatusCode.Redirect, (await _harness.PostLoginAsync(email, NewPassword)).StatusCode);
    }

    [Fact]
    public async Task A_password_reset_gives_a_refused_client_its_allowance_back()
    {
        var email = await AccountAsync();
        UseClient("198.51.100.1");
        for (var attempt = 0; attempt < 5; attempt++)
        {
            await _harness.PostLoginAsync(email, "wrong-password-1A!");
        }

        await ResetPasswordAsync(email);

        Assert.Equal(HttpStatusCode.Redirect, (await _harness.PostLoginAsync(email, NewPassword)).StatusCode);
    }

    [Fact]
    public async Task Simultaneous_sign_ins_from_many_clients_stay_within_the_account_allowance()
    {
        var email = await AccountAsync();
        var ct = TestContext.Current.CancellationToken;
        var browser = _harness.NewBrowser();
        var html = await (await browser.GetAsync("/Account/Login", ct)).Content.ReadAsStringAsync(ct);
        var token = BffHarness.HiddenValue(html, "__RequestVerificationToken");

        var responses = await Task.WhenAll(Enumerable.Range(0, 60).Select(attempt =>
        {
            var request = new HttpRequestMessage(HttpMethod.Post, "/Account/Login")
            {
                Content = new FormUrlEncodedContent(new Dictionary<string, string>
                {
                    ["Email"] = email,
                    ["Password"] = $"wrong-password-{attempt}A!",
                    ["__RequestVerificationToken"] = token,
                }),
            };
            request.Headers.Add(ClientHeader, $"203.0.113.{attempt + 1}");
            return browser.SendAsync(request, ct);
        }));

        Assert.All(responses, response => Assert.Equal(HttpStatusCode.OK, response.StatusCode));
        Assert.Equal(20, await CheckedFailuresAsync(email));

        // The account's allowance is used up, so the right password is refused too, from a client that has not tried before.
        UseClient("203.0.113.200");
        Assert.Equal(HttpStatusCode.OK, (await _harness.PostLoginAsync(email)).StatusCode);
    }

    /// <summary>Failed sign-ins whose password was checked: the trail's wrong-password rows and the one that locked the account.</summary>
    private async Task<long> CheckedFailuresAsync(string email)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var connection = new NpgsqlConnection(_harness.OwnerConnectionString);
        await connection.OpenAsync(ct);
        await using var command = new NpgsqlCommand(
            """
            SELECT count(*) FROM audit.global_entries e
            WHERE e.user_id = (SELECT id FROM identity."AspNetUsers" WHERE email = @email)
              AND (e.action = 'lockout'
                   OR (e.action = 'login_failed'
                       AND EXISTS (SELECT 1 FROM jsonb_array_elements(e.changes::jsonb) c WHERE c->>'new' = 'identity.invalid_credentials')))
            """,
            connection);
        command.Parameters.AddWithValue("email", email);
        return (long)(await command.ExecuteScalarAsync(ct))!;
    }

    /// <summary>"Forgot password" and the emailed link, in a browser of its own.</summary>
    private async Task ResetPasswordAsync(string email)
    {
        var ct = TestContext.Current.CancellationToken;
        var browser = _harness.NewBrowser();
        var forgot = await (await browser.GetAsync("/Account/ForgotPassword", ct)).Content.ReadAsStringAsync(ct);
        Assert.Equal(HttpStatusCode.OK, (await browser.PostAsync("/Account/ForgotPassword", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["Email"] = email,
            ["__RequestVerificationToken"] = BffHarness.HiddenValue(forgot, "__RequestVerificationToken"),
        }), ct)).StatusCode);

        var link = BffHarness.Link(_harness.Emails.Messages.Last(m => m.To == email && m.Subject == "Reset your ErpCore password").Text);
        var query = System.Web.HttpUtility.ParseQueryString(link.Query);
        var html = await (await browser.GetAsync(link.PathAndQuery, ct)).Content.ReadAsStringAsync(ct);
        var reset = await browser.PostAsync("/Account/ResetPassword", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["UserId"] = query["userId"]!,
            ["Code"] = query["code"]!,
            ["NewPassword"] = NewPassword,
            ["__RequestVerificationToken"] = BffHarness.HiddenValue(html, "__RequestVerificationToken"),
        }), ct);
        Assert.Contains("The password is saved", await reset.Content.ReadAsStringAsync(ct), StringComparison.Ordinal);
    }

    private static string KelvinSpelling(string email) => "\u212A" + email[1..];

    private async Task<string> AccountAsync()
    {
        var email = $"kfail-{Guid.NewGuid():N}@example.com";
        await _harness.SignUpAsync(email);
        await _harness.ConfirmAsync(email);
        return email;
    }

    private void UseClient(string address)
    {
        _harness.Client.DefaultRequestHeaders.Remove(ClientHeader);
        _harness.Client.DefaultRequestHeaders.Add(ClientHeader, address);
    }

    /// <summary>The shipped hasher, counting how many passwords it checks, so a test can see the work a sign-in spends.</summary>
    private sealed class CountingPasswordHasher : IPasswordHasher<AppUser>
    {
        private readonly PasswordHasher<AppUser> _inner = new();
        private int _verifications;

        public int Verifications => Volatile.Read(ref _verifications);

        public string HashPassword(AppUser user, string password) => _inner.HashPassword(user, password);

        public PasswordVerificationResult VerifyHashedPassword(AppUser user, string hashedPassword, string providedPassword)
        {
            Interlocked.Increment(ref _verifications);
            return _inner.VerifyHashedPassword(user, hashedPassword, providedPassword);
        }
    }

    /// <summary>The test server has no remote address; this one takes it from a test header, so each test can be many clients.</summary>
    private sealed class ClientAddressStartupFilter : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            app.Use(async (context, following) =>
            {
                if (context.Request.Headers.TryGetValue(ClientHeader, out var value) && IPAddress.TryParse(value, out var address))
                {
                    context.Connection.RemoteIpAddress = address;
                }

                await following(context);
            });
            next(app);
        };
    }
}
