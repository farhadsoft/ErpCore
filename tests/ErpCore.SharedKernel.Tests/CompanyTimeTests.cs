using ErpCore.SharedKernel;

namespace ErpCore.SharedKernel.Tests;

public sealed class CompanyTimeTests
{
    [Theory]
    [InlineData("AZ", "Asia/Baku")]
    [InlineData("UA", "Europe/Kyiv")]
    [InlineData("PL", "Europe/Warsaw")]
    [InlineData("DE", "Europe/Berlin")]
    [InlineData("FR", "UTC")]
    public void A_company_with_no_zone_has_its_countrys(string country, string zone) =>
        Assert.Equal(zone, CompanyTime.Effective(country, null));

    [Theory]
    [InlineData("America/New_York")]
    [InlineData("asia/baku")]
    [InlineData("Azerbaijan Standard Time")]
    [InlineData("")]
    public void A_stored_zone_outside_the_list_gives_the_countrys(string stored)
    {
        Assert.False(CompanyTime.IsSupported(stored));
        Assert.Equal("Europe/Warsaw", CompanyTime.Effective("PL", stored));
        Assert.Throws<ArgumentException>(() => CompanyTime.Today(DateTimeOffset.UnixEpoch, stored));
    }

    [Fact]
    public void A_stored_zone_wins_over_the_countrys() => Assert.Equal("Asia/Baku", CompanyTime.Effective("PL", "Asia/Baku"));

    // One minute each side of local midnight, winter and summer: a fixed offset gets one season wrong.
    [Theory]
    [InlineData("Europe/Warsaw", "2027-01-14T22:59:00Z", "2027-01-14")]
    [InlineData("Europe/Warsaw", "2027-01-14T23:01:00Z", "2027-01-15")]
    [InlineData("Europe/Warsaw", "2027-07-14T21:59:00Z", "2027-07-14")]
    [InlineData("Europe/Warsaw", "2027-07-14T22:01:00Z", "2027-07-15")]
    [InlineData("Europe/Berlin", "2027-07-14T22:01:00Z", "2027-07-15")]
    [InlineData("Europe/Kyiv", "2027-01-14T21:59:00Z", "2027-01-14")]
    [InlineData("Europe/Kyiv", "2027-01-14T22:01:00Z", "2027-01-15")]
    [InlineData("Europe/Kyiv", "2027-07-14T20:59:00Z", "2027-07-14")]
    [InlineData("Europe/Kyiv", "2027-07-14T21:01:00Z", "2027-07-15")]
    [InlineData("Asia/Baku", "2026-12-31T19:59:00Z", "2026-12-31")]
    [InlineData("Asia/Baku", "2026-12-31T20:01:00Z", "2027-01-01")]
    [InlineData("UTC", "2026-12-31T23:59:00Z", "2026-12-31")]
    public void Today_is_the_date_in_the_zone(string zone, string instant, string date) =>
        Assert.Equal(
            DateOnly.Parse(date, System.Globalization.CultureInfo.InvariantCulture),
            CompanyTime.Today(DateTimeOffset.Parse(instant, System.Globalization.CultureInfo.InvariantCulture), zone));

    [Theory]
    [InlineData("Europe/Warsaw", "2027-01-15", "2027-01-14T23:00:00Z")]
    [InlineData("Europe/Kyiv", "2027-07-15", "2027-07-14T21:00:00Z")]
    [InlineData("Asia/Baku", "2027-01-01", "2026-12-31T20:00:00Z")]
    [InlineData("UTC", "2027-01-01", "2027-01-01T00:00:00Z")]
    public void A_day_starts_at_local_midnight(string zone, string date, string instant)
    {
        var start = CompanyTime.StartOfDayUtc(DateOnly.Parse(date, System.Globalization.CultureInfo.InvariantCulture), zone);

        Assert.Equal(DateTimeOffset.Parse(instant, System.Globalization.CultureInfo.InvariantCulture), start);
        Assert.Equal(TimeSpan.Zero, start.Offset);
    }

    [Fact]
    public void The_host_knows_every_zone() => CompanyTime.EnsureAllKnown();
}
