using ErpCore.ServiceDefaults;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using OpenTelemetry;
using OpenTelemetry.Metrics;

namespace ErpCore.IntegrationTests.Api;

/// <summary>
/// The dead-letter gauge lives on the "ErpCore" meter. Unless the host subscribes to that meter the gauge is never exported, so an
/// operator's alert on <c>erpcore_dead_letters</c> never fires. This builds the host's real OpenTelemetry wiring and reads
/// what an exporter would receive, with no database and no fixture.
/// </summary>
public sealed class MetricsTests
{
    [Fact]
    public void The_dead_letter_gauge_is_exported()
    {
        var exported = new List<Metric>();

        var builder = new HostApplicationBuilder();
        builder.ConfigureOpenTelemetry();
        builder.Services.AddOpenTelemetry().WithMetrics(metrics => metrics.AddInMemoryExporter(exported));

        // The static meter must exist before the provider is built, so its instruments are subscribed.
        _ = DeadLetters.Pending;

        using var host = builder.Build();
        var provider = host.Services.GetRequiredService<MeterProvider>();
        Assert.True(provider.ForceFlush());

        Assert.Contains(exported, metric => metric.Name == "erpcore_dead_letters");
    }
}
