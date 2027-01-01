using System.Collections.Concurrent;
using ErpCore.Infrastructure.HeavyReads;
using ErpCore.Infrastructure.Tenancy;
using ErpCore.Modules.Identity.Contracts;
using ErpCore.Modules.Ledger.Contracts;
using ErpCore.SharedKernel;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace ErpCore.Modules.Ledger.Infrastructure;

/// <summary>
/// Counts the documents of the whole installation that have no journal entry after <see cref="JournalDelay.Warning"/>. Each company is
/// read in a scope of its own: the company is set before anything opens a connection, because the connection publishes it to row-level
/// security when it opens. Only the total leaves this class, never a company.
/// </summary>
internal sealed partial class UnpostedCheck(
    IServiceScopeFactory scopes,
    IClock clock,
    UnpostedStatus status,
    HeavyReadGate gate,
    ILogger<UnpostedCheck> logger)
{
    /// <summary>A document is saved a little after its clock time was read, so each run looks this much further back than it must.</summary>
    private static readonly TimeSpan Overlap = TimeSpan.FromHours(1);

    /// <summary>Up to when a company's documents are all booked. The journal never loses an entry, so they are not read again.</summary>
    private readonly ConcurrentDictionary<TenantId, DateTimeOffset> _bookedUntil = new();

    public async Task RunAsync(CancellationToken cancellationToken)
    {
        IReadOnlyList<TenantId> companies;
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            companies = await scope.ServiceProvider.GetRequiredService<ITenantDirectory>().ListAsync(cancellationToken);
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
        {
            ListFailed(logger, exception);
            foreach (var company in _bookedUntil.Keys)
            {
                status.Booked(company, null);
            }

            status.Fail();
            return;
        }

        var total = 0L;
        var failed = false;
        foreach (var company in companies)
        {
            try
            {
                total += await CountAsync(company, cancellationToken);
            }
            catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
            {
                // The others are still read, so that every company that cannot be is named in the log.
                CompanyFailed(logger, exception, company.Value);
                status.Booked(company, null);
                failed = true;
            }
        }

        if (failed)
        {
            status.Fail();
        }
        else
        {
            status.Finish(total, clock.UtcNow);
        }
    }

    private async Task<int> CountAsync(TenantId company, CancellationToken cancellationToken)
    {
        // The first run after a start reads every document the company ever had, so it takes its turn with the reports (ERPCO-738).
        // One turn per company: requests get theirs in between.
        using var turn = await gate.EnterBackgroundAsync(cancellationToken);
        await using var scope = scopes.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<TenantContext>().Current = company;
        var before = clock.UtcNow - JournalDelay.Warning;
        DateTimeOffset? from = _bookedUntil.TryGetValue(company, out var until) ? until - Overlap : null;
        var missing = await scope.ServiceProvider.GetRequiredService<UnpostedDocuments>().FindAsync(from, before, cancellationToken);
        // One document that stays unbooked, refused or lost, keeps every later run reading from its day to now.
        var booked = missing.Count == 0 ? before : missing.Min(document => document.RecordedAt);
        _bookedUntil[company] = booked;
        // The same margin for a reader: a document may be saved a little after the moment it carries.
        status.Booked(company, booked - Overlap);
        return missing.Count;
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "The companies could not be listed, so no document was checked for its journal entry; the next run tries again.")]
    private static partial void ListFailed(ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Error, Message = "The documents of company {Company} could not be checked for their journal entries; the next run tries again.")]
    private static partial void CompanyFailed(ILogger logger, Exception exception, Guid company);
}

/// <summary>Runs <see cref="UnpostedCheck"/> every minute, the first time a minute after start. <c>/health</c> only reads its result.</summary>
internal sealed class UnpostedCheckService(UnpostedCheck check) : BackgroundService
{
    private static readonly TimeSpan Interval = TimeSpan.FromMinutes(1);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(Interval);
        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken))
            {
                await check.RunAsync(stoppingToken);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // The app is stopping.
        }
    }
}
