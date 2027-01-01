using System.Collections.Concurrent;
using System.Diagnostics.Metrics;
using ErpCore.SharedKernel;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace ErpCore.Modules.Ledger.Infrastructure;

/// <summary>
/// What the last runs of <see cref="UnpostedCheck"/> found, kept in memory for <c>/health</c> and the gauge. The number is over all
/// companies of the installation and names none of them.
/// </summary>
internal sealed class UnpostedStatus(IClock clock) : IHealthCheck
{
    /// <summary>Without a finished run for this long the number is no longer trusted.</summary>
    internal static readonly TimeSpan Stale = TimeSpan.FromMinutes(5);

    private static readonly Meter Meter = new("ErpCore", "1.0");

    private static long _gauge = -1;

    /// <summary>Only what the last run proved: a company it could not read is not in here.</summary>
    private readonly ConcurrentDictionary<TenantId, DateTimeOffset> _booked = new();

    private State _state = new(null, clock.UtcNow, Failed: false);

    /// <summary>Documents without a journal entry; -1 until the first run finished, which is not a fault.</summary>
    public static ObservableGauge<long> Unposted { get; } = Meter.CreateObservableGauge(
        "erpcore_unposted_documents",
        () => Volatile.Read(ref _gauge),
        unit: "{documents}",
        description: "Posted documents of this installation without a journal entry after 15 minutes, refused ones included.");

    /// <summary>Everything the company recorded before this moment is in the journal; null while that is not known.</summary>
    public DateTimeOffset? BookedBefore(TenantId company) => _booked.TryGetValue(company, out var before) ? before : null;

    /// <param name="company">The company just read.</param>
    /// <param name="before">Null when it could not be read.</param>
    public void Booked(TenantId company, DateTimeOffset? before)
    {
        if (before is { } moment)
        {
            _booked[company] = moment;
        }
        else
        {
            _booked.TryRemove(company, out _);
        }
    }

    public void Finish(long total, DateTimeOffset at)
    {
        Volatile.Write(ref _state, new State(total, at, Failed: false));
        Volatile.Write(ref _gauge, total);
    }

    /// <summary>A run that could not read everything says so and keeps the last number; the next complete one clears it.</summary>
    public void Fail() => Volatile.Write(ref _state, Volatile.Read(ref _state) with { Failed = true });

    /// <summary>Reads what is known and starts nothing: <c>/health</c> is open to anybody.</summary>
    public Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        var state = Volatile.Read(ref _state);
        var data = state.Total is { } total ? new Dictionary<string, object> { ["count"] = total } : null;
        return Task.FromResult(
            state.Failed ? HealthCheckResult.Degraded("The last check for documents without a journal entry failed", data: data)
            : clock.UtcNow - state.Since > Stale ? HealthCheckResult.Degraded("No check for documents without a journal entry finished lately", data: data)
            : state.Total > 0 ? HealthCheckResult.Degraded($"{state.Total} posted document(s) have no journal entry", data: data)
            : HealthCheckResult.Healthy(data: data));
    }

    /// <param name="Total">What the last complete run counted; null before the first.</param>
    /// <param name="Since">When that run finished, or when the app started.</param>
    /// <param name="Failed">A later run failed.</param>
    private sealed record State(long? Total, DateTimeOffset Since, bool Failed);
}
