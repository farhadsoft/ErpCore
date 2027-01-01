using System.Reflection;
using System.Threading.Channels;
using ErpCore.Infrastructure.HeavyReads;
using ErpCore.Infrastructure.Tenancy;
using ErpCore.Modules.Reporting.Application;
using ErpCore.Modules.Reporting.Infrastructure;
using ErpCore.SharedKernel;
using Microsoft.Extensions.DependencyInjection;

namespace ErpCore.Modules.Reporting.Tests;

/// <summary>
/// One answer for several readers of the home page: only readers of the same company, date and rights share it, nothing is kept, and
/// nobody's leaving or fault reaches further than it should.
/// </summary>
public sealed class SharedDashboardTests : IDisposable
{
    private static readonly TimeSpan Soon = TimeSpan.FromSeconds(30);

    private static readonly TenantId Acme = new(Guid.Parse("0195f000-0000-7000-8000-00000000000a"));

    private static readonly TenantId Other = new(Guid.Parse("0195f000-0000-7000-8000-00000000000b"));

    private static readonly DashboardQuery Everything = new(new DateOnly(2026, 12, 28), true, true, true, true, true, true);

    private readonly Calculations _calculations = new();

    private readonly ServiceProvider _services;

    private readonly SharedDashboard _shared;

    public SharedDashboardTests()
    {
        _services = new ServiceCollection()
            .AddScoped<TenantContext>()
            .AddSingleton(_calculations)
            .AddScoped<IReportService, FakeReports>()
            .AddSingleton<SharedDashboard>()
            .BuildServiceProvider(validateScopes: true);
        _shared = _services.GetRequiredService<SharedDashboard>();
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose() => _services.Dispose();

    [Fact]
    public async Task Readers_with_the_same_question_share_one_calculation_and_nothing_is_kept_after_it()
    {
        var first = _shared.GetAsync(Acme, Everything, Ct);
        var running = await NextAsync();
        var second = _shared.GetAsync(Acme, Everything with { }, Ct);
        running.Finish(1m);

        Assert.Same((await first).Value, (await second).Value);

        var later = _shared.GetAsync(Acme, Everything, Ct);
        (await NextAsync()).Finish(2m);
        Assert.Equal(2m, (await later).Value.SalesThisMonth);
    }

    /// <summary>By reflection, so that a right added to the query tomorrow is asked here too.</summary>
    public static TheoryData<string> Parts() =>
        [.. typeof(DashboardQuery).GetProperties(BindingFlags.Public | BindingFlags.Instance).Select(property => property.Name), "company"];

    [Theory]
    [MemberData(nameof(Parts))]
    public async Task Another_company_date_or_right_gets_its_own_answer(string part)
    {
        var (company, query) = part == "company" ? (Other, Everything) : (Acme, Changed(part));

        var mine = _shared.GetAsync(Acme, Everything, Ct);
        var first = await NextAsync();
        var theirs = _shared.GetAsync(company, query, Ct);
        first.Finish(1m);
        var second = await NextAsync();
        second.Finish(2m);

        Assert.Equal((Acme, Everything), (first.Company, first.Query));
        Assert.Equal((company, query), (second.Company, second.Query));
        Assert.Equal((1m, 2m), ((await mine).Value.SalesThisMonth, (await theirs).Value.SalesThisMonth));
    }

    [Fact]
    public async Task A_reader_who_leaves_stops_nobody_else_and_the_last_one_stops_the_calculation()
    {
        using var leaves = new CancellationTokenSource();
        using var leavesToo = new CancellationTokenSource();
        var first = _shared.GetAsync(Acme, Everything, leaves.Token);
        var running = await NextAsync();
        var second = _shared.GetAsync(Acme, Everything, leavesToo.Token);

        await leaves.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => first);
        Assert.False(running.Stop.IsCancellationRequested);

        await leavesToo.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => second);
        Assert.True(running.Stop.IsCancellationRequested);

