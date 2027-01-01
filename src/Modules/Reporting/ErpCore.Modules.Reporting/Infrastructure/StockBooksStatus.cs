using System.Collections.Concurrent;
using ErpCore.SharedKernel;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace ErpCore.Modules.Reporting.Infrastructure;

/// <summary>
/// What the last run of <see cref="StockBooksCheck"/> found: for <c>/health</c> how many companies have stock movements or sales that are
/// not in their journal, and none of their names; for <see cref="StockBooksComparison"/> which companies had none. Kept in memory on
/// purpose: after every start, so also after a restored backup, a company must be checked again before the short way is trusted.
/// </summary>
internal sealed class StockBooksStatus : IHealthCheck
{
    private readonly ConcurrentDictionary<TenantId, bool> _clean = new();

    private State _state = new(null, Failed: false);

    /// <summary>Whether the company's last full check was made and found nothing missing.</summary>
    public bool IsClean(TenantId company) => _clean.ContainsKey(company);

    /// <param name="company">The company just checked.</param>
    /// <param name="clean">False when something is missing or it could not be read.</param>
    public void Checked(TenantId company, bool clean)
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

    /// <param name="incomplete">How many of the companies that could be read miss something.</param>
    /// <param name="failed">Whether some could not be read.</param>
    public void Finish(long incomplete, bool failed) => Volatile.Write(ref _state, new State(incomplete, failed));

    /// <summary>Nothing could be read: the last number stays, and no company counts as checked.</summary>
    public void Fail()
    {
        _clean.Clear();
        Volatile.Write(ref _state, Volatile.Read(ref _state) with { Failed = true });
    }

    /// <summary>Reads what is known and starts nothing: <c>/health</c> is open to anybody.</summary>
    public Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        var state = Volatile.Read(ref _state);
        var data = state.Incomplete is { } incomplete ? new Dictionary<string, object> { ["count"] = incomplete } : null;
        return Task.FromResult(
            state.Incomplete > 0 ? HealthCheckResult.Degraded($"Stock movements or sales of {state.Incomplete} company(ies) are not in the journal", data: data)
            : state.Failed ? HealthCheckResult.Degraded("The last full check of the stock against the journal failed", data: data)
            : HealthCheckResult.Healthy(data: data));
    }

    /// <param name="Incomplete">Null before the first run, which is not a fault.</param>
    private sealed record State(long? Incomplete, bool Failed);
}
