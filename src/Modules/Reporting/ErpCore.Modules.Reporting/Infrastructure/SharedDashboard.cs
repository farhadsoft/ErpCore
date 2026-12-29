using System.Collections.Concurrent;
using ErpCore.Infrastructure.HeavyReads;
using ErpCore.Infrastructure.Tenancy;
using ErpCore.Modules.Reporting.Application;
using ErpCore.SharedKernel;
using Microsoft.Extensions.DependencyInjection;

namespace ErpCore.Modules.Reporting.Infrastructure;

/// <summary>
/// The home page's figures, worked out once for everybody who asks for the same ones at the same moment. The same means the same
/// company and an equal <see cref="DashboardQuery"/>, which holds the date and every right that changes a figure: whoever adds a figure
/// under another right adds that right there. Nothing is kept once a calculation ends. One calculation runs at a time, and one company
/// has at most one in that line, so it cannot hold up another company for longer than one calculation of its own. A company has at most
/// <see cref="MostOfOneCompany"/> calculations running or waiting: a further date or set of rights is refused as busy, while joining
/// one of them never is.
/// </summary>
internal sealed class SharedDashboard(IServiceScopeFactory scopes) : ISharedDashboard, IDisposable
{
    public const int MostOfOneCompany = 8;

    private readonly Lock _lock = new();
    private readonly Dictionary<(TenantId Company, DashboardQuery Query), Calculation> _running = [];
    private readonly ConcurrentDictionary<TenantId, SemaphoreSlim> _companies = new();
    private readonly SemaphoreSlim _line = new(1, 1);

    public async Task<Result<DashboardView>> GetAsync(TenantId company, DashboardQuery query, CancellationToken cancellationToken)
    {
        var key = (company, query);
        Calculation calculation;
        lock (_lock)
        {
            if (!_running.TryGetValue(key, out calculation!))
            {
                // Before anybody is counted as a reader: who is refused has nothing to leave.
                if (_running.Keys.Count(running => running.Company == company) >= MostOfOneCompany)
                {
                    return Result.Failure<DashboardView>(new Error(
                        HeavyReadMiddleware.Busy,
                        "The home page is being worked out for too many dates at once. Try again in a moment."));
                }

                calculation = new Calculation();
                _running.Add(key, calculation);
                var started = calculation;

                // Without the first reader's request around it: the figures belong to the company and the rights in the key, and the
                // request may be over before they are ready.
                using (ExecutionContext.SuppressFlow())
                {
                    calculation.Answer = Task.Run(() => RunAsync(key, started), CancellationToken.None);
                }
            }

            calculation.Readers++;
        }

        try
        {
            return await calculation.Answer.WaitAsync(cancellationToken);
        }
        finally
        {
            Leave(key, calculation);
        }
    }

    public void Dispose()
    {
        _line.Dispose();
        foreach (var company in _companies.Values)
        {
            company.Dispose();
        }
    }

    private void Leave((TenantId Company, DashboardQuery Query) key, Calculation calculation)
    {
        lock (_lock)
        {
            if (--calculation.Readers > 0)
            {
                return;
            }

            // In the same step as the count, so that nobody joins a calculation that is being stopped.
            Forget(key, calculation);
        }

        calculation.Stop.Cancel();
    }

    private async Task<Result<DashboardView>> RunAsync((TenantId Company, DashboardQuery Query) key, Calculation calculation)
    {
        var stop = calculation.Stop.Token;
        try
        {
            using var ofCompany = await EnterAsync(_companies.GetOrAdd(key.Company, _ => new SemaphoreSlim(1, 1)), stop);
            using var turn = await EnterAsync(_line, stop);
            await using var scope = scopes.CreateAsyncScope();
            // Before anything opens a connection, which publishes the company to row-level security.
            scope.ServiceProvider.GetRequiredService<TenantContext>().Current = key.Company;
            return await scope.ServiceProvider.GetRequiredService<IReportService>().DashboardAsync(key.Query, stop);
        }
        finally
        {
            lock (_lock)
            {
                Forget(key, calculation);
            }
        }
    }

    /// <summary>Whoever asks from now on starts a new calculation. Under the lock.</summary>
    private void Forget((TenantId Company, DashboardQuery Query) key, Calculation calculation)
    {
        if (_running.GetValueOrDefault(key) == calculation)
        {
            _running.Remove(key);
        }
    }

    private static async Task<IDisposable> EnterAsync(SemaphoreSlim line, CancellationToken cancellationToken)
    {
        await line.WaitAsync(cancellationToken);
        return new Turn(line);
    }

    private sealed class Turn(SemaphoreSlim line) : IDisposable
    {
        public void Dispose() => line.Release();
    }

    private sealed class Calculation
    {
        public CancellationTokenSource Stop { get; } = new();

        public Task<Result<DashboardView>> Answer { get; set; } = null!;

        public int Readers { get; set; }
    }
}
