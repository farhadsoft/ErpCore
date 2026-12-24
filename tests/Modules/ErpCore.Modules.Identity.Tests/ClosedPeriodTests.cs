using ErpCore.Modules.Identity.Contracts;

namespace ErpCore.Modules.Identity.Tests;

/// <summary>The one rule of "closed until" (GH #786): the day itself and every day before it are closed, the next day is open.</summary>
public sealed class ClosedPeriodTests
{
    private static readonly DateOnly Until = new(2026, 11, 30);

    private static readonly LockedClosingDate Closed = new(Until);

    [Theory]
    [InlineData(2026, 11, 29)]
    [InlineData(2026, 11, 30)]
    public void A_date_on_or_before_the_closing_day_is_refused(int year, int month, int day)
    {
        var refusal = ClosedPeriod.Refusal(new DateOnly(year, month, day), Closed, "/issueDate");

        Assert.NotNull(refusal);
        Assert.Equal("identity.period_closed", refusal.Code);
        Assert.Equal("2026-11-30", refusal.Extensions!["closedUntil"]);
        Assert.Equal(["/issueDate"], refusal.Fields!.Keys);
    }

    [Fact]
    public void The_day_after_the_closing_day_is_open_and_so_is_every_day_of_a_company_that_closed_nothing()
    {
        Assert.Null(ClosedPeriod.Refusal(Until.AddDays(1), Closed));
        Assert.Null(ClosedPeriod.Refusal(new DateOnly(2000, 1, 1), new LockedClosingDate(null)));
    }

    [Fact]
    public void A_date_the_client_never_sent_names_no_field()
    {
        var refusal = ClosedPeriod.Refusal(Until, Closed);

        Assert.NotNull(refusal);
        Assert.True(refusal.Fields is null or { Count: 0 });
    }
}
