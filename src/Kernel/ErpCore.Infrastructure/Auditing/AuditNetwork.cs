using ErpCore.Infrastructure.RateLimiting;
using Microsoft.AspNetCore.Http;

namespace ErpCore.Infrastructure.Auditing;

/// <summary>
/// The network fields every security event carries: the client address and the user agent, stored raw under the fixed names
/// <c>ip</c> and <c>userAgent</c>. They are personal data: the retention function blanks them to <c>[erased]</c> after the cutoff
/// A request with no address or no agent (a backchannel call, a service without an HTTP context) writes <c>unknown</c>.
/// The agent is whatever the client sends, so it is cut to <see cref="MaxUserAgentLength"/> characters: one request cannot write
/// kilobytes into the trail.
/// </summary>
public static class AuditNetwork
{
    public const string Unknown = "unknown";

    public const int MaxUserAgentLength = 256;

    public static IReadOnlyList<AuditFieldChange> Fields(HttpContext? context)
    {
        var ip = context is null ? Unknown : AuthRateLimits.ClientIp(context);
        var userAgent = context?.Request.Headers.UserAgent.ToString();
        return
        [
            new AuditFieldChange("ip", null, ip),
            new AuditFieldChange("userAgent", null, string.IsNullOrEmpty(userAgent) ? Unknown : Truncate(userAgent)),
        ];
    }

    private static string Truncate(string value) => value.Length <= MaxUserAgentLength ? value : value[..MaxUserAgentLength];
}
