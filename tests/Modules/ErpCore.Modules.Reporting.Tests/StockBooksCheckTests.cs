using ErpCore.Infrastructure.HeavyReads;
using ErpCore.Infrastructure.Tenancy;
using ErpCore.IntegrationTests;
using ErpCore.Modules.Identity.Contracts;
using ErpCore.Modules.Inventory.Contracts;
using ErpCore.Modules.Ledger.Contracts;
using ErpCore.Modules.Reporting.Infrastructure;
using ErpCore.SharedKernel;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace ErpCore.Modules.Reporting.Tests;

/// <summary>What <c>/health</c> says about the stock and the journal, when they are checked in full, and when the short way is taken.</summary>
public sealed class StockBooksCheckTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Health_says_how_many_companies_miss_something_and_that_a_run_failed()
    {
        var status = new StockBooksStatus();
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
        var status = new StockBooksStatus();

        var log = new Lines();

        // No comparison is registered, so every company fails.
        await using var services = new ServiceCollection().AddSingleton<ITenantDirectory>(companies).BuildServiceProvider();
        var check = new StockBooksCheck(services.GetRequiredService<IServiceScopeFactory>(), status, new HeavyReadGate(new HeavyReadLimits()), log);

        status.Checked(companies.Only, clean: true);
        Assert.False(await check.RunAsync(Ct));
        Assert.False(status.IsClean(companies.Only));
        await AssertAsync(status, HealthStatus.Degraded, count: null);

        companies.ListFails = false;
        status.Checked(companies.Only, clean: true);
        Assert.False(await check.RunAsync(Ct));
        await AssertAsync(status, HealthStatus.Degraded, count: 0);
        Assert.False(status.IsClean(companies.Only));

        // The run's own line says it too: it is what an operator counts the clean nights by.
        Assert.Contains("1 company(ies), 0 with something missing, 1 could not be checked", log.Written[^1], StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_check_waits_for_the_heavy_read_that_is_running()
    {
        var companies = new Companies();
        var status = new StockBooksStatus();
        var gate = new HeavyReadGate(new HeavyReadLimits());
        await using var services = new ServiceCollection().AddSingleton<ITenantDirectory>(companies).BuildServiceProvider();
        var check = new StockBooksCheck(services.GetRequiredService<IServiceScopeFactory>(), status, gate, NullLogger<StockBooksCheck>.Instance);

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
        var check = new StockBooksCheck(services.GetRequiredService<IServiceScopeFactory>(), new StockBooksStatus(), gate, NullLogger<StockBooksCheck>.Instance);

        var running = await gate.EnterBackgroundAsync(Ct);
        var run = check.RunAsync(Ct);
        var report = gate.TryEnterAsync(companies.Only, Ct);
        Assert.Equal(2, gate.Waiting);

        // The first company is checked, then the report has its turn and the second company waits behind it.
        running.Dispose();
        var turn = await report.WaitAsync(TimeSpan.FromSeconds(5), Ct);
        Assert.NotNull(turn);
        await Eventually.UntilAsync(_ => Task.FromResult(gate.Waiting), waiting => waiting == 1, "The second company waits for the report", Ct);
        Assert.False(run.IsCompleted);

        turn.Dispose();
        await run.WaitAsync(TimeSpan.FromSeconds(5), Ct);
    }

    /// <summary>The short way is taken only for today's stock of a company checked in full, from a moment the ledger names.</summary>
    [Theory]
    [InlineData("2026-12-28", true, 1, true)]
    [InlineData("2026-12-29", true, 31 * 24, true)]
    [InlineData("2026-12-27", true, 1, false)]
    [InlineData("2026-12-28", false, 1, false)]
    [InlineData("2026-12-28", true, null, false)]
    [InlineData("2026-12-28", true, 31 * 24 + 1, false)]
    public async Task The_short_way_is_taken_only_when_everything_before_is_proven(string asOf, bool clean, int? hoursAgo, bool taken)
    {
        // 23:30 UTC is the next day in Baku: the company's own date decides.
        var clock = new Now(new DateTimeOffset(2026, 12, 27, 23, 30, 0, TimeSpan.Zero));
        var company = new TenantId(Guid.CreateVersion7());
        var status = new StockBooksStatus();
        status.Checked(new TenantId(Guid.CreateVersion7()), clean: true);
        status.Checked(company, clean);
        var world = new World { Before = hoursAgo is { } hours ? clock.UtcNow - TimeSpan.FromHours(hours) : null };
        var comparison = new StockBooksComparison(world, world, world, new TenantContext { Current = company }, status, clock);

        await comparison.CompareAsync(DateOnly.Parse(asOf, System.Globalization.CultureInfo.InvariantCulture), Ct);

        Assert.Equal([taken ? world.Before : null], world.Since);
        Assert.Equal(taken ? ["among", "among"] : ["all", "all", "all", "all"], world.Asked);
    }

    [Theory]
    [InlineData(true, "2026-12-27T00:30:00Z", 30)]
    [InlineData(true, "2026-12-27T01:00:00Z", 24 * 60)]
    [InlineData(true, "2026-12-27T13:00:00Z", 12 * 60)]
    [InlineData(false, "2026-12-27T01:00:00Z", 60)]
    [InlineData(false, "2026-12-27T13:00:00Z", 60)]
    public void The_next_run_is_at_one_o_clock_utc_and_an_hour_later_after_a_run_that_was_not_clean(bool clean, string now, int minutes) =>
        Assert.Equal(
            TimeSpan.FromMinutes(minutes),
            StockBooksCheckService.UntilNext(clean, DateTimeOffset.Parse(now, System.Globalization.CultureInfo.InvariantCulture)));

    private static async Task AssertAsync(StockBooksStatus status, HealthStatus expected, long? count)
    {
        var result = await status.CheckHealthAsync(new HealthCheckContext(), Ct);
        Assert.Equal(expected, result.Status);
        Assert.Equal(count, result.Data.TryGetValue("count", out var value) ? (long)value : null);
    }

    private sealed class Now(DateTimeOffset now) : IClock
    {
        public DateTimeOffset UtcNow => now;
    }

    /// <summary>A company in Baku without stock; it notes how it was asked.</summary>
    private sealed class World : IStockQuery, ILedgerBalanceQuery, ITenantProfileQuery
    {
        public DateTimeOffset? Before { get; init; }

        public List<DateTimeOffset?> Since { get; } = [];

        public List<string> Asked { get; } = [];

        public DateTimeOffset? PostedBefore() => Before;

        public Task<StockBooks> BooksAsOfAsync(DateOnly asOf, DateTimeOffset? recordedSince, CancellationToken cancellationToken)
        {
            Since.Add(recordedSince);
            var nothing = Money.Zero(new Currency("AZN"));
            return Task.FromResult(new StockBooks(nothing, nothing, [], [], []));
        }

        public Task<IReadOnlySet<Guid>> PostedSourceIdsAsync(string sourceType, DateOnly? from, DateOnly? until, CancellationToken cancellationToken) =>
            NoneAsync("all");

        public Task<IReadOnlySet<Guid>> PostedAmongAsync(
            IReadOnlyCollection<string> sourceTypes, IReadOnlyCollection<Guid> sourceIds, DateOnly? until, CancellationToken cancellationToken) =>
            NoneAsync("among");

        public Task<IReadOnlySet<Guid>> FailedSourceIdsAsync(string sourceType, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlySet<Guid>>(new HashSet<Guid>());

        public Task<LedgerTurnover> TurnoverAsync(string role, DateOnly? from, DateOnly? until, CancellationToken cancellationToken) =>
            Task.FromResult(new LedgerTurnover(0m, 0m, "AZN"));

        public Task<int> UnresolvedFailureCountAsync(CancellationToken cancellationToken) => Task.FromResult(0);

        public Task<TenantProfile?> GetCurrentAsync(CancellationToken cancellationToken) =>
            Task.FromResult<TenantProfile?>(new TenantProfile(
                new TenantId(Guid.Empty), "AZ", new Currency("AZN"), "Acme", null, null, null, null, null, null, null, null, null, true, "Asia/Baku"));

        public Task<IReadOnlySet<Guid>> ReversedSourceIdsAsync(
            string sourceType, IReadOnlyCollection<Guid> sourceIds, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<StockBalanceDto> GetBalanceAsync(Guid warehouseId, Guid productId, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<StockAsOfReport> AsOfAsync(DateOnly asOf, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<StockAsOfReport> AsOfByProductAsync(DateOnly asOf, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<StockSummary> SummaryAsOfAsync(DateOnly asOf, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<StockPartsCheck?> CheckPartsAsync(CancellationToken cancellationToken) => throw new NotSupportedException();

        private Task<IReadOnlySet<Guid>> NoneAsync(string how)
        {
            Asked.Add(how);
            return Task.FromResult<IReadOnlySet<Guid>>(new HashSet<Guid>());
        }
    }

    private sealed class Companies : ITenantDirectory
    {
        public TenantId Only { get; } = new(Guid.CreateVersion7());

        public TenantId? Second { get; init; }

        public bool ListFails { get; set; }

        public Task<IReadOnlyList<TenantId>> ListAsync(CancellationToken cancellationToken) =>
            ListFails ? throw new InvalidOperationException("no list") : Task.FromResult<IReadOnlyList<TenantId>>(Second is { } second ? [Only, second] : [Only]);
    }

    private sealed class Lines : ILogger<StockBooksCheck>
    {
        public List<string> Written { get; } = [];

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            Written.Add(formatter(state, exception));
    }
}
