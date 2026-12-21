namespace ErpCore.Modules.Identity.Application;

/// <summary>
/// <c>Identity:Invitations</c>: how long an invitation stays acceptable, and the time zone its expiry is written in. One value for the
/// whole instance; a per-company expiry and a per-company time zone are still to come. Checked when the host starts, so a value out
/// of range or an unknown zone stops it instead of producing invitations nobody can accept or read.
/// </summary>
internal sealed class InvitationOptions
{
    public const string Section = "Identity:Invitations";

    public const int MinimumExpiryDays = 1;

    public const int MaximumExpiryDays = 30;

    /// <summary>Days from sending (or sending again) to expiry, 1 to 30.</summary>
    public int ExpiryDays { get; set; } = 14;

    public TimeSpan Lifetime => TimeSpan.FromDays(ExpiryDays);

    public const int MaximumPerCompanyPerDay = 10_000;

    public const int MaximumRecipientCooldownMinutes = 7 * 24 * 60;

    /// <summary>
    /// Invitations one company may email in a rolling 24 hours, 1 to 10000: each address whose invitation was sent, sent again or
    /// re-sent after a withdrawal in that window counts once.
    /// </summary>
    public int PerCompanyPerDay { get; set; } = 50;

    /// <summary>Minutes before one company may email the same address again (a resend or a new invitation), 1 to 10080.</summary>
    public int RecipientCooldownMinutes { get; set; } = 60;

    public TimeSpan RecipientCooldown => TimeSpan.FromMinutes(RecipientCooldownMinutes);

    /// <summary>The IANA time zone the expiry date is written in, in the email and on the invitations page.</summary>
    public string DefaultTimeZone { get; set; } = "Asia/Baku";

    /// <summary>Whether <see cref="DefaultTimeZone"/> is an IANA id this host's time zone data knows; a Windows id is refused.</summary>
    public bool HasKnownTimeZone =>
        TimeZoneInfo.TryFindSystemTimeZoneById(DefaultTimeZone, out var zone) && zone.HasIanaId;

    public TimeZoneInfo TimeZone => TimeZoneInfo.FindSystemTimeZoneById(DefaultTimeZone);
}
