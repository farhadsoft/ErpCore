using ErpCore.Modules.Identity.Contracts;
using ErpCore.Modules.Ledger.Infrastructure;
using ErpCore.SharedKernel;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Logging.Abstractions;

namespace ErpCore.Modules.Ledger.Tests;

/// <summary>What <c>/health</c> says about the day totals, and when they are compared. The comparison itself needs a database.</summary>
public sealed class JournalTotalsCheckTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Health_says_how_many_companies_differ_and_that_a_run_failed()
    {
        var status = new JournalTotalsStatus();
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
        var status = new JournalTotalsStatus();

        // No LedgerDbContext is registered, so every company fails.
        await using var services = new ServiceCollection().AddSingleton<ITenantDirectory>(companies).BuildServiceProvider();
        var check = new JournalTotalsCheck(services.GetRequiredService<IServiceScopeFactory>(), status, NullLogger<JournalTotalsCheck>.Instance);

        Assert.False(await check.RunAsync(Ct));
        await AssertAsync(status, HealthStatus.Degraded, count: null);

        companies.ListFails = false;
        Assert.False(await check.RunAsync(Ct));
        await AssertAsync(status, HealthStatus.Degraded, count: 0);
    }

    [Theory]
    [InlineData("2026-12-27T00:30:00Z", 30)]
    [InlineData("2026-12-27T01:00:00Z", 24 * 60)]
    [InlineData("2026-12-27T13:00:00Z", 12 * 60)]
    public void The_next_run_is_at_one_o_clock_utc(string now, int minutes) =>
        Assert.Equal(
            TimeSpan.FromMinutes(minutes),
            JournalTotalsCheckService.UntilNight(DateTimeOffset.Parse(now, System.Globalization.CultureInfo.InvariantCulture)));

    private static async Task AssertAsync(JournalTotalsStatus status, HealthStatus expected, long? count)
    {
        var result = await status.CheckHealthAsync(new HealthCheckContext(), Ct);
        Assert.Equal(expected, result.Status);
        Assert.Equal(count, result.Data.TryGetValue("count", out var value) ? (long)value : null);
    }

    private sealed class Companies : ITenantDirectory
    {
        public bool ListFails { get; set; }

        public Task<IReadOnlyList<TenantId>> ListAsync(CancellationToken cancellationToken) =>
            ListFails ? throw new InvalidOperationException("no list") : Task.FromResult<IReadOnlyList<TenantId>>([new TenantId(Guid.CreateVersion7())]);
    }
}
