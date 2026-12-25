using ErpCore.Modules.Ledger.Infrastructure;
using ErpCore.ServiceDefaults;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using OpenTelemetry;
using OpenTelemetry.Metrics;

namespace ErpCore.IntegrationTests.Api;

/// <summary>
/// The dead-letter gauge lives on the "ErpCore" meter. Unless the host subscribes to that meter the gauge is never exported, so an
/// operator's alert on <c>erpcore_dead_letters</c> never fires. This builds the host's real OpenTelemetry wiring and reads
/// what an exporter would receive, with no database and no fixture. The gauge of documents without a journal entry lives there too.
/// </summary>
public sealed class MetricsTests
{
    [Fact]
    public void The_gauges_an_operator_alerts_on_are_exported()
    {
        var exported = new List<Metric>();

        var builder = new HostApplicationBuilder();
        builder.ConfigureOpenTelemetry();
        builder.Services.AddOpenTelemetry().WithMetrics(metrics => metrics.AddInMemoryExporter(exported));

        // The static meter must exist before the provider is built, so its instruments are subscribed.
        _ = DeadLetters.Pending;
        _ = UnpostedStatus.Unposted;

        using var host = builder.Build();
        var provider = host.Services.GetRequiredService<MeterProvider>();
        Assert.True(provider.ForceFlush());

        Assert.Contains(exported, metric => metric.Name == "erpcore_dead_letters");
        Assert.Contains(exported, metric => metric.Name == "erpcore_unposted_documents");
    }
}
