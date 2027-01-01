using ErpCore.Infrastructure.HeavyReads;
using ErpCore.Infrastructure.Tenancy;
using ErpCore.Modules.Identity.Contracts;
using ErpCore.Modules.Ledger.Contracts;
using ErpCore.Modules.Ledger.Infrastructure;
using ErpCore.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Logging.Abstractions;

namespace ErpCore.Modules.Ledger.Tests;

/// <summary>
/// The warning never falls silent (ERPCO-651): a run that failed, or none finished for five minutes, is a warning too. No database: the
/// companies here have no documents, so nothing is looked up in the journal.
/// </summary>
public sealed class UnpostedCheckTests
{
    private readonly Clock _clock = new();

    private readonly Companies _companies = new();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Without_a_finished_run_for_five_minutes_the_health_is_degraded()
    {
        var status = new UnpostedStatus(_clock);
        await AssertAsync(status, HealthStatus.Healthy, count: null);
        _clock.UtcNow += TimeSpan.FromMinutes(5);
        await AssertAsync(status, HealthStatus.Healthy, count: null);
        _clock.UtcNow += TimeSpan.FromSeconds(1);
        await AssertAsync(status, HealthStatus.Degraded, count: null);

        status.Finish(0, _clock.UtcNow);
        await AssertAsync(status, HealthStatus.Healthy, count: 0);
        _clock.UtcNow += TimeSpan.FromMinutes(5) + TimeSpan.FromSeconds(1);
        await AssertAsync(status, HealthStatus.Degraded, count: 0);
    }

    [Fact]
    public async Task Documents_without_an_entry_degrade_the_health_and_only_their_number_is_said()
    {
        var status = new UnpostedStatus(_clock);
        status.Finish(3, _clock.UtcNow);
        await AssertAsync(status, HealthStatus.Degraded, count: 3);
        status.Finish(0, _clock.UtcNow);
        await AssertAsync(status, HealthStatus.Healthy, count: 0);
    }

    [Fact]
    public async Task A_company_that_cannot_be_read_degrades_the_health_and_stops_no_other()
    {
        var status = new UnpostedStatus(_clock);
        var check = Check(status);
        await check.RunAsync(Ct);
        await AssertAsync(status, HealthStatus.Healthy, count: 0);

        _companies.Asked.Clear();
        _companies.Broken = _companies.All[1];
        await check.RunAsync(Ct);
        Assert.Equal(_companies.All, _companies.Asked.Select(asked => asked.Company!.Value));
        await AssertAsync(status, HealthStatus.Degraded, count: 0);

        _companies.Broken = null;
        await check.RunAsync(Ct);
        await AssertAsync(status, HealthStatus.Healthy, count: 0);
    }

    [Fact]
    public async Task A_list_of_companies_that_cannot_be_read_degrades_the_health()
    {
        var status = new UnpostedStatus(_clock);
        _companies.ListFails = true;
        await Check(status).RunAsync(Ct);
        await AssertAsync(status, HealthStatus.Degraded, count: null);
    }

    [Fact]
    public async Task A_later_run_reads_only_what_is_new_and_an_hour_before_it()
    {
        var check = Check(new UnpostedStatus(_clock));
        var first = _clock.UtcNow - TimeSpan.FromMinutes(15);
        await check.RunAsync(Ct);
        Assert.All(_companies.Asked, asked => Assert.Equal((null, first), (asked.From, asked.Before)));

        _companies.Asked.Clear();
        _clock.UtcNow += TimeSpan.FromMinutes(1);
        await check.RunAsync(Ct);
        Assert.Equal(3, _companies.Asked.Count);
        Assert.All(_companies.Asked, asked =>
            Assert.Equal((first - TimeSpan.FromHours(1), first + TimeSpan.FromMinutes(1)), (asked.From, asked.Before)));
    }

