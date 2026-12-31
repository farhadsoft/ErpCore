using System.Diagnostics;
using ErpCore.Infrastructure.HeavyReads;
using ErpCore.Infrastructure.Tenancy;
using ErpCore.Modules.Identity.Contracts;
using ErpCore.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace ErpCore.Modules.Ledger.Infrastructure;

/// <summary>
/// Compares the day totals of every company with its journal, one company at a time. It only reads: a difference is a fault somebody
/// must see, so it goes to the log and to <c>/health</c>, and the operator repairs it with <see cref="RebuildJournalTotals"/>. It also
/// finds the entries an older version posted without totals, after a step back and forward again.
/// </summary>
internal sealed partial class JournalTotalsCheck(
    IServiceScopeFactory scopes,
    JournalTotalsStatus status,
    HeavyReadGate gate,
    ILogger<JournalTotalsCheck> logger)
{
    /// <summary>False when a company could not be read, so the caller tries again sooner.</summary>
    public async Task<bool> RunAsync(CancellationToken cancellationToken)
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
            status.Fail();
            return false;
        }

        var different = 0L;
        var failed = 0;
        var reading = new Stopwatch();
        foreach (var company in companies)
        {
            try
            {
                var days = await DifferencesAsync(company, reading, cancellationToken);
                status.Compared(company, clean: days == 0);
                if (days > 0)
                {
                    Different(logger, company.Value, days);
                    different++;
                }
            }
            catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
            {
                CompanyFailed(logger, exception, company.Value);
                status.Compared(company, clean: false);
                failed++;
            }
        }

        status.Finish(different, failed > 0);
        Finished(logger, companies.Count, different, failed, reading.Elapsed.TotalSeconds);
        return failed == 0;
    }

    private async Task<long> DifferencesAsync(TenantId company, Stopwatch reading, CancellationToken cancellationToken)
    {
        // It reads the company's whole journal, so it takes its turn with the reports (ERPCO-738), one turn per company.
        using var turn = await gate.EnterBackgroundAsync(cancellationToken);
        await using var scope = scopes.CreateAsyncScope();
        // Before anything opens a connection, which publishes the company to row-level security.
        scope.ServiceProvider.GetRequiredService<TenantContext>().Current = company;
        var db = scope.ServiceProvider.GetRequiredService<LedgerDbContext>();
        db.Database.SetCommandTimeout(TimeSpan.FromMinutes(5));
        reading.Start();
        try
        {
            return await db.Database.SqlQueryRaw<long>(JournalTotalsSql.Differences).SingleAsync(cancellationToken);
        }
        finally
        {
            reading.Stop();
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "The day totals were compared with the journal: {Companies} company(ies), {Different} different, {Failed} could not be compared, {Seconds:F1} s of reading.")]
    private static partial void Finished(ILogger logger, int companies, long different, int failed, double seconds);

    [LoggerMessage(Level = LogLevel.Error, Message = "The companies could not be listed, so no day totals were compared with the journal; the next run tries again.")]
    private static partial void ListFailed(ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Error, Message = "The day totals of company {Company} could not be compared with its journal; the next run tries again.")]
    private static partial void CompanyFailed(ILogger logger, Exception exception, Guid company);

    [LoggerMessage(Level = LogLevel.Error, Message = "The day totals of company {Company} differ from its journal in {Days} row(s). The journal is right; run --rebuild-ledger-totals and tell the developers.")]
    private static partial void Different(ILogger logger, Guid company, long days);
}

/// <summary>Runs <see cref="JournalTotalsCheck"/> two minutes after each start and then every night; an hour later when it failed.</summary>
internal sealed class JournalTotalsCheckService(JournalTotalsCheck check, IClock clock) : BackgroundService
{
    private static readonly TimeSpan AfterStart = TimeSpan.FromMinutes(2);

    private static readonly TimeSpan Retry = TimeSpan.FromHours(1);

    /// <summary>One o'clock UTC: night in every country the program is used in.</summary>
    private static readonly TimeSpan Night = TimeSpan.FromHours(1);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await Task.Delay(AfterStart, stoppingToken);
            while (true)
            {
                var complete = await check.RunAsync(stoppingToken);
                await Task.Delay(complete ? UntilNight(clock.UtcNow) : Retry, stoppingToken);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // The app is stopping.
        }
    }

    internal static TimeSpan UntilNight(DateTimeOffset now)
    {
        var tonight = new DateTimeOffset(now.UtcDateTime.Date, TimeSpan.Zero) + Night;
        return (tonight > now ? tonight : tonight.AddDays(1)) - now;
    }
}
