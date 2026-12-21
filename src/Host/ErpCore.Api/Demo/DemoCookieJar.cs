using System.Net;

namespace ErpCore.Api.Demo;

/// <summary>
/// A cookie jar that behaves like Chrome on <c>http://localhost</c>: it accepts and returns <c>Secure</c> cookies over loopback.
/// <see cref="CookieContainer"/> refuses them, which would stop the seed at the OpenID Connect handshake, because the correlation
/// and nonce cookies are always <c>Secure</c> (see <c>BffAuthentication</c>). The host's cookie policy is not changed for this.
/// </summary>
internal sealed class DemoCookieJar : DelegatingHandler
{
    private readonly Dictionary<string, string> _cookies = new(StringComparer.Ordinal);

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (_cookies.Count > 0)
        {
            request.Headers.Remove("Cookie");
            request.Headers.TryAddWithoutValidation("Cookie", string.Join("; ", _cookies.Select(cookie => $"{cookie.Key}={cookie.Value}")));
        }

        var response = await base.SendAsync(request, cancellationToken);

        foreach (var header in response.Headers.TryGetValues("Set-Cookie", out var values) ? values : [])
        {
            // The name and the value are all that matters here: one host, one path, and no expiry inside a single seed run.
            var pair = header.Split(';', 2)[0];
            var separator = pair.IndexOf('=', StringComparison.Ordinal);
            if (separator <= 0)
            {
                continue;
            }

            var name = pair[..separator].Trim();
            var value = pair[(separator + 1)..].Trim();
            if (value.Length == 0)
            {
                // A deleted cookie: the server clears it by sending an empty one with an expiry in the past.
                _cookies.Remove(name);
            }
            else
            {
                _cookies[name] = value;
            }
        }

        return response;
    }
}
