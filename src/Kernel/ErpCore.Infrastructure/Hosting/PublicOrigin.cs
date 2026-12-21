using Microsoft.Extensions.Configuration;

namespace ErpCore.Infrastructure.Hosting;

/// <summary>
/// The origin browsers reach the app on, <c>Identity:PublicOrigin</c> (for example <c>https://erp.example.com</c>). It is the token
/// issuer, the base of every redirect and email link, and never taken from a request header: a forged <c>Host</c> must not be able
/// to point a confirmation link at another site.
/// </summary>
public static class PublicOrigin
{
    public const string ConfigurationKey = "Identity:PublicOrigin";

    private const string Default = "http://localhost:8080";

    public static Uri Get(IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        var configured = configuration[ConfigurationKey];
        var value = string.IsNullOrWhiteSpace(configured) ? Default : configured.Trim();
        if (!Uri.TryCreate(value, UriKind.Absolute, out var origin)
            || (origin.Scheme != Uri.UriSchemeHttp && origin.Scheme != Uri.UriSchemeHttps)
            || origin.AbsolutePath != "/"
            || origin.Query.Length > 0
            || origin.Fragment.Length > 0
            || origin.UserInfo.Length > 0)
        {
            throw new InvalidOperationException($"{ConfigurationKey} must be an origin such as https://erp.example.com: scheme, host and optional port, no path.");
        }

        return origin;
    }
}
