using System.Diagnostics.Metrics;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace ErpCore.ServiceDefaults;

/// <summary>
/// How many messages the instance has parked in Wolverine's dead-letter queue. A parked message is the designed end of a delivery that
/// cannot succeed by retrying (a bug or a broken mapping), so it belongs to the operator rather than to the request that caused it:
/// the readiness check degrades while the count is above zero and the gauge carries the number to the metrics pipeline.
/// </summary>
public static class DeadLetters
{
    private static readonly Meter Meter = new("ErpCore", "1.0");

    private static long _count = -1;

    /// <summary>Zero or more parked messages; -1 until the first probe ran, which is not a fault.</summary>
    public static ObservableGauge<long> Pending { get; } = Meter.CreateObservableGauge(
        "erpcore_dead_letters",
        () => _count,
        unit: "{messages}",
        description: "Messages parked in the dead-letter queue of this instance; the queue is the last resort before an operator.");

    /// <summary>The readiness check's finding: no parked message is healthy, parked ones are a degraded instance.</summary>
    public static HealthCheckResult Report(long count)
    {
        _count = count;
        var data = new Dictionary<string, object> { ["count"] = count };
        return count == 0
            ? HealthCheckResult.Healthy(data: data)
            : HealthCheckResult.Degraded($"{count} message(s) are parked in wolverine.wolverine_dead_letters", data: data);
    }
}
