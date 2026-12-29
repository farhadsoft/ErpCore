using ErpCore.SharedKernel;

namespace ErpCore.Modules.Reporting.Application;

/// <summary>
/// The home page's figures, worked out once for everybody who asks at the same moment for the same company with an equal
/// <see cref="DashboardQuery"/>.
/// </summary>
internal interface ISharedDashboard
{
    /// <summary>
    /// The figures. The caller has checked that the reader may see what <paramref name="query"/> includes. A reader who leaves stops
    /// nobody else's calculation; it stops when the last one has left.
    /// Fails with <c>app.report_busy</c> when the company already has too many different calculations running or waiting.
    /// </summary>
    Task<Result<DashboardView>> GetAsync(TenantId company, DashboardQuery query, CancellationToken cancellationToken);
}
