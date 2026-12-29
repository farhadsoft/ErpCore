using System.Diagnostics;
using ErpCore.Infrastructure.HeavyReads;
using ErpCore.Infrastructure.Tenancy;
using ErpCore.Modules.Identity.Contracts;
using ErpCore.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace ErpCore.Modules.Inventory.Infrastructure;

/// <summary>
/// Compares the kept balances of every company, and their parts by series and state, with the movements, one company at a time. It
/// only reads: a difference is a fault somebody must see, so it goes to the log and to <c>/health</c>, and until the next clean
/// comparison the stock report adds up the movements.
/// </summary>
internal sealed partial class StockBalancesCheck(
    IServiceScopeFactory scopes,
    StockBalancesStatus status,
    HeavyReadGate gate,
    ILogger<StockBalancesCheck> logger)
{
    /// <summary>
    /// How many balances differ from the movements in quantity or value, and how many parts that are of a series or not New differ in
    /// quantity. One statement, so that a posting in between is seen whole or not at all. Each side is added with the other's sign:
    /// what is on one side only is left over. Row-level security narrows both to the current company.
    /// </summary>
    internal const string Differences = """
        SELECT (SELECT count(*) FROM (
          SELECT 1 FROM (
            SELECT warehouse_id, product_id, quantity, total_cost FROM inventory.stock_balances
            UNION ALL
            SELECT warehouse_id, product_id, -quantity, -total_cost FROM inventory.stock_movements) amount
          GROUP BY warehouse_id, product_id
          HAVING sum(quantity) <> 0 OR sum(total_cost) <> 0) balance)
        + (SELECT count(*) FROM (
          SELECT 1 FROM (
            SELECT warehouse_id, product_id, characteristic_id, state_id, quantity FROM inventory.stock_balance_parts
            WHERE characteristic_id IS NOT NULL OR state_id <> tenant_id
            UNION ALL
            SELECT warehouse_id, product_id, characteristic_id, coalesce(state_id, tenant_id), -quantity FROM inventory.stock_movements
            WHERE characteristic_id IS NOT NULL OR state_id IS NOT NULL) amount
          GROUP BY warehouse_id, product_id, characteristic_id, state_id
          HAVING sum(quantity) <> 0) part) AS "Value"
        """;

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
                var rows = await DifferencesAsync(company, reading, cancellationToken);
                status.Compared(company, clean: rows == 0);
                if (rows > 0)
                {
                    Different(logger, company.Value, rows);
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
        // It reads every movement of the company, so it takes its turn with the reports (ERPCO-738), one turn per company.
        using var turn = await gate.EnterBackgroundAsync(cancellationToken);
        await using var scope = scopes.CreateAsyncScope();
        // Before anything opens a connection, which publishes the company to row-level security.
        scope.ServiceProvider.GetRequiredService<TenantContext>().Current = company;
        var db = scope.ServiceProvider.GetRequiredService<InventoryDbContext>();
        db.Database.SetCommandTimeout(TimeSpan.FromMinutes(5));
        reading.Start();
        try
        {
            return await db.Database.SqlQueryRaw<long>(Differences).SingleAsync(cancellationToken);
        }
        finally
        {
            reading.Stop();
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "The stock balances were compared with the movements: {Companies} company(ies), {Different} different, {Failed} could not be compared, {Seconds:F1} s of reading.")]
    private static partial void Finished(ILogger logger, int companies, long different, int failed, double seconds);

    [LoggerMessage(Level = LogLevel.Error, Message = "The companies could not be listed, so no stock balances were compared with the movements; the next run tries again.")]
    private static partial void ListFailed(ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Error, Message = "The stock balances of company {Company} could not be compared with its movements; the next run tries again.")]
    private static partial void CompanyFailed(ILogger logger, Exception exception, Guid company);

    [LoggerMessage(Level = LogLevel.Error, Message = "The stock balances of company {Company} differ from its movements in {Rows} row(s). The movements are right and the stock report adds them up; tell the developers.")]
    private static partial void Different(ILogger logger, Guid company, long rows);
}

/// <summary>Runs <see cref="StockBalancesCheck"/> two minutes after each start and then every night; an hour later when it failed.</summary>
internal sealed class StockBalancesCheckService(StockBalancesCheck check, IClock clock) : BackgroundService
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