    /// <summary>
    /// What a reader may take for booked ends an hour before the oldest document without an entry, or before the last 15 minutes. It is
    /// not known before the first run, nor after one that failed.
    /// </summary>
    [Fact]
    public async Task A_company_is_booked_up_to_an_hour_before_its_oldest_missing_document_and_unknown_after_a_failed_run()
    {
        var status = new UnpostedStatus(_clock);
        var check = Check(status);
        Assert.Null(status.BookedBefore(_companies.All[0]));
        await check.RunAsync(Ct);
        var booked = _clock.UtcNow - TimeSpan.FromMinutes(75);
        Assert.All(_companies.All, company => Assert.Equal(booked, status.BookedBefore(company)));

        _companies.Broken = _companies.All[1];
        await check.RunAsync(Ct);
        Assert.Equal([booked, null, booked], _companies.All.Select(status.BookedBefore));

        _companies.Broken = null;
        _companies.ListFails = true;
        await check.RunAsync(Ct);
        Assert.All(_companies.All, company => Assert.Null(status.BookedBefore(company)));

        _companies.ListFails = false;
        await check.RunAsync(Ct);
        Assert.All(_companies.All, company => Assert.Equal(booked, status.BookedBefore(company)));
    }

    [Fact]
    public async Task The_check_waits_for_the_heavy_read_that_is_running()
    {
        var gate = new HeavyReadGate(new HeavyReadLimits());
        var report = await gate.EnterBackgroundAsync(Ct);

        var run = Check(new UnpostedStatus(_clock), gate).RunAsync(Ct);

        Assert.False(run.IsCompleted);
        Assert.Empty(_companies.Asked);
        report.Dispose();
        await run;
        Assert.Equal(3, _companies.Asked.Count);
    }

    private static async Task AssertAsync(UnpostedStatus status, HealthStatus expected, long? count)
    {
        var result = await status.CheckHealthAsync(new HealthCheckContext(), Ct);
        Assert.Equal(expected, result.Status);
        Assert.Equal(count is { } number ? [KeyValuePair.Create<string, object>("count", number)] : [], result.Data);
    }

    private UnpostedCheck Check(UnpostedStatus status, HeavyReadGate? gate = null)
    {
        var services = new ServiceCollection();
        services.AddScoped<TenantContext>();
        services.AddScoped<ITenantContext>(provider => provider.GetRequiredService<TenantContext>());
        services.AddSingleton<ITenantDirectory>(_companies);
        services.AddDbContext<LedgerDbContext>(options => options.UseNpgsql("Host=nowhere.invalid"));
        services.AddScoped<IJournalDueQuery>(provider => new Documents(_companies, provider.GetRequiredService<TenantContext>()));
        services.AddScoped<UnpostedDocuments>();
        return new UnpostedCheck(
            services.BuildServiceProvider().GetRequiredService<IServiceScopeFactory>(), _clock, status, gate ?? new HeavyReadGate(new HeavyReadLimits()),
            NullLogger<UnpostedCheck>.Instance);
    }

    private sealed class Clock : IClock
    {
        public DateTimeOffset UtcNow { get; set; } = new(2026, 12, 25, 12, 0, 0, TimeSpan.Zero);
    }

    private sealed class Companies : ITenantDirectory
    {
        public IReadOnlyList<TenantId> All { get; } = [new(Guid.CreateVersion7()), new(Guid.CreateVersion7()), new(Guid.CreateVersion7())];

        public TenantId? Broken { get; set; }

        public bool ListFails { get; set; }

        public List<(TenantId? Company, DateTimeOffset? From, DateTimeOffset Before)> Asked { get; } = [];

        public Task<IReadOnlyList<TenantId>> ListAsync(CancellationToken cancellationToken) =>
            ListFails ? throw new InvalidOperationException("no list") : Task.FromResult(All);
    }

    private sealed class Documents(Companies companies, TenantContext tenant) : IJournalDueQuery
    {
        public Task<IReadOnlyList<JournalDue>> DueAsync(DateTimeOffset? from, DateTimeOffset before, CancellationToken cancellationToken)
        {
            companies.Asked.Add((tenant.Current, from, before));
            return tenant.Current == companies.Broken
                ? throw new InvalidOperationException("broken")
                : Task.FromResult<IReadOnlyList<JournalDue>>([]);
        }
    }
}
