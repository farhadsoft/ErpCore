using System.Net;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace ErpCore.Api.Hosting;

/// <summary>
/// Trusts <c>X-Forwarded-For</c> and <c>X-Forwarded-Proto</c> from the proxies named by <c>ForwardedHeaders:KnownProxies</c>
/// (addresses) and <c>ForwardedHeaders:KnownNetworks</c> (CIDR). ASP.NET Core already trusts the loopback, which the host's own
/// backchannel needs. Without a configured proxy the headers are ignored, so a client cannot claim another address and dodge the
/// rate limits, or claim https.
/// </summary>
internal static class HostProxyHeaders
{
    public static IServiceCollection AddHostProxyHeaders(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        var proxies = configuration.GetSection("ForwardedHeaders:KnownProxies").Get<string[]>() ?? [];
        var networks = configuration.GetSection("ForwardedHeaders:KnownNetworks").Get<string[]>() ?? [];

        return services.Configure<ForwardedHeadersOptions>(options =>
        {
            options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
            foreach (var proxy in proxies.Where(value => !string.IsNullOrWhiteSpace(value)))
            {
                if (!IPAddress.TryParse(proxy.Trim(), out var address))
                {
                    throw new InvalidOperationException($"ForwardedHeaders:KnownProxies contains '{proxy}', which is not an IP address.");
                }

                options.KnownProxies.Add(address);
            }

            foreach (var network in networks.Where(value => !string.IsNullOrWhiteSpace(value)))
            {
                if (!System.Net.IPNetwork.TryParse(network.Trim(), out var parsed))
                {
                    throw new InvalidOperationException($"ForwardedHeaders:KnownNetworks contains '{network}', which is not a CIDR network.");
                }

                options.KnownIPNetworks.Add(parsed);
            }
        });
    }
}
