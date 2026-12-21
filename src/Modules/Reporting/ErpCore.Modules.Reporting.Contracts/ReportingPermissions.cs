namespace ErpCore.Modules.Reporting.Contracts;

/// <summary>
/// Reading the reports: each one names the data it shows, and <see cref="Export"/> is the separate permission that turns a report the
/// caller may already read into a file. The dashboard is its own permission so a role can have the home page without a report.
/// </summary>
public static class ReportingPermissions
{
    public const string SalesReport = "reporting.sales";

    public const string StockReport = "reporting.stock";

    public const string ReceivablesReport = "reporting.receivables";

    public const string Dashboard = "reporting.dashboard";

    /// <summary>Downloading a report as CSV or Excel. Always held together with the report's own permission, never alone.</summary>
    public const string Export = "reporting.export";

    public static IReadOnlyList<string> All { get; } = [SalesReport, StockReport, ReceivablesReport, Dashboard, Export];
}
