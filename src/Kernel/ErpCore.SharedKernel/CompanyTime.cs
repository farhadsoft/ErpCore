namespace ErpCore.SharedKernel;

/// <summary>
/// The calendar of a company (GH #53): the closed list of time zones a company may use and the calendar date an instant has in one
/// of them. Every zone is at or ahead of UTC. A zone is matched exactly against the list before the system is asked for it.
/// </summary>
public static class CompanyTime
{
    public const string Utc = "UTC";

    /// <summary>The zones a company may choose: those of the four first countries, and UTC.</summary>
    public static IReadOnlyList<string> Zones { get; } = ["Asia/Baku", "Europe/Kyiv", "Europe/Warsaw", "Europe/Berlin", Utc];

    public static bool IsSupported(string? zone) => zone is not null && Zones.Contains(zone, StringComparer.Ordinal);

    /// <summary>The zone of a company that set none: its country's, and UTC for any other country.</summary>
    public static string DefaultZone(string countryCode) => countryCode switch
    {
        "AZ" => "Asia/Baku",
        "UA" => "Europe/Kyiv",
        "PL" => "Europe/Warsaw",
        "DE" => "Europe/Berlin",
        _ => Utc,
    };

    /// <summary>The stored zone, or the country's default when the company stored none or one outside the list.</summary>
    public static string Effective(string countryCode, string? stored) =>
        IsSupported(stored) ? stored! : DefaultZone(countryCode);

    /// <summary>The calendar date of the instant in the zone.</summary>
    public static DateOnly Today(DateTimeOffset instant, string zone) =>
        DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(instant, Find(zone)).DateTime);

    /// <summary>The instant, in UTC, at which the date begins in the zone. None of the zones changes its clocks at midnight.</summary>
    public static DateTimeOffset StartOfDayUtc(DateOnly date, string zone) =>
        new(TimeZoneInfo.ConvertTimeToUtc(date.ToDateTime(TimeOnly.MinValue, DateTimeKind.Unspecified), Find(zone)), TimeSpan.Zero);

    /// <summary>Throws when the host has no data for one of the zones, so that it fails at start-up and not on a document.</summary>
    public static void EnsureAllKnown()
    {
        foreach (var zone in Zones)
        {
            _ = TimeZoneInfo.FindSystemTimeZoneById(zone);
        }
    }

    private static TimeZoneInfo Find(string zone) => IsSupported(zone)
        ? TimeZoneInfo.FindSystemTimeZoneById(zone)
        : throw new ArgumentException("Not one of the company time zones.", nameof(zone));
}
