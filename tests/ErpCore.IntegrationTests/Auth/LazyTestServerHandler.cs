namespace ErpCore.IntegrationTests.Auth;

/// <summary>
/// Sends the host's backchannel calls (discovery, keys, token) into the test server itself. The handler is resolved lazily, because
/// the factory's server only exists once the host has started, which happens during the first request.
/// </summary>
internal sealed class LazyTestServerHandler(Func<HttpMessageHandler> resolve) : HttpMessageHandler
{
    private HttpMessageInvoker? _inner;

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
        (_inner ??= new HttpMessageInvoker(resolve())).SendAsync(request, cancellationToken);
}
