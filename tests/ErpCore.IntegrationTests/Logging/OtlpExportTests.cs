using System.Diagnostics;
using System.Net;
using ErpCore.IntegrationTests.Api;

namespace ErpCore.IntegrationTests.Logging;

/// <summary>
/// What leaves the server when an OTLP endpoint is set: a production host exports to a stand-in collector, the requests carry a marker
/// in every place a client or a failure can put text (a path of a 404 and of a <c>{code}</c> route, the query string and its key, the
/// user agent, <c>tracestate</c>, <c>baggage</c>, an exception's message, a parser's input, a failed outbound call to a host named after
/// the marker), and the raw bytes of every traces, logs and metrics body are searched for them once the host has flushed on shutdown.
/// The controls show that spans and log records did arrive, so an empty search means something.
/// </summary>
public sealed class OtlpExportTests(PostgresFixture postgres) : IClassFixture<PostgresFixture>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task No_marker_a_client_or_a_failure_chose_reaches_the_collector()
    {
        await using var receiver = await OtlpReceiver.StartAsync();
        var log = new LogCapture();
        var markers = new Dictionary<string, string>
        {
            ["path"] = RequestLogTests.Marker("path"),
            ["code"] = RequestLogTests.Marker("code"),
            ["queryKey"] = RequestLogTests.Marker("qkey"),
            ["queryValue"] = RequestLogTests.Marker("qval"),
            ["userAgent"] = RequestLogTests.Marker("agent"),
            ["tracestate"] = RequestLogTests.Marker("state"),
            ["baggage"] = RequestLogTests.Marker("bag"),
            ["exception"] = RequestLogTests.Marker("throw"),
            ["parser"] = RequestLogTests.Marker("parse"),
            ["outbound"] = RequestLogTests.Marker("host"),
        };

        using (var certificates = new IdentityCertificates())
        {
            await using var factory = RequestLogTests.Production(postgres, certificates, log, receiver.Settings);
            using var client = factory.CreateClient();
            client.DefaultRequestHeaders.UserAgent.ParseAdd(markers["userAgent"]);

            async Task<HttpStatusCode> SendAsync(string path)
            {
                using var request = new HttpRequestMessage(HttpMethod.Get, path);
                request.Headers.Add("traceparent", $"00-{ActivityTraceId.CreateRandom().ToHexString()}-{ActivitySpanId.CreateRandom().ToHexString()}-01");
                request.Headers.Add("tracestate", $"erp={markers["tracestate"]}");
                request.Headers.Add("baggage", $"key={markers["baggage"]}");
                return (await client.SendAsync(request, Ct)).StatusCode;
            }

            Assert.Equal(HttpStatusCode.NotFound, await SendAsync($"/api/nothing/{markers["path"]}"));
            Assert.Equal(
                HttpStatusCode.Unauthorized,
                await SendAsync($"/api/ledger/accounts/{markers["code"]}/entries?{markers["queryKey"]}={markers["queryValue"]}"));
            Assert.Equal(HttpStatusCode.InternalServerError, await SendAsync($"/log-test/throw/{markers["exception"]}"));
            Assert.Equal(HttpStatusCode.InternalServerError, await SendAsync($"/log-test/parse/{markers["parser"]}"));
            Assert.Equal(HttpStatusCode.BadGateway, await SendAsync($"/log-test/outbound/{markers["outbound"]}"));

            // The health check queries the database, so the driver's spans exist too.
            await SendAsync("/health");

            OtlpReceiver.Flush(factory.Services);
        }

        // The controls: spans and log records arrived, with the route template and the exception's type.
        Assert.NotEqual(0, receiver.Count("traces"));
        Assert.NotEqual(0, receiver.Count("logs"));
        Assert.Contains("/api/ledger/accounts/{code}/entries", receiver.Raw("traces"), StringComparison.Ordinal);
        Assert.Contains(typeof(InvalidOperationException).FullName!, receiver.Raw("logs"), StringComparison.Ordinal);

        var exported = receiver.Raw("traces") + receiver.Raw("logs");
        Assert.All(markers, marker => Assert.False(
            exported.Contains(marker.Value, StringComparison.Ordinal),
            $"The {marker.Key} marker reached the collector's traces or logs."));

        // Metrics carry the route template and never a path; an outbound call's host is a metric label by design (the hosts the server
        // calls are the operator's settings, never a client's text), so the marker host is the one marker that may show there.
        var metrics = receiver.Raw("metrics");
        Assert.All(markers.Where(marker => marker.Key != "outbound"), marker => Assert.False(
            metrics.Contains(marker.Value, StringComparison.Ordinal),
            $"The {marker.Key} marker reached the collector's metrics."));

        // The database driver's and the HTTP client's spans are not exported at all.
        Assert.DoesNotContain("Npgsql", receiver.Raw("traces"), StringComparison.Ordinal);
        Assert.DoesNotContain("System.Net.Http", receiver.Raw("traces"), StringComparison.Ordinal);
    }
}
