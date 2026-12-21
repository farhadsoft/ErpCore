using ErpCore.Modules.Identity.Application;

namespace ErpCore.Modules.Identity.Tests;

/// <summary>
/// The expiry an invitee reads: the configured zone's wall clock in their language, else the company's, else Azerbaijani. Needs ICU and
/// time zone data; a host in invariant globalization mode cannot even create the culture.
/// </summary>
public sealed class InvitationExpiryTextTests
{
    private static readonly TimeZoneInfo Baku = TimeZoneInfo.FindSystemTimeZoneById("Asia/Baku");

    [Fact]
    public void The_expiry_is_written_on_the_Baku_clock_in_Azerbaijani()
    {
        // 20:30 UTC is 00:30 of the next day in Baku (UTC+4): the reader sees the 19th, not the 18th.
        var text = InvitationExpiryText.Format(
            new DateTimeOffset(2026, 12, 18, 20, 30, 0, TimeSpan.Zero),
            Baku,
            InvitationExpiryText.Culture(userCulture: null, companyCulture: null));

        Assert.Contains("19 dekabr 2026", text, StringComparison.Ordinal);
        Assert.Contains("00:30", text, StringComparison.Ordinal);
        Assert.DoesNotContain("18", text, StringComparison.Ordinal);
        Assert.EndsWith("(Asia/Baku)", text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("pl", "uk", "pl")]
    [InlineData(null, "uk", "uk")]
    [InlineData("", "uk", "uk")]
    [InlineData(null, null, "az")]
    [InlineData("", "", "az")]
    public void The_language_is_the_users_then_the_companys_then_Azerbaijani(string? user, string? company, string expected) =>
        Assert.Equal(expected, InvitationExpiryText.Culture(user, company).Name);

    [Fact]
    public void Another_language_writes_its_own_month_names()
    {
        var text = InvitationExpiryText.Format(
            new DateTimeOffset(2026, 12, 18, 8, 0, 0, TimeSpan.Zero),
            Baku,
            InvitationExpiryText.Culture(userCulture: "pl", companyCulture: null));

        Assert.Contains("18 grudnia 2026", text, StringComparison.Ordinal);
        Assert.Contains("12:00", text, StringComparison.Ordinal);
    }
}
