using System.Net;
using ErpCore.Infrastructure.Authorization;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.Extensions.DependencyInjection;

namespace ErpCore.IntegrationTests.Auth;

/// <summary>Signing out ends the session here whatever the token server does with the revocation (GH #1731).</summary>
public sealed class SignOutRevocationTests(PostgresFixture postgres) : IAsyncLifetime, IClassFixture<PostgresFixture>
{
    private BffHarness _harness = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public ValueTask InitializeAsync()
    {
        _harness = new BffHarness(postgres, configureServices: services => services.PostConfigure<OpenIdConnectOptions>(
            AuthSchemes.BffOidc,
            options => options.Backchannel = new HttpClient(new NoRevocation(options.BackchannelHttpHandler!))));
        return _harness.InitializeAsync();
    }

    public async ValueTask DisposeAsync() => await _harness.DisposeAsync();

    [Fact]
    public async Task A_revocation_call_that_fails_does_not_keep_the_person_signed_in()
    {
        const string Email = "sign-out-revocation@acme.test";
        await _harness.SignUpAsync(Email);
        await _harness.ConfirmAsync(Email);
        using var login = await _harness.LoginAsync(Email);
        using var before = await _harness.Client.GetAsync(new Uri("/bff/user", UriKind.Relative), Ct);
        Assert.Equal(HttpStatusCode.OK, before.StatusCode);

        using var logout = await _harness.PostJsonAsync("/bff/logout", new { });

        Assert.True((int) logout.StatusCode < 400, $"the sign-out answered {(int) logout.StatusCode}");
        using var after = await _harness.Client.GetAsync(new Uri("/bff/user", UriKind.Relative), Ct);
        Assert.Equal(HttpStatusCode.Unauthorized, after.StatusCode);
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(_harness.OwnerConnectionString, Ct);
        Assert.Equal(0, await TestDatabase.CountAsync(owner, "SELECT count(*) FROM identity.bff_sessions", Ct));
    }

    /// <summary>The backchannel as it is, except that the revocation call finds nobody there.</summary>
    private sealed class NoRevocation(HttpMessageHandler inner) : DelegatingHandler(inner)
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            request.RequestUri!.AbsolutePath.Contains("revo", StringComparison.OrdinalIgnoreCase)
                ? throw new HttpRequestException("The token server is not there.")
                : base.SendAsync(request, cancellationToken);
    }
}
