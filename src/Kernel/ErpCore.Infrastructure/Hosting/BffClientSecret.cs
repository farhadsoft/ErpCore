using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;

namespace ErpCore.Infrastructure.Hosting;

/// <summary>
/// The secret of the host's own OpenID Connect client (<c>Identity:Bff:ClientSecret</c>). Required outside Development, where the
/// host must start without configuration; the Identity module seeds the client with the same value, so both sides always agree.
/// </summary>
public static class BffClientSecret
{
    public const string ConfigurationKey = "Identity:Bff:ClientSecret";

    private const string DevelopmentSecret = "development-only-bff-secret";

    /// <summary>The configured secret, the Development default in Development, otherwise <c>null</c>.</summary>
    public static string? Read(IConfiguration configuration, IHostEnvironment environment)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(environment);

        var configured = configuration[ConfigurationKey];
        return string.IsNullOrWhiteSpace(configured)
            ? environment.IsDevelopment() ? DevelopmentSecret : null
            : configured;
    }
}
