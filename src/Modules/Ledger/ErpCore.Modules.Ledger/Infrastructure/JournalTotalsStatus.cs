using System.Collections.Concurrent;
using ErpCore.SharedKernel;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace ErpCore.Modules.Ledger.Infrastructure;

/// <summary>
/// What the last run of <see cref="JournalTotalsCheck"/> found: for <c>/health</c> how many companies have day totals that differ from
/// their journal, and none of their names; for <see cref="JournalSums"/> which companies were found equal. Kept in memory on purpose:
/// after every start, so also after a restored backup or a rebuild, a company must be compared again before a report reads its totals.
/// </summary>
internal sealed class JournalTotalsStatus : IHealthCheck
{
    private readonly ConcurrentDictionary<TenantId, bool> _clean = new();

    private State _state = new(null, Failed: false);

    /// <summary>Whether the company's last comparison was made and found no difference.</summary>
    public bool IsClean(TenantId company) => _clean.ContainsKey(company);

    /// <param name="company">The company just compared.</param>
    /// <param name="clean">False when it differs or could not be compared.</param>
    public void Compared(TenantId company, bool clean)
    {
        if (clean)
        {
            _clean[company] = true;
        }
        else
        {
            _clean.TryRemove(company, out _);
        }
    }

    /// <param name="different">How many of the companies that could be read differ.</param>
    /// <param name="failed">Whether some could not be read.</param>
    public void Finish(long different, bool failed) => Volatile.Write(ref _state, new State(different, failed));

    /// <summary>Nothing could be read: the last number stays, and no company counts as compared.</summary>
    public void Fail()
    {
        _clean.Clear();
        Volatile.Write(ref _state, Volatile.Read(ref _state) with { Failed = true });
    }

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
