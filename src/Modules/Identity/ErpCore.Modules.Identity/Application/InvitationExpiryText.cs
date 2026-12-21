using System.Globalization;

namespace ErpCore.Modules.Identity.Application;

/// <summary>
/// The expiry of an invitation as the invitee reads it, in the email and on the invitations page: the wall clock of
/// <c>Identity:Invitations:DefaultTimeZone</c>, written the way the reader's language writes a date. The language is the user's own,
/// else the company's, else <see cref="FallbackCulture"/>.
/// </summary>
internal static class InvitationExpiryText
{
    public const string FallbackCulture = "az";

    /// <summary>
    /// The culture to write the date in. Neither a user nor a company has a language setting yet, so every caller passes
    /// none today and gets <see cref="FallbackCulture"/>.
    /// </summary>
    public static CultureInfo Culture(string? userCulture, string? companyCulture) =>
        CultureInfo.GetCultureInfo(
            !string.IsNullOrEmpty(userCulture) ? userCulture
            : !string.IsNullOrEmpty(companyCulture) ? companyCulture
            : FallbackCulture);

    /// <summary>The culture's long date and short time on the zone's clock, followed by the zone, so nobody reads it as their own.</summary>
    public static string Format(DateTimeOffset expiresAt, TimeZoneInfo zone, CultureInfo culture)
    {
        ArgumentNullException.ThrowIfNull(zone);
        ArgumentNullException.ThrowIfNull(culture);

        return string.Create(culture, $"{TimeZoneInfo.ConvertTime(expiresAt, zone):f} ({zone.Id})");
    }
}
