using ErpCore.SharedKernel;

namespace ErpCore.Modules.Payments.Application;

/// <summary>The money checks of a month end: what the documents say beside what the journal says (ERPCO-952).</summary>
internal interface IMonthEndMoneyQuery
{
    Task<Result<MonthEndMoney>> ReadAsync(CalendarMonth month, CancellationToken cancellationToken);
}

/// <summary>
/// Checks 5 to 7 of the month end guide, and what is to be looked at before the month is closed: the tills the program has below zero
/// on its last day, and the month's till counts that did not agree (decision 222).
/// </summary>
internal sealed record MonthEndMoney(
    CalendarMonth Month,
    string Currency,
    IReadOnlyList<MonthEndMoneyCheck> Checks,
    IReadOnlyList<MonthEndTill> TillsBelowZero,
    MonthEndCounts Counts);

/// <summary>A till below zero; no shop and no name for the cash of no shop.</summary>
internal sealed record MonthEndTill(Guid? WarehouseId, string? WarehouseName, decimal Balance);

/// <summary><see cref="Total"/> counts every till count of the month, <see cref="Differing"/> holds those that did not agree.</summary>
internal sealed record MonthEndCounts(int Total, IReadOnlyList<MonthEndCount> Differing);

/// <summary>One count that did not agree, with its reason when one was given.</summary>
internal sealed record MonthEndCount(
    Guid Id,
    Guid? WarehouseId,
    string? WarehouseName,
    DateOnly Date,
    decimal Counted,
    decimal Expected,
    string? Reason)
{
    public decimal Difference => Counted - Expected;
}

/// <summary><see cref="Documents"/> counts every document, booked or not: one the journal does not have is the difference.</summary>
internal sealed record MonthEndMoneyCheck(int Number, string Key, decimal Documents, decimal Journal)
{
    public decimal Difference => Documents - Journal;

    public bool Matches => Difference == 0m;
}
