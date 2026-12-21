using System.Net;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace ErpCore.IntegrationTests.Auth;

/// <summary>
/// The end of the absolute session lifetime asks for the password (GH #6, T78-08): the token server's own login cookie must not sign
/// the host in again once it is older than the company's lifetime, or the cap would end in a silent new session. Here the login
/// cookie runs on the test clock, so its age can pass the lifetime; elsewhere it keeps the system clock.
/// </summary>
public sealed class SessionLifetimeLoginTests(PostgresFixture postgres) : IAsyncLifetime, IClassFixture<PostgresFixture>
{
    private BffHarness _harness = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public ValueTask InitializeAsync()
    {
        _harness = new BffHarness(postgres, configureServices: services => services.PostConfigure<CookieAuthenticationOptions>(
            IdentityConstants.ApplicationScheme,
            options => options.TimeProvider = _harness.Clock));
        return _harness.InitializeAsync();
    }

    public async ValueTask DisposeAsync() => await _harness.DisposeAsync();

    [Fact]
    public async Task After_the_lifetime_ends_the_token_server_asks_for_the_password_again_instead_of_signing_in_silently()
    {
        var email = $"lifetime-relogin-{Guid.NewGuid():N}@example.com";
        await _harness.SignUpAsync(email, "Co lifetime relogin");
        await _harness.ConfirmAsync(email);
        await _harness.LoginAsync(email);
        Assert.Equal(
            HttpStatusCode.NoContent,
            (await _harness.PutJsonAsync("/api/identity/company/session-lifetime", new { hours = 1 })).StatusCode);

        // Within the lifetime the login cookie still signs the host in without the password.
        Assert.Equal(HttpStatusCode.OK, (await AuthorizeAsync()).StatusCode);

        _harness.Clock.Advance(TimeSpan.FromMinutes(61));
        Assert.Equal(HttpStatusCode.Unauthorized, (await _harness.Client.GetAsync("/bff/user", Ct)).StatusCode);

        var authorize = await AuthorizeAsync();
        Assert.Equal(HttpStatusCode.Redirect, authorize.StatusCode);
        Assert.StartsWith("/Account/Login", authorize.Headers.Location!.PathAndQuery, StringComparison.Ordinal);

        await _harness.LoginAsync(email);
        Assert.Equal(HttpStatusCode.OK, (await _harness.Client.GetAsync("/bff/user", Ct)).StatusCode);
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(_harness.OwnerConnectionString, Ct);
        await using var command = new NpgsqlCommand(
            "SELECT signed_in_at FROM identity.bff_sessions WHERE user_id = (SELECT id FROM identity.\"AspNetUsers\" WHERE email = @email)",
            owner);
        command.Parameters.AddWithValue("email", email);
        await using var reader = await command.ExecuteReaderAsync(Ct);
        Assert.True(await reader.ReadAsync(Ct), "the new sign-in stored no session");
        var signedInAt = reader.GetFieldValue<DateTimeOffset>(0);
        Assert.True(
            (signedInAt - _harness.Clock.UtcNow).Duration() < TimeSpan.FromMilliseconds(1),
            $"the new sign-in counts from {signedInAt:O}, not from now ({_harness.Clock.UtcNow:O})");
    }

    /// <summary>The host's <c>/bff/login</c>, then the token server's authorize endpoint: what the browser gets there.</summary>
    private async Task<HttpResponseMessage> AuthorizeAsync()
    {
        var login = await _harness.Client.GetAsync("/bff/login?returnUrl=%2F", Ct);
        Assert.Equal(HttpStatusCode.Redirect, login.StatusCode);
        return await _harness.Client.GetAsync(login.Headers.Location!.PathAndQuery, Ct);
    }
}
