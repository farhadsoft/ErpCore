using ErpCore.Infrastructure.HeavyReads;
using ErpCore.Infrastructure.Tenancy;
using ErpCore.IntegrationTests;
using ErpCore.Modules.Identity.Contracts;
using ErpCore.Modules.Inventory.Infrastructure;
using ErpCore.SharedKernel;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace ErpCore.Modules.Inventory.Tests;

/// <summary>What <c>/health</c> says about the stock balances, and when they are compared. The comparison itself needs a database.</summary>
public sealed class StockBalancesCheckTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Health_says_how_many_companies_differ_and_that_a_run_failed()
    {
        var status = new StockBalancesStatus();
        await AssertAsync(status, HealthStatus.Healthy, count: null);
        status.Finish(2, failed: false);
        await AssertAsync(status, HealthStatus.Degraded, count: 2);
        status.Fail();
        await AssertAsync(status, HealthStatus.Degraded, count: 2);
        status.Finish(0, failed: true);
        await AssertAsync(status, HealthStatus.Degraded, count: 0);
        status.Finish(0, failed: false);
        await AssertAsync(status, HealthStatus.Healthy, count: 0);
    }

    [Fact]
    public async Task Companies_that_cannot_be_listed_or_read_degrade_the_health_and_ask_for_a_sooner_run()
    {
        var companies = new Companies { ListFails = true };
        var status = new StockBalancesStatus();

        var log = new Lines();

        // No InventoryDbContext is registered, so every company fails.
        await using var services = new ServiceCollection().AddSingleton<ITenantDirectory>(companies).BuildServiceProvider();
        var check = new StockBalancesCheck(services.GetRequiredService<IServiceScopeFactory>(), status, new HeavyReadGate(new HeavyReadLimits()), log);

        status.Compared(companies.Only, clean: true);
        Assert.False(await check.RunAsync(Ct));
        Assert.False(status.IsClean(companies.Only));
        await AssertAsync(status, HealthStatus.Degraded, count: null);

        companies.ListFails = false;
        status.Compared(companies.Only, clean: true);
        Assert.False(await check.RunAsync(Ct));
        await AssertAsync(status, HealthStatus.Degraded, count: 0);
        Assert.False(status.IsClean(companies.Only));

        // The run's own line says it too: it is what an operator counts the clean nights by.
        Assert.Contains("1 company(ies), 0 different, 1 could not be compared", log.Written[^1], StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_comparison_waits_for_the_heavy_read_that_is_running()
    {
        var companies = new Companies();
        var status = new StockBalancesStatus();
        var gate = new HeavyReadGate(new HeavyReadLimits());
        await using var services = new ServiceCollection().AddSingleton<ITenantDirectory>(companies).BuildServiceProvider();
        var check = new StockBalancesCheck(services.GetRequiredService<IServiceScopeFactory>(), status, gate, NullLogger<StockBalancesCheck>.Instance);

        var report = await gate.EnterBackgroundAsync(Ct);
        var run = check.RunAsync(Ct);
        Assert.False(run.IsCompleted);
        Assert.Equal(1, gate.Waiting);

        report.Dispose();
        await run;
        // The turn is given back, also when the company could not be read.
        using var next = await gate.EnterBackgroundAsync(Ct).WaitAsync(TimeSpan.FromSeconds(5), Ct);
    }

    [Fact]
    public async Task A_report_gets_its_turn_between_two_companies()
    {
        var companies = new Companies { Second = new TenantId(Guid.CreateVersion7()) };
        var gate = new HeavyReadGate(new HeavyReadLimits());
        await using var services = new ServiceCollection().AddSingleton<ITenantDirectory>(companies).BuildServiceProvider();
        var check = new StockBalancesCheck(services.GetRequiredService<IServiceScopeFactory>(), new StockBalancesStatus(), gate, NullLogger<StockBalancesCheck>.Instance);

        var running = await gate.EnterBackgroundAsync(Ct);
        var run = check.RunAsync(Ct);
        var report = gate.TryEnterAsync(companies.Only, Ct);
        Assert.Equal(2, gate.Waiting);

        // The first company is compared, then the report has its turn and the second company waits behind it.
        running.Dispose();
        var turn = await report.WaitAsync(TimeSpan.FromSeconds(5), Ct);
        Assert.NotNull(turn);
        await Eventually.UntilAsync(_ => Task.FromResult(gate.Waiting), waiting => waiting == 1, "The second company waits for the report", Ct);
        Assert.False(run.IsCompleted);

        turn.Dispose();
        await run.WaitAsync(TimeSpan.FromSeconds(5), Ct);
    }

    [Fact]
    public void One_request_decides_once_and_a_company_not_compared_reads_the_movements()
    {
        var today = new DateOnly(2026, 12, 28);
        var status = new StockBalancesStatus();
        var company = new TenantId(Guid.CreateVersion7());
        Assert.False(Request(company).Reach(today));

        status.Compared(company, clean: true);
        Assert.True(Request(company).Reach(today));
        Assert.True(Request(company).Reach(today.AddYears(-1)));
        Assert.False(Request(company).Reach(today.AddYears(-1).AddDays(-1)));
        Assert.False(Request(new TenantId(Guid.CreateVersion7())).Reach(today));
        Assert.False(Request(null).Reach(today));

        // The comparison ends while the request runs: it stays with what it began with.
        var running = Request(company);
        Assert.True(running.Reach(today));
        status.Compared(company, clean: false);
        Assert.True(running.Reach(today));
        Assert.False(Request(company).Reach(today));

        KeptBalances Request(TenantId? tenant) => new(new TenantContext { Current = tenant }, status, new Noon());
    }

    [Theory]
    [InlineData("2026-12-27T00:30:00Z", 30)]
    [InlineData("2026-12-27T01:00:00Z", 24 * 60)]
    [InlineData("2026-12-27T13:00:00Z", 12 * 60)]
    public void The_next_run_is_at_one_o_clock_utc(string now, int minutes) =>
        Assert.Equal(
            TimeSpan.FromMinutes(minutes),
            StockBalancesCheckService.UntilNight(DateTimeOffset.Parse(now, System.Globalization.CultureInfo.InvariantCulture)));

    private static async Task AssertAsync(StockBalancesStatus status, HealthStatus expected, long? count)
    {
        var result = await status.CheckHealthAsync(new HealthCheckContext(), Ct);
        Assert.Equal(expected, result.Status);
        Assert.Equal(count, result.Data.TryGetValue("count", out var value) ? (long)value : null);
    }

    private sealed class Noon : IClock
    {
        public DateTimeOffset UtcNow => new(2026, 12, 28, 12, 0, 0, TimeSpan.Zero);
    }

    private sealed class Companies : ITenantDirectory
    {
        public TenantId Only { get; } = new(Guid.CreateVersion7());

        public TenantId? Second { get; init; }

        public bool ListFails { get; set; }

        public Task<IReadOnlyList<TenantId>> ListAsync(CancellationToken cancellationToken) =>
            ListFails ? throw new InvalidOperationException("no list") : Task.FromResult<IReadOnlyList<TenantId>>(Second is { } second ? [Only, second] : [Only]);
    }

    private sealed class Lines : ILogger<StockBalancesCheck>
    {
        public List<string> Written { get; } = [];

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            Written.Add(formatter(state, exception));
    }
}
