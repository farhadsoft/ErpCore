using ErpCore.Infrastructure.HeavyReads;
using ErpCore.SharedKernel;

namespace ErpCore.IntegrationTests.HeavyReads;

/// <summary>One heavy read at a time, a short line behind it, and no company may fill the line alone (ERPCO-738).</summary>
public sealed class HeavyReadGateTests
{
    private static readonly TenantId Acme = new(Guid.CreateVersion7());
    private static readonly TenantId Beta = new(Guid.CreateVersion7());
    private static readonly TenantId Gamma = new(Guid.CreateVersion7());

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static async Task RefusedAtOnceAsync(HeavyReadGate gate, TenantId company)
    {
        var entry = gate.TryEnterAsync(company, Ct);
        Assert.True(entry.IsCompleted);
        Assert.Null(await entry);
    }

    [Fact]
    public async Task One_runs_at_a_time_and_the_others_in_the_order_they_came()
    {
        var gate = new HeavyReadGate(new HeavyReadLimits());

        var first = await gate.TryEnterAsync(Acme, Ct);
        var second = gate.TryEnterAsync(Acme, Ct);
        var third = gate.TryEnterAsync(Beta, Ct);

        Assert.False(second.IsCompleted);
        Assert.False(third.IsCompleted);
        first!.Dispose();
        var turn = await second;
        Assert.False(third.IsCompleted);
        turn!.Dispose();
        (await third)!.Dispose();
    }

    [Fact]
    public async Task A_turn_given_back_twice_lets_only_one_in()
    {
        var gate = new HeavyReadGate(new HeavyReadLimits());

        var first = await gate.TryEnterAsync(Acme, Ct);
        var second = gate.TryEnterAsync(Acme, Ct);
        var third = gate.TryEnterAsync(Acme, Ct);
        first!.Dispose();
        first.Dispose();

        await second;
        Assert.False(third.IsCompleted);
    }

    [Fact]
    public async Task One_company_holds_three_of_the_eight_places_and_another_still_gets_in()
    {
        var gate = new HeavyReadGate(new HeavyReadLimits());
        await gate.TryEnterAsync(Acme, Ct);
        _ = Enumerable.Range(0, 3).Select(_ => gate.TryEnterAsync(Acme, Ct)).ToList();

        await RefusedAtOnceAsync(gate, Acme);
        Assert.False(gate.TryEnterAsync(Beta, Ct).IsCompleted);
    }

    [Fact]
    public async Task Eight_wait_and_the_ninth_is_refused()
    {
        var gate = new HeavyReadGate(new HeavyReadLimits());
        await gate.TryEnterAsync(Acme, Ct);
        TenantId[] companies = [Acme, Acme, Acme, Beta, Beta, Beta, Gamma, Gamma];
        _ = companies.Select(company => gate.TryEnterAsync(company, Ct)).ToList();

        Assert.Equal(8, gate.Waiting);
        await RefusedAtOnceAsync(gate, Gamma);
    }

    [Fact]
    public async Task A_turn_that_does_not_come_in_time_is_refused_and_leaves_the_line()
    {
        var gate = new HeavyReadGate(new HeavyReadLimits(WaitSeconds: 0));
        await gate.TryEnterAsync(Acme, Ct);

        Assert.Null(await gate.TryEnterAsync(Acme, Ct));
        Assert.Equal(0, gate.Waiting);
    }

    [Theory]
    [InlineData(-5)]
    [InlineData(int.MaxValue)]
    public async Task A_wait_setting_out_of_range_leaves_no_place_taken_for_good(int seconds)
    {
        var gate = new HeavyReadGate(new HeavyReadLimits(WaitSeconds: seconds));
        var first = await gate.TryEnterAsync(Acme, Ct);
        var second = gate.TryEnterAsync(Acme, Ct);
        first!.Dispose();
        (await second)?.Dispose();

        Assert.Equal(0, gate.Waiting);
        Assert.NotNull(await gate.TryEnterAsync(Acme, Ct));
    }

    [Fact]
    public async Task A_caller_who_gave_up_leaves_the_line_to_the_next()
    {
        var gate = new HeavyReadGate(new HeavyReadLimits());
        var first = await gate.TryEnterAsync(Acme, Ct);
        using var gone = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        var second = gate.TryEnterAsync(Acme, gone.Token);
        var third = gate.TryEnterAsync(Acme, Ct);

        await gone.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => second);
        first!.Dispose();

        Assert.NotNull(await third);
    }

    [Fact]
    public async Task Background_work_waits_its_turn_and_takes_no_place()
    {
        var gate = new HeavyReadGate(new HeavyReadLimits(Waiting: 1, WaitingPerCompany: 1));
        var first = await gate.TryEnterAsync(Acme, Ct);
        var background = gate.EnterBackgroundAsync(Ct);
        Assert.False(background.IsCompleted);

        // The only place is still free: the request waits behind the background work instead of being turned away at once.
        var request = gate.TryEnterAsync(Acme, Ct);
        Assert.False(request.IsCompleted);

        first!.Dispose();
        (await background).Dispose();
        Assert.NotNull(await request);
    }
}
