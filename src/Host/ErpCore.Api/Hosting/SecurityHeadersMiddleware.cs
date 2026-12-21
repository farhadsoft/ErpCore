using System.Globalization;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace ErpCore.Api.Hosting;

/// <summary>
/// The browser hardening on every response. <c>X-Content-Type-Options: nosniff</c> stops a browser from running a file as a
/// type it was not served as; <c>Content-Security-Policy: frame-ancestors 'none'</c> stops another site from framing a page of ours
/// (clickjacking). <c>Strict-Transport-Security</c> tells a browser to use HTTPS only for this host name; it is sent only where it
/// cannot lock anyone out by accident: in Production, while <c>SecurityHeaders:Hsts:Enabled</c> is on, over HTTPS the host trusts
/// (a direct TLS connection, or <c>X-Forwarded-Proto</c> from a known proxy), and never to a loopback name. Registered next to
/// <see cref="ReferrerPolicyMiddleware"/> and for the same reasons: first in the pipeline so the antiforgery 400 and the rate-limit
/// 429 carry the headers, and set when the response starts because the exception handler clears the headers before its 500.
/// </summary>
internal sealed class SecurityHeadersMiddleware(RequestDelegate next, IHostEnvironment environment, IOptions<SecurityHeadersOptions> options)
{
    public const string ContentTypeOptionsHeader = "X-Content-Type-Options";

    public const string NoSniff = "nosniff";

    public const string ContentSecurityPolicyHeader = "Content-Security-Policy";

    public const string FrameAncestorsNone = "frame-ancestors 'none'";

    public const string StrictTransportSecurityHeader = "Strict-Transport-Security";

    private readonly string? _strictTransportSecurity = environment.IsProduction() && options.Value.Hsts.Enabled
        ? "max-age=" + options.Value.Hsts.MaxAgeSeconds.ToString(CultureInfo.InvariantCulture)
        : null;

    public Task InvokeAsync(HttpContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        context.Response.OnStarting(static state =>
        {
            var (middleware, httpContext) = ((SecurityHeadersMiddleware, HttpContext))state;
            var headers = httpContext.Response.Headers;
            headers[ContentTypeOptionsHeader] = NoSniff;
            headers[ContentSecurityPolicyHeader] = FrameAncestorsNone;

            // Read when the response starts, after the forwarded-headers middleware has applied a trusted proxy's scheme.
            if (middleware._strictTransportSecurity is { } value && httpContext.Request.IsHttps && !IsLoopback(httpContext.Request.Host))
            {
                headers[StrictTransportSecurityHeader] = value;
            }

            return Task.CompletedTask;
        }, (this, context));

        return next(context);
    }

    private static bool IsLoopback(HostString host) =>
        string.Equals(host.Host, "localhost", StringComparison.OrdinalIgnoreCase)
        || host.Host == "127.0.0.1"
        || host.Host == "[::1]"
        || host.Host == "::1";
}

/// <summary>The <c>SecurityHeaders</c> settings; see <see cref="SecurityHeadersMiddleware"/> and docs/self-hosting.md.</summary>
internal sealed class SecurityHeadersOptions
{
    public const string Section = "SecurityHeaders";

    public SecurityHeadersHstsOptions Hsts { get; set; } = new();
}

/// <summary>The <c>SecurityHeaders:Hsts</c> settings.</summary>
internal sealed class SecurityHeadersHstsOptions
{
    /// <summary>Whether Production sends <c>Strict-Transport-Security</c> at all.</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>How long, in seconds, a browser keeps the HTTPS-only rule; 0 tells it to forget the rule.</summary>
    public long MaxAgeSeconds { get; set; } = 31_536_000;
}

internal static class HostSecurityHeaders
{
    /// <summary>Binds <c>SecurityHeaders</c> and refuses to start on a negative <c>MaxAgeSeconds</c>.</summary>
    public static IServiceCollection AddHostSecurityHeaders(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        services.AddOptions<SecurityHeadersOptions>()
            .Bind(configuration.GetSection(SecurityHeadersOptions.Section))
            .Validate(
                options => options.Hsts.MaxAgeSeconds >= 0,
                "SecurityHeaders:Hsts:MaxAgeSeconds must be 0 or more (0 tells browsers to forget the HTTPS-only rule).")
            .ValidateOnStart();
        return services;
    }
}
