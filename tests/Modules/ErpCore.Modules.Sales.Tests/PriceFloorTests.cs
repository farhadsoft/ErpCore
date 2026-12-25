using System.Globalization;
using ErpCore.Modules.Sales.Domain;
using ErpCore.SharedKernel;

namespace ErpCore.Modules.Sales.Tests;

/// <summary>The arithmetic of a member's lowest selling price: what passes, what is shown, and which line was already there.</summary>
public sealed class PriceFloorTests
{
    private static readonly Guid Tea = Guid.NewGuid();

    private static readonly Guid Coffee = Guid.NewGuid();

    [Theory]
    [InlineData("90", "0", "100", "10", true)]
    [InlineData("89.9999", "0", "100", "10", false)]
    [InlineData("100", "10", "100", "10", true)]
    [InlineData("100", "10.01", "100", "10", false)]
    [InlineData("200", "55", "100", "10", true)]
    [InlineData("200", "55.01", "100", "10", false)]
    [InlineData("0", "0", "0", "0", true)]
    [InlineData("0", "0", "100", "100", true)]
    [InlineData("0.0001", "100", "100", "99.99", false)]
    public void The_price_after_the_discount_is_not_below_the_list_price_less_the_limit(
        string unitPrice, string discount, string listPrice, string limit, bool allowed) =>
        Assert.Equal(allowed, PriceFloor.Allows(D(unitPrice), D(discount), D(listPrice), D(limit)));

    [Fact]
    public void A_price_no_column_holds_is_not_too_low_and_does_not_overflow() =>
        Assert.True(PriceFloor.Allows(decimal.MaxValue, 0m, 100m, 0m));

    [Theory]
    [InlineData("10.00004", "10.0000")]
    [InlineData("10.00005", "10.0001")]
    [InlineData("-0.00001", "-0.00001")]
    public void A_price_is_compared_as_it_is_stored(string value, string stored) => Assert.Equal(D(stored), PriceFloor.Stored(D(value)));

    [Theory]
    [InlineData("10.004", "10.00")]
    [InlineData("10.005", "10.01")]
    [InlineData("100.001", "100.001")]
    [InlineData("-0.001", "-0.001")]
    public void A_discount_is_compared_as_it_is_stored_and_never_rounded_into_range(string value, string stored) =>
        Assert.Equal(D(stored), PriceFloor.StoredDiscount(D(value)));

    [Theory]
    [InlineData("100", "10", "90")]
    [InlineData("9.9999", "33.33", "6.667")]
    [InlineData("0.0001", "50", "0.0001")]
    [InlineData("0", "10", "0")]
    public void The_lowest_price_shown_is_rounded_up_and_passes(string listPrice, string limit, string lowest)
    {
        Assert.Equal(D(lowest), PriceFloor.Lowest(D(listPrice), D(limit)));
        Assert.True(PriceFloor.Allows(D(lowest), 0m, D(listPrice), D(limit)));
    }

    [Fact]
    public void A_line_is_kept_only_with_the_same_product_price_and_discount_and_no_more_of_it()
    {
        PricedLine[] stored = [new(Tea, 5m, 50m, 10m)];

        Assert.Equal([true], PriceFloor.Kept([new(Tea, 5m, 50m, 10m)], stored));
        Assert.Equal([true], PriceFloor.Kept([new(Tea, 4m, 50m, 10m)], stored));
        Assert.Equal([false], PriceFloor.Kept([new(Tea, 5.0001m, 50m, 10m)], stored));
        Assert.Equal([false], PriceFloor.Kept([new(Coffee, 5m, 50m, 10m)], stored));
        Assert.Equal([false], PriceFloor.Kept([new(Tea, 5m, 49m, 10m)], stored));
        Assert.Equal([false], PriceFloor.Kept([new(Tea, 5m, 50m, 11m)], stored));
        Assert.Equal([false], PriceFloor.Kept([new(Tea, 5m, 50m, 10m)], []));
    }

    [Fact]
    public void A_stored_line_answers_for_one_line_whatever_their_order()
    {
        Assert.Equal([true, false], PriceFloor.Kept([new(Tea, 5m, 50m, 0m), new(Tea, 5m, 50m, 0m)], [new(Tea, 5m, 50m, 0m)]));

        // The small line must not use up the large one.
        Assert.Equal(
            [true, true],
            PriceFloor.Kept([new(Tea, 1m, 50m, 0m), new(Tea, 9m, 50m, 0m)], [new(Tea, 9m, 50m, 0m), new(Tea, 1m, 50m, 0m)]));
    }

    [Theory]
    [InlineData("2027-03-10", "2027-03-09T21:00:00Z", false)] // 01:00 on the 10th in Baku
    [InlineData("2027-03-10", "2027-03-09T19:00:00Z", true)] // 23:00 on the 9th
    [InlineData("2027-03-10", "0001-01-01T00:00:00Z", true)] // saved before the time was recorded
    [InlineData("2027-03-09", "2027-03-01T10:00:00Z", false)] // another day's document has its own rules
    [InlineData("2027-03-11", "2027-03-01T10:00:00Z", false)]
    public void A_document_is_written_ahead_when_it_is_dated_today_and_was_saved_on_an_earlier_day(string date, string savedAt, bool expected)
    {
        var now = Instant("2027-03-10T08:00:00Z");

        Assert.Equal(expected, PriceFloor.WrittenAhead(DateOnly.Parse(date, CultureInfo.InvariantCulture), Instant(savedAt), now, "Asia/Baku"));
    }

    [Fact]
    public void No_time_at_all_is_an_earlier_day_in_every_zone() =>
        Assert.All(CompanyTime.Zones, zone => Assert.True(PriceFloor.WrittenAhead(new DateOnly(2027, 3, 10), DateTimeOffset.MinValue, Instant("2027-03-10T12:00:00Z"), zone)));

    private static DateTimeOffset Instant(string value) => DateTimeOffset.Parse(value, CultureInfo.InvariantCulture);

    private static decimal D(string value) => decimal.Parse(value, CultureInfo.InvariantCulture);
}