        // Who comes after that does not join what is being stopped.
        var third = _shared.GetAsync(Acme, Everything, Ct);
        (await NextAsync()).Finish(3m);
        Assert.Equal(3m, (await third).Value.SalesThisMonth);
    }

    [Fact]
    public async Task The_calculation_does_not_run_as_the_person_who_asked_first()
    {
        FakeReports.Person.Value = "the first reader";

        var mine = _shared.GetAsync(Acme, Everything, Ct);
        var running = await NextAsync();
        running.Finish(1m);
        await mine;

        Assert.Null(running.Person);
        Assert.Null(running.User);
    }

    [Fact]
    public async Task One_calculation_runs_at_a_time_and_a_company_with_many_dates_does_not_hold_another_up()
    {
        List<Task<Result<DashboardView>>> acme =
        [
            .. Enumerable.Range(0, 4).Select(day => _shared.GetAsync(Acme, Everything with { Today = Everything.Today.AddDays(-day) }, Ct)),
        ];
        var first = await NextAsync();
        var other = _shared.GetAsync(Other, Everything, Ct);
        Assert.Equal(Acme, first.Company);

        // Of the four only one stands in the line, so the other company comes at the latest after one more of them.
        first.Finish(1m);
        var second = await NextAsync();
        second.Finish(2m);
        var third = await NextAsync();
        third.Finish(3m);
        Assert.Contains(Other, new[] { second.Company, third.Company });
        await other.WaitAsync(Soon, Ct);

        for (var left = 0; left < 2; left++)
        {
            (await NextAsync()).Finish(4m);
        }

        await Task.WhenAll(acme).WaitAsync(Soon, Ct);
        Assert.Equal(1, _calculations.MostAtOnce);
    }

    [Fact]
    public async Task A_company_with_eight_dates_in_the_line_is_refused_a_ninth_and_nobody_else_is()
    {
        var held = Enumerable.Range(0, 8).Select(day => _shared.GetAsync(Acme, OnDay(day), Ct)).ToList();
        var running = await NextAsync();

        await AssertRefusedAsync(8);

        // Joining what already runs or waits costs nothing, and another company has a count of its own.
        var joins = Enumerable.Range(0, 8).Select(day => _shared.GetAsync(Acme, OnDay(day), Ct)).ToList();
        var other = _shared.GetAsync(Other, OnDay(8), Ct);
        Assert.All(joins, join => Assert.False(join.IsCompleted));
        Assert.False(other.IsCompleted);

        running.Finish(1m);
        for (var left = 0; left < 8; left++)
        {
            (await NextAsync()).Finish(1m);
        }

        Assert.All(await Task.WhenAll([.. held, .. joins, other]).WaitAsync(Soon, Ct), answer => Assert.True(answer.IsSuccess));
    }

    [Theory]
    [InlineData("ends")]
    [InlineData("is left by its reader")]
    public async Task A_new_date_is_accepted_after_one_of_the_eight(string how)
    {
        using var leaves = new CancellationTokenSource();
        var leaving = _shared.GetAsync(Acme, OnDay(0), leaves.Token);
        var running = await NextAsync();
        var held = Enumerable.Range(1, 7).Select(day => _shared.GetAsync(Acme, OnDay(day), Ct)).ToList();
        await AssertRefusedAsync(8);

        if (how == "ends")
        {
            running.Finish(1m);
            await leaving.WaitAsync(Soon, Ct);
        }
        else
        {
            await leaves.CancelAsync();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => leaving);
        }

        var accepted = _shared.GetAsync(Acme, OnDay(8), Ct);
        await AssertRefusedAsync(9);
        for (var left = 0; left < 8; left++)
        {
            (await NextAsync()).Finish(1m);
        }

        Assert.All(await Task.WhenAll([.. held, accepted]).WaitAsync(Soon, Ct), answer => Assert.True(answer.IsSuccess));
    }

    [Fact]
    public async Task A_fault_reaches_every_reader_and_is_not_kept()
    {
        var first = _shared.GetAsync(Acme, Everything, Ct);
        var running = await NextAsync();
        var second = _shared.GetAsync(Acme, Everything, Ct);
        running.Fail(new InvalidOperationException("no memory left"));

        Assert.Equal("no memory left", (await Assert.ThrowsAsync<InvalidOperationException>(() => first)).Message);
        Assert.Equal("no memory left", (await Assert.ThrowsAsync<InvalidOperationException>(() => second)).Message);

        // The line is free again, for this company and for others.
        foreach (var company in (TenantId[])[Acme, Other])
        {
            var later = _shared.GetAsync(company, Everything, Ct);
            (await NextAsync()).Finish(2m);
            Assert.Equal(2m, (await later).Value.SalesThisMonth);
        }
    }

    private static DashboardQuery OnDay(int daysAgo) => Everything with { Today = Everything.Today.AddDays(-daysAgo) };

    /// <summary>A refusal is there at once; a query that is let in would wait for the test to end it.</summary>
    private async Task AssertRefusedAsync(int daysAgo)
    {
        var refused = _shared.GetAsync(Acme, OnDay(daysAgo), Ct);
        Assert.True(refused.IsCompleted, "one more date was let into the line");
        Assert.Equal(HeavyReadMiddleware.Busy, (await refused).Error?.Code);
    }

    private Task<Running> NextAsync() => _calculations.NextAsync().WaitAsync(Soon, Ct);

    private static DashboardQuery Changed(string part)
    {
        var values = typeof(DashboardQuery).GetConstructors().Single(constructor => constructor.GetParameters().Length > 1).GetParameters()
            .Select(parameter =>
            {
                var value = typeof(DashboardQuery).GetProperty(parameter.Name!)!.GetValue(Everything)!;
                return parameter.Name != part ? value : value switch
                {
                    bool flag => !flag,
                    DateOnly date => date.AddDays(-1),
                    _ => throw new NotSupportedException($"Say here how {part} differs."),
                };
            })
            .ToArray();
        return (DashboardQuery) Activator.CreateInstance(typeof(DashboardQuery), values)!;
    }

    /// <summary>A calculation that has started and waits for the test to end it.</summary>
    internal sealed record Running(TenantId? Company, Guid? User, DashboardQuery Query, string? Person, CancellationToken Stop)
    {
        private readonly TaskCompletionSource<Result<DashboardView>> _answer = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task<Result<DashboardView>> Answer => _answer.Task;

        public void Finish(decimal sales) =>
            _answer.SetResult(Result.Success(new DashboardView(Query.Today, "AZN", sales, null, null, null, null, null, null)));

        public void Fail(Exception fault) => _answer.SetException(fault);
    }

    internal sealed class Calculations
    {
        private readonly Channel<Running> _started = Channel.CreateUnbounded<Running>();
        private int _now;

        public int MostAtOnce { get; private set; }

        public Task<Running> NextAsync() => _started.Reader.ReadAsync(Ct).AsTask();

        public async Task<Result<DashboardView>> RunAsync(Running running)
        {
            MostAtOnce = Math.Max(MostAtOnce, Interlocked.Increment(ref _now));
            Assert.True(_started.Writer.TryWrite(running));
            try
            {
                return await running.Answer.WaitAsync(running.Stop);
            }
            finally
            {
                Interlocked.Decrement(ref _now);
            }
        }
    }

    private sealed class FakeReports(TenantContext tenant, Calculations calculations) : IReportService
    {
        public static readonly AsyncLocal<string?> Person = new();

        public Task<Result<DashboardView>> DashboardAsync(DashboardQuery query, CancellationToken cancellationToken) =>
            calculations.RunAsync(new Running(tenant.Current, tenant.UserId, query, Person.Value, cancellationToken));

        public Task<Result<MonthEndView>> MonthEndAsync(MonthEndQuery query, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<Result<ShopsDayView>> ShopsDayAsync(DateOnly today, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<Result<SalesReportView>> SalesAsync(SalesReportQuery query, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<Result<StockReportView>> StockAsync(StockReportQuery query, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<Result<StockReconciliationView>> StockReconciliationAsync(DateOnly asOf, bool withCost, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<Result<ReceivablesReportView>> ReceivablesAsync(ReceivablesReportQuery query, CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }
}
