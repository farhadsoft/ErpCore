namespace ErpCore.Api.Bff;

/// <summary>
/// Sends the host's calls to the token server (discovery, keys, token) to the app itself instead of out through the public address.
/// In a container the public name may not resolve from inside, and the round trip through the reverse proxy is needless. The
/// issuer and the Host header stay the public origin's, so tokens and the discovery document keep pointing where browsers go.
/// </summary>
internal sealed class BackchannelRewriteHandler(Uri publicOrigin, Uri backchannelBase) : DelegatingHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (request.RequestUri is { } uri && string.Equals(uri.GetLeftPart(UriPartial.Authority), publicOrigin.GetLeftPart(UriPartial.Authority), StringComparison.OrdinalIgnoreCase))
        {
            request.RequestUri = new Uri(backchannelBase, uri.PathAndQuery);

            // The token server writes the addresses in its discovery document (the key set among them) from the request's host.
            // The public host keeps them public, so the next call is rewritten here too instead of going to an https form of the
            // internal address, which the plain-http port refuses.
            request.Headers.Host = publicOrigin.Authority;
        }

        // The app sees a plain-http request from its own loopback: the forwarded scheme tells it the call is an https one, exactly
        // as the reverse proxy does for browser traffic (docs/self-hosting.md#reverse-proxy).
        request.Headers.TryAddWithoutValidation("X-Forwarded-Proto", publicOrigin.Scheme);
        return base.SendAsync(request, cancellationToken);
    }
}
