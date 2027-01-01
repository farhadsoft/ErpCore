using ErpCore.SharedKernel;

namespace ErpCore.Modules.Reporting.Application;

/// <summary>Which figures the caller may see; the endpoint asks the permissions, the report does not.</summary>
internal sealed record MonthEndQuery(CalendarMonth Month, bool IncludeStockValue, bool IncludeReceivables, bool IncludeSales);

/// <summary>Checks 1 to 4 of the month end guide (ERPCO-952); Payments has 5 to 7.</summary>
internal sealed record MonthEndView(CalendarMonth Month, string Currency, IReadOnlyList<MonthEndCheck> Checks);

/// <summary>
/// One check. <see cref="Sides"/> is null when the caller may not see the figure.
/// </summary>
internal sealed record MonthEndCheck(int Number, string Key, MonthEndSides? Sides);

/// <summary><see cref="Documents"/> counts every document, booked or not: one the journal does not have is the difference.</summary>
internal sealed record MonthEndSides(decimal Documents, decimal Journal)
{
    public decimal Difference => Documents - Journal;

    public bool Matches => Difference == 0m;
}
