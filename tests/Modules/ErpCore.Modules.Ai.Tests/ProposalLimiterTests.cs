using ErpCore.Modules.Ai.Application;
using ErpCore.Modules.Ai.Endpoints;
using ErpCore.SharedKernel;
using Microsoft.Extensions.Options;

namespace ErpCore.Modules.Ai.Tests;

/// <summary>ERPCO-311: the daily cap for all companies of the instance together, on a clock the test moves.</summary>
public sealed class ProposalLimiterTests
{
    private readonly MovableClock _clock = new();

    [Fact]
    public void The_instance_cap_holds_across_companies_for_a_day()
    {
        var limiter = Limiter(new AiLimits { ProposalsPerInstancePerDay = 3 });

        Take(limiter, TenantId.New());
        Take(limiter, TenantId.New());
        _clock.Advance(TimeSpan.FromHours(1));
        Take(limiter, TenantId.New());

        // Each company and user is far below its own limit, but the instance has had its 3.
        var refused = limiter.TryAcquire(Guid.NewGuid(), TenantId.New());
        Assert.Null(refused.Slot);
        Assert.Equal(LimitReason.Instance, refused.Reason);
        Assert.Equal(TimeSpan.FromHours(23), refused.RetryAfter);
        Assert.Equal("ai.rate_limited", AiProblems.Limited(refused).Code);

        // The two oldest leave the window; the one from an hour later still counts.
        _clock.Advance(TimeSpan.FromHours(23));
        Take(limiter, TenantId.New());
        Take(limiter, TenantId.New());
        Assert.Equal(LimitReason.Instance, limiter.TryAcquire(Guid.NewGuid(), TenantId.New()).Reason);
    }

    [Fact]
    public void The_instance_cap_defaults_to_500_and_must_be_greater_than_0()
    {
        Assert.Equal(500, new AiLimits().ProposalsPerInstancePerDay);
        Assert.True(new AiLimits().IsValid);
        Assert.False(new AiLimits { ProposalsPerInstancePerDay = 0 }.IsValid);
    }

    [Fact]
    public void Below_the_instance_cap_the_company_cap_still_applies()
    {
        var limiter = Limiter(new AiLimits { ProposalsPerCompanyPerDay = 1, ProposalsPerInstancePerDay = 10 });
        var company = TenantId.New();
        Take(limiter, company);

        Assert.Equal(LimitReason.Company, limiter.TryAcquire(Guid.NewGuid(), company).Reason);
        Take(limiter, TenantId.New());
    }

    private ProposalLimiter Limiter(AiLimits limits) => new(Options.Create(limits), _clock);

    private static void Take(ProposalLimiter limiter, TenantId company)
    {
        var decision = limiter.TryAcquire(Guid.NewGuid(), company);
        Assert.Equal(LimitReason.None, decision.Reason);
        decision.Slot!.Dispose();
    }

    private sealed class MovableClock : TimeProvider
    {
        private DateTimeOffset _now = new(2026, 12, 14, 9, 0, 0, TimeSpan.Zero);

        public override DateTimeOffset GetUtcNow() => _now;

        public void Advance(TimeSpan by) => _now += by;
    }
}
