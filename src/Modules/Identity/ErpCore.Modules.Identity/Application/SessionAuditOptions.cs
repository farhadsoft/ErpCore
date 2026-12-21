namespace ErpCore.Modules.Identity.Application;

/// <summary>
/// <c>Audit</c>: how the security events of a session are bounded. A refresh inside the dedupe window writes no second
/// row, so a host that refreshes on every request does not flood the trail, and a stranger guessing addresses from one client writes one row
/// per window. Checked when the host starts, so a value out of range
/// stops it instead of throwing at refresh time.
/// </summary>
internal sealed class SessionAuditOptions
{
    public const string Section = "Audit";

    public const int MinimumRefreshDedupeSeconds = 1;

    public const int MaximumRefreshDedupeSeconds = 86400;

    /// <summary>Seconds during which one user's refreshes in one company write at most one <c>token_refresh</c> row, 1 to 86400.</summary>
    public int RefreshDedupeSeconds { get; set; } = 300;

    /// <summary>
    /// Seconds during which failed sign-ins for addresses that have no account write at most one <c>login_failed</c> row per client
    /// address, 1 to 86400. Nobody is attacked through an unknown address, and the row says nothing more the second time; a known
    /// account's failures are never deduplicated.
    /// </summary>
    public int UnknownLoginDedupeSeconds { get; set; } = 300;
}
