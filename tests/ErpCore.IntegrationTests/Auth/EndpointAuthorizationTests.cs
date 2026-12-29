using ErpCore.IntegrationTests.Api;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace ErpCore.IntegrationTests.Auth;

/// <summary>
/// Rule: no endpoint is anonymous unless it is on the list below (health, the token server's own endpoints, the login entry point,
/// the account pages, the SPA fallback). A new endpoint without <c>RequireAuthorization</c>/<c>RequirePermission</c> fails here.
/// </summary>
public sealed class EndpointAuthorizationTests(PostgresFixture postgres) : IAsyncLifetime, IClassFixture<PostgresFixture>
{
    private ApiFactory _factory = null!;

    /// <summary>The only endpoints allowed to answer without authentication, by their route pattern.</summary>
    private static readonly string[] Open = [
        "/health",
        "/alive",
        "/connect/authorize",
        "/connect/token",
        "/connect/endsession",
        "/connect/revoke",
        "/bff/login",
        "/Account/Login",
        // A worker's own first password, before any session: open, but it changes nothing without the sign-in page's ticket.
        "/Account/OwnPassword",
        "/Account/SignUp",
        "/Account/ConfirmEmail",
        "/Account/ForgotPassword",
        "/Account/ResetPassword",
        "/Account/ResendConfirmation",
        "/Account/AcceptInvitation",
        // The OpenID Connect handler's own remote-sign-out callback (SignedOutCallbackPath): it is the hop home from the token
        // server's end-session endpoint, so it must answer before any session exists. There is no /bff/... variant.
        "/signout-callback-oidc",
        "/api/{**path}",
        "/{*path:nonfile}",

        // The build id the SPA compares against its own bundle: anonymous, names a build and nothing else.
        "/api/build",

        // The API schema is open in Development and needs a token everywhere else (Production is asserted in HostTests).
        "/openapi/{documentName}.json",
    ];

    public ValueTask InitializeAsync()
    {
        _factory = new ApiFactory(postgres, ApiFactory.EmptyPluginsDirectory());
        return ValueTask.CompletedTask;
    }

    public async ValueTask DisposeAsync() => await _factory.DisposeAsync();

    [Fact]
    public void Every_endpoint_requires_authorization_unless_it_is_on_the_open_list()
    {
        _ = _factory.Services;
        var endpoints = _factory.Services.GetRequiredService<EndpointDataSource>().Endpoints;

        var anonymous = new List<string>();
        var scanned = 0;
        foreach (var endpoint in endpoints.OfType<RouteEndpoint>())
        {
            var pattern = "/" + endpoint.RoutePattern.RawText?.TrimStart('/');
            if (endpoint.Metadata.GetMetadata<IAllowAnonymous>() is not null)
            {
                Assert.Contains(pattern, Open);
            }

            var authorized = endpoint.Metadata.GetMetadata<IAuthorizeData>() is not null
                || endpoint.Metadata.GetMetadata<AuthorizationPolicy>() is not null;
            scanned++;
            if (!authorized && endpoint.Metadata.GetMetadata<IAllowAnonymous>() is null)
            {
                anonymous.Add(pattern);
            }
        }

        Assert.True(scanned > 10, $"the scan found only {scanned} endpoints");
        Assert.Empty(anonymous.Except(Open, StringComparer.Ordinal));
    }
}
