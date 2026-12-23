using ErpCore.SharedKernel;

namespace ErpCore.Modules.Identity.Contracts;

/// <summary>The date it is for the current company (GH #53): every date a server rule takes from the clock is this one.</summary>
public static class CompanyDates
{
    /// <summary>
    /// The calendar date of the clock's instant in the current company's time zone. With no company selected it is the UTC date: there
    /// is no company whose date it could be.
    /// </summary>
    public static async Task<DateOnly> TodayAsync(
        this ITenantProfileQuery profiles,
        IClock clock,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(profiles);
        ArgumentNullException.ThrowIfNull(clock);
        var profile = await profiles.GetCurrentAsync(cancellationToken);
        return CompanyTime.Today(clock.UtcNow, profile?.TimeZone ?? CompanyTime.Utc);
    }
}
