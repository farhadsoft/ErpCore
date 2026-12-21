namespace ErpCore.IntegrationTests.Auth;

/// <summary>
/// Forwards to the test server and keeps the body of every successful token response, so a test can see the refresh token the host
/// received without touching the cookie's encrypted ticket.
/// </summary>
internal sealed class RecordingHandler(Func<HttpMessageHandler> resolve) : HttpMessageHandler
{
    private readonly List<string> _tokenResponses = [];

    private HttpMessageInvoker? _inner;

    /// <summary>Every token response the host got, oldest first.</summary>
    public IReadOnlyList<string> TokenResponses
    {
        get
        {
            lock (_tokenResponses)
            {
                return [.. _tokenResponses];
            }
        }
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        _inner ??= new HttpMessageInvoker(resolve());
        var response = await _inner.SendAsync(request, cancellationToken);

        if (response.IsSuccessStatusCode && request.RequestUri?.AbsolutePath.EndsWith("/connect/token", StringComparison.Ordinal) == true)
        {
            var body = await response.Content.ReadAsStringAsync(cancellationToken);
            lock (_tokenResponses)
            {
                _tokenResponses.Add(body);
            }

            // The caller still needs the body: hand back a buffered copy.
            response.Content = new StringContent(body, System.Text.Encoding.UTF8, "application/json");
        }

        return response;
    }
}
