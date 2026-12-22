using System.Diagnostics;
using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using ErpCore.IntegrationTests.Api;

namespace ErpCore.IntegrationTests.Logging;

/// <summary>
/// The body of a 500 in the environment the shipped container runs (Production, not Development, where the developer exception page
/// shows the exception on purpose): a problem document whose <c>traceId</c> is a W3C traceparent in the form the web app parses
/// (<c>src/Web/erpcore-web/src/auth/problem.ts</c>), carrying the request's trace id, and with no exception type, message or marker.
/// </summary>
public sealed partial class ProblemBodyTests(PostgresFixture postgres) : IAsyncLifetime, IClassFixture<PostgresFixture>
{
    private readonly LogCapture _log = new();

    private IdentityCertificates _certificates = null!;

    private ApiFactory _factory = null!;

    private HttpClient _client = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>The web app's TRACEPARENT pattern: version 00, 32 lower-case hex digits, 16, then the flags.</summary>
    [GeneratedRegex("^00-([0-9a-f]{32})-([0-9a-f]{16})-[0-9a-f]{2}$")]
    private static partial Regex Traceparent();

    public ValueTask InitializeAsync()
    {
        _certificates = new IdentityCertificates();
        _factory = RequestLogTests.Production(postgres, _certificates, _log);
        _client = _factory.CreateClient();
        return ValueTask.CompletedTask;
    }

    public async ValueTask DisposeAsync()
    {
        _client.Dispose();
        await _factory.DisposeAsync();
        _certificates.Dispose();
    }

    [Fact]
    public async Task A_500_body_is_a_problem_with_the_trace_id_the_web_parses_and_no_exception_text()
    {
        var marker = RequestLogTests.Marker("body");
        var traceId = ActivityTraceId.CreateRandom().ToHexString();

        using var request = new HttpRequestMessage(HttpMethod.Get, $"/log-test/throw/{marker}");
        request.Headers.Add("traceparent", $"00-{traceId}-{ActivitySpanId.CreateRandom().ToHexString()}-01");
        using var response = await _client.SendAsync(request, Ct);
        var text = await response.Content.ReadAsStringAsync(Ct);

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        using var body = JsonDocument.Parse(text);
        var root = body.RootElement;
        Assert.Equal(500, root.GetProperty("status").GetInt32());

        Assert.True(root.TryGetProperty("traceId", out var traceparent), $"the problem has no traceId: {text}");
        var match = Traceparent().Match(traceparent.GetString() ?? string.Empty);
        Assert.True(match.Success, $"traceId is not a traceparent the web parses: {text}");
        Assert.Equal(traceId, match.Groups[1].Value);
        Assert.DoesNotMatch("^0+$", match.Groups[2].Value);

        Assert.DoesNotContain(marker, text, StringComparison.Ordinal);
        Assert.DoesNotContain(nameof(InvalidOperationException), text, StringComparison.Ordinal);
        Assert.DoesNotContain(nameof(LogTestEndpoints), text, StringComparison.Ordinal);
        Assert.False(root.TryGetProperty("exception", out _), text);
        Assert.False(root.TryGetProperty("detail", out _), text);
    }
}
