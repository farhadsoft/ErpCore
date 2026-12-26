namespace ErpCore.Modules.Payments.Contracts;

/// <summary>
/// The day from which the company keeps its money and supplier debts here. Inventory asks before it posts a goods receipt, after it took
/// the company's closing date lock: the date is only set under that lock held alone, so the answer stays true until the receipt commits.
/// </summary>
public interface IMoneyStartQuery
{
    /// <summary>The start of that day is the starting point; null while the company has not set one, and then nothing is refused.</summary>
    Task<DateOnly?> CompanyStartAsync(CancellationToken cancellationToken);
}

/// <summary>The refusal of a row dated before the start; every module that asks answers with the same code.</summary>
public static class MoneyStart
{
    public const string Code = "payments.before_start_date";
}
