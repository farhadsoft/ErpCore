using ErpCore.SharedKernel;

namespace ErpCore.Modules.Payments.Application;

/// <summary>
/// One till. <see cref="WarehouseId"/> and <see cref="Name"/> are null for cash recorded without a shop. <see cref="StartDate"/> is null
/// until its opening cash is entered, and <see cref="HasMoney"/> says whether any cash was ever recorded in it.
/// </summary>
internal sealed record TillView(Guid? WarehouseId, string? Name, bool Active, DateOnly? StartDate, decimal Balance, bool HasMoney);

/// <summary>
/// The tills the member may see. <see cref="Total"/> is what they add up to and <see cref="BookBalance"/> what the ledger's cash account
/// says; both are the whole company's, so a member limited to some shops gets neither.
/// </summary>
internal sealed record TillList(IReadOnlyList<TillView> Rows, decimal? Total, decimal? BookBalance, string Currency);

/// <summary>Which till a day is asked for: one shop's, the cash of no shop, or all of them.</summary>
internal readonly record struct TillChoice(Guid? WarehouseId, bool NoShop);

/// <summary>
/// One day of a till. The start holds an opening dated today, because an opening is what was there when the day began; <see cref="Now"/> is
/// the start and the lines after it. <see cref="Transfers"/> and <see cref="OwnerMoney"/> are what came in less what went out. <see cref="WaitingCount"/> rows are not in the books yet and move the till by <see cref="WaitingAmount"/>.
/// </summary>
internal sealed record TillDay(
    DateOnly Date,
    decimal Start,
    decimal Sales,
    decimal Returned,
    decimal AdvancesIn,
    decimal AdvancesBack,
    decimal Expenses,
    decimal Transfers,
    decimal OwnerMoney,
    decimal SupplierPayments,
    decimal Now,
    int WaitingCount,
    decimal WaitingAmount,
    string Currency);

/// <summary>What is in the tills: always summed from the rows, never stored.</summary>
internal interface ITillService
{
    Task<Result<TillList>> ListAsync(CancellationToken cancellationToken);

    Task<Result<TillDay>> TodayAsync(TillChoice choice, CancellationToken cancellationToken);
}
