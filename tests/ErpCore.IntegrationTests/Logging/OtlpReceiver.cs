using System.Collections.Concurrent;
using System.Net;
using System.Text;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using OpenTelemetry;
using OpenTelemetry.Logs;
using OpenTelemetry.Metrics;
using OpenTelemetry.Trace;

namespace ErpCore.IntegrationTests.Logging;

/// <summary>
/// A stand-in OTLP collector on a loopback port (http/protobuf): it keeps every request body as it arrived, per signal
/// (<c>traces</c>, <c>logs</c>, <c>metrics</c>), so a test searches the raw bytes a real collector would have received. Protobuf writes a
/// string as its UTF-8 bytes, so a marker that left the host in any field is found by a plain byte search.
/// </summary>
internal sealed class OtlpReceiver : IAsyncDisposable
{
    private readonly ConcurrentQueue<(string Signal, byte[] Body)> _bodies = new();

    private WebApplication _app = null!;

    /// <summary>The base address for <c>OTEL_EXPORTER_OTLP_ENDPOINT</c>.</summary>
    public string Endpoint { get; private set; } = string.Empty;

    /// <summary>The host settings that point the exporters at this receiver.</summary>
    public Dictionary<string, string?> Settings => new(StringComparer.Ordinal)
    {
        ["OTEL_EXPORTER_OTLP_ENDPOINT"] = Endpoint,
        ["OTEL_EXPORTER_OTLP_PROTOCOL"] = "http/protobuf",
    };

    /// <summary>
    /// Exports what the host's providers still hold, before the host is disposed: the export at shutdown races the disposal of the
    /// exporters' HTTP clients, so a test that relied on it would read an empty signal now and then.
    /// </summary>
    public static void Flush(IServiceProvider services)
    {
        Assert.True(services.GetRequiredService<TracerProvider>().ForceFlush(10_000), "The traces were not flushed.");
        Assert.True(services.GetRequiredService<LoggerProvider>().ForceFlush(10_000), "The logs were not flushed.");
        Assert.True(services.GetRequiredService<MeterProvider>().ForceFlush(10_000), "The metrics were not flushed.");
    }

    public static async Task<OtlpReceiver> StartAsync()
    {
        var receiver = new OtlpReceiver();
        var builder = WebApplication.CreateSlimBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.ConfigureKestrel(options => options.Listen(IPAddress.Loopback, 0));
        var app = builder.Build();
        app.MapPost("/v1/{signal}", async (string signal, HttpRequest request) =>
        {
            using var body = new MemoryStream();
            await request.Body.CopyToAsync(body);
            receiver._bodies.Enqueue((signal, body.ToArray()));
            return Results.Ok();
        });
        await app.StartAsync();
        receiver._app = app;
        receiver.Endpoint = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
        return receiver;
    }

    /// <summary>How many bodies arrived for a signal.</summary>
    public int Count(string signal) => _bodies.Count(body => body.Signal == signal);

    /// <summary>Every body of a signal as one text, for a byte search (Latin-1 keeps every byte as one character).</summary>
    public string Raw(string signal) =>
        string.Concat(_bodies.Where(body => body.Signal == signal).Select(body => Encoding.Latin1.GetString(body.Body)));

    /// <summary>Every body of every signal.</summary>
    public string Raw() => string.Concat(_bodies.Select(body => Encoding.Latin1.GetString(body.Body)));

    public async ValueTask DisposeAsync()
    {
        await _app.StopAsync();
        await _app.DisposeAsync();
    }
}
