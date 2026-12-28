using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace ErpCore.Modules.Ledger.Infrastructure;

/// <summary>
/// What the last run of <see cref="JournalTotalsCheck"/> found, kept in memory for <c>/health</c>: how many companies have day totals
/// that differ from their journal, and none of their names.
/// </summary>
internal sealed class JournalTotalsStatus : IHealthCheck
{
    private State _state = new(null, Failed: false);

    /// <param name="different">How many of the companies that could be read differ.</param>
    /// <param name="failed">Whether some could not be read.</param>
    public void Finish(long different, bool failed) => Volatile.Write(ref _state, new State(different, failed));

    /// <summary>Nothing could be read: the last number stays.</summary>
    public void Fail() => Volatile.Write(ref _state, Volatile.Read(ref _state) with { Failed = true });

    /// <summary>Reads what is known and starts nothing: <c>/health</c> is open to anybody.</summary>
    public Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        var state = Volatile.Read(ref _state);
        var data = state.Different is { } different ? new Dictionary<string, object> { ["count"] = different } : null;
        return Task.FromResult(
            state.Different > 0 ? HealthCheckResult.Degraded($"The day totals of {state.Different} company(ies) differ from the journal", data: data)
            : state.Failed ? HealthCheckResult.Degraded("The last comparison of the day totals with the journal failed", data: data)
            : HealthCheckResult.Healthy(data: data));
    }

    /// <param name="Different">Null before the first run, which is not a fault.</param>
    private sealed record State(long? Different, bool Failed);
}
