namespace ErpCore.Modules.Ai.Infrastructure;

/// <summary>
/// The one <see cref="HttpClient"/> of the <c>openai-compatible</c> provider (Design 8). It is built here and not by the
/// host's client factory, which adds the standard resilience handler to every client: its short attempt timeouts would cut a long
/// completion, and a retry would bill the call twice. It has no logging handler either, so no header or body is ever logged. The
/// provider sets one attempt and the <see cref="Timeout"/> on the SDK pipeline.
/// </summary>
internal sealed class OpenAiCompatibleTransport : IDisposable
{
    /// <summary>How long one model call may take, end to end.</summary>
    public static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(60);

    public OpenAiCompatibleTransport()
        : this(CreateHandler(), DefaultTimeout)
    {
    }

    /// <summary>
    /// The network handler: no redirects, so a provider (or anyone between) cannot have the key and the prompt re-sent to another host.
    /// </summary>
    internal static SocketsHttpHandler CreateHandler() =>
        new() { PooledConnectionLifetime = TimeSpan.FromMinutes(2), AllowAutoRedirect = false };

    /// <summary>For tests: a canned handler instead of the network, and optionally a shorter timeout.</summary>
    internal OpenAiCompatibleTransport(HttpMessageHandler handler, TimeSpan timeout)
    {
        // The SDK pipeline enforces the timeout; the client's own would only race it.
        Client = new HttpClient(handler, disposeHandler: true) { Timeout = System.Threading.Timeout.InfiniteTimeSpan };
        Timeout = timeout;
    }

    public HttpClient Client { get; }

    public TimeSpan Timeout { get; }

    public void Dispose() => Client.Dispose();
}
