using System.Diagnostics;
using ErpCore.Infrastructure.HeavyReads;
using ErpCore.Infrastructure.Tenancy;
using ErpCore.Modules.Identity.Contracts;
using ErpCore.SharedKernel;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace ErpCore.Modules.Reporting.Infrastructure;

/// <summary>
/// Asks for every company, one at a time, whether each stock movement and sale of its whole history is in the journal. It only reads:
/// what is missing goes to the log and to <c>/health</c>, and until a run finds nothing missing the stock report asks about the whole
/// history too. So the shorter answer is never trusted for longer than a day.
/// </summary>
internal sealed partial class StockBooksCheck(
    IServiceScopeFactory scopes,
    StockBooksStatus status,
    HeavyReadGate gate,
    ILogger<StockBooksCheck> logger)
{
    /// <summary>False when something is missing or a company could not be read, so the caller tries again sooner.</summary>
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

        var incomplete = 0L;
        var failed = 0;
        var reading = new Stopwatch();
        foreach (var company in companies)
        {
            try
            {
                var missing = await CountMissingAsync(company, reading, cancellationToken);
                status.Checked(company, clean: missing == 0);
                if (missing > 0)
                {
                    Incomplete(logger, company.Value, missing);
                    incomplete++;
                }
            }
            catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
            {
                CompanyFailed(logger, exception, company.Value);
                status.Checked(company, clean: false);
                failed++;
            }
        }

        status.Finish(incomplete, failed > 0);
        Finished(logger, companies.Count, incomplete, failed, reading.Elapsed.TotalSeconds);
        return failed == 0 && incomplete == 0;
    }

    private async Task<int> CountMissingAsync(TenantId company, Stopwatch reading, CancellationToken cancellationToken)
    {
        // It reads the company's whole history, so it takes its turn with the reports (ERPCO-738), one turn per company.
        using var turn = await gate.EnterBackgroundAsync(cancellationToken);
        await using var scope = scopes.CreateAsyncScope();
        // Before anything opens a connection, which publishes the company to row-level security.
        scope.ServiceProvider.GetRequiredService<TenantContext>().Current = company;
        reading.Start();
        try
        {
            return await scope.ServiceProvider.GetRequiredService<StockBooksComparison>().CountMissingAsync(cancellationToken);
        }
        finally
        {
            reading.Stop();
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "The stock was checked against the journal in full: {Companies} company(ies), {Incomplete} with something missing, {Failed} could not be checked, {Seconds:F1} s of reading.")]
    private static partial void Finished(ILogger logger, int companies, long incomplete, int failed, double seconds);

    [LoggerMessage(Level = LogLevel.Error, Message = "The companies could not be listed, so no stock was checked against the journal; the next run tries again.")]
    private static partial void ListFailed(ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Error, Message = "The stock of company {Company} could not be checked against its journal; the next run tries again.")]
    private static partial void CompanyFailed(ILogger logger, Exception exception, Guid company);

    [LoggerMessage(Level = LogLevel.Error, Message = "Company {Company} has {Missing} stock movement(s) or sale(s) older than 15 minutes that are neither in the journal nor refused. The stock report shows them as being posted; tell the developers.")]
    private static partial void Incomplete(ILogger logger, Guid company, int missing);
}

/// <summary>Runs <see cref="StockBooksCheck"/> three minutes after each start and then every night; an hour later when it was not clean.</summary>
internal sealed class StockBooksCheckService(StockBooksCheck check, IClock clock) : BackgroundService
{
    /// <summary>After the other checks have begun. They share the turns of the heavy reads.</summary>
    private static readonly TimeSpan AfterStart = TimeSpan.FromMinutes(3);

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
                var clean = await check.RunAsync(stoppingToken);
                await Task.Delay(UntilNext(clean, clock.UtcNow), stoppingToken);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // The app is stopping.
        }
    }

    /// <summary>The night after a clean run; an hour when something is missing or could not be read.</summary>
    internal static TimeSpan UntilNext(bool clean, DateTimeOffset now) => clean ? UntilNight(now) : Retry;

    private static TimeSpan UntilNight(DateTimeOffset now)
    {
        var tonight = new DateTimeOffset(now.UtcDateTime.Date, TimeSpan.Zero) + Night;
        return (tonight > now ? tonight : tonight.AddDays(1)) - now;
    }
}
