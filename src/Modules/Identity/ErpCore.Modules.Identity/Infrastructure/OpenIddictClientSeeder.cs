using ErpCore.Infrastructure.Hosting;
using ErpCore.Modules.Identity.Contracts;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using OpenIddict.Abstractions;
using static OpenIddict.Abstractions.OpenIddictConstants;

namespace ErpCore.Modules.Identity.Infrastructure;

/// <summary>
/// Creates or updates the host's own client (<see cref="BffClient"/>) from configuration on every start, so a changed secret or
/// origin takes effect without a manual step. A confidential client needs the secret hash stored by OpenIddict, which is why the
/// client is seeded here rather than described in a migration.
/// </summary>
internal sealed partial class OpenIddictClientSeeder(
    IServiceScopeFactory scopes,
    IConfiguration configuration,
    IHostEnvironment environment,
    ILogger<OpenIddictClientSeeder> logger) : IHostedService
{
    /// <summary>The Vite dev server, which proxies the host's pages and the token server (src/Web/erpcore-web/vite.config.ts).</summary>
    private const string ViteOrigin = "http://localhost:5173";

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        var secret = BffClientSecret.Read(configuration, environment)
            ?? throw new InvalidOperationException($"{BffClientSecret.ConfigurationKey} is required outside Development.");

        // The application manager is scoped (it owns a DbContext), so the seeder opens a scope of its own.
        await using var scope = scopes.CreateAsyncScope();
        var applications = scope.ServiceProvider.GetRequiredService<IOpenIddictApplicationManager>();
        var descriptor = Descriptor(secret);

        var application = await applications.FindByClientIdAsync(BffClient.ClientId, cancellationToken);
        if (application is null)
        {
            await applications.CreateAsync(descriptor, cancellationToken);
        }
        else
        {
            await applications.UpdateAsync(application, descriptor, cancellationToken);
        }

        LogSeeded(logger, BffClient.ClientId);
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    private OpenIddictApplicationDescriptor Descriptor(string secret)
    {
        var descriptor = new OpenIddictApplicationDescriptor
        {
            ClientId = BffClient.ClientId,
            ClientSecret = secret,
            ClientType = ClientTypes.Confidential,
            // The host is the only client of its own server: there is nobody to ask for consent.
            ConsentType = ConsentTypes.Implicit,
            DisplayName = "ErpCore host (backend for frontend)",
        };

        foreach (var origin in Origins())
        {
            descriptor.RedirectUris.Add(new Uri(origin, BffClient.SignInPath));
            descriptor.PostLogoutRedirectUris.Add(new Uri(origin, BffClient.SignOutPath));
        }

        descriptor.Permissions.Add(Permissions.Endpoints.Authorization);
        descriptor.Permissions.Add(Permissions.Endpoints.Token);
        descriptor.Permissions.Add(Permissions.Endpoints.EndSession);
        // The host revokes the session's refresh token when the user logs out.
        descriptor.Permissions.Add(Permissions.Endpoints.Revocation);
        descriptor.Permissions.Add(Permissions.GrantTypes.AuthorizationCode);
        descriptor.Permissions.Add(Permissions.GrantTypes.RefreshToken);
        descriptor.Permissions.Add(Permissions.ResponseTypes.Code);
        descriptor.Permissions.Add(Permissions.Prefixes.Scope + Scopes.Email);
        descriptor.Permissions.Add(Permissions.Prefixes.Scope + Scopes.Profile);
        descriptor.Permissions.Add(Permissions.Prefixes.Scope + Scopes.OfflineAccess);
        descriptor.Requirements.Add(Requirements.Features.ProofKeyForCodeExchange);

        return descriptor;
    }

    private List<Uri> Origins() =>
        environment.IsDevelopment()
            ? [PublicOrigin.Get(configuration), new Uri(ViteOrigin)]
            : [PublicOrigin.Get(configuration)];

    [LoggerMessage(Level = LogLevel.Information, Message = "OpenID Connect client {ClientId} seeded")]
    private static partial void LogSeeded(ILogger logger, string clientId);
}
