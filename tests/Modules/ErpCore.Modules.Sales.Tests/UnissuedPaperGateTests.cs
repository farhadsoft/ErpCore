using ErpCore.Modules.Sales.Infrastructure;
using ErpCore.SharedKernel;
using Microsoft.Extensions.Options;

namespace ErpCore.Modules.Sales.Tests;

/// <summary>ERPCO-913: draft previews and simple forms are drawn one at a time and limited per company and minute.</summary>
public sealed class UnissuedPaperGateTests
{
    private static readonly TenantId Acme = TenantId.New();
    private static readonly TenantId Beta = TenantId.New();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task One_is_drawn_at_a_time_and_the_next_waits_for_its_turn()
    {
        using var gate = Gate(new UnissuedPaperOptions());

        var first = await gate.EnterAsync(Acme, Ct);
        var second = gate.EnterAsync(Beta, Ct);
        Assert.False(second.IsCompleted);

        first.Value.Dispose();
        (await second).Value.Dispose();
    }

    [Fact]
    public async Task A_company_over_its_minute_is_refused_and_another_is_not()
    {
        using var gate = Gate(new UnissuedPaperOptions { PerCompanyPerMinute = 2 });
        (await gate.EnterAsync(Acme, Ct)).Value.Dispose();
        (await gate.EnterAsync(Acme, Ct)).Value.Dispose();

        var refused = await gate.EnterAsync(Acme, Ct);

        Assert.Equal("sales.print_rate_limited", refused.Error!.Code);
        Assert.InRange(Assert.IsType<int>(refused.Error.Extensions![UnissuedPaperGate.RetryAfter]), 1, 60);
        (await gate.EnterAsync(Beta, Ct)).Value.Dispose();
    }

    [Fact]
    public async Task A_company_that_holds_its_places_is_refused_at_once_and_another_still_waits()
    {
        using var gate = Gate(new UnissuedPaperOptions { WaitingPerCompany = 1 });
        var first = await gate.EnterAsync(Acme, Ct);
        var second = gate.EnterAsync(Acme, Ct);

        var third = gate.EnterAsync(Acme, Ct);
        var other = gate.EnterAsync(Beta, Ct);

        Assert.True(third.IsCompleted);
        Assert.Equal("sales.print_busy", (await third).Error!.Code);
        Assert.False(other.IsCompleted);
        first.Value.Dispose();
        (await second).Value.Dispose();
        (await other).Value.Dispose();
    }

    private static UnissuedPaperGate Gate(UnissuedPaperOptions options) => new(Options.Create(options));
}
