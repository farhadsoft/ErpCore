using ErpCore.SharedKernel;

namespace ErpCore.Modules.Ledger.Domain;

/// <summary>
/// One side of an entry on one account: exactly one of <paramref name="Debit"/> and <paramref name="Credit"/> is non-zero, and both are
/// in the entry's single <paramref name="Currency"/>. The record is immutable and maps to one row, so nothing can change a posted line.
/// </summary>
internal sealed record JournalLine(AccountCode Account, decimal Debit, decimal Credit, Currency Currency)
{
    public static JournalLine DebitOf(AccountCode account, decimal amount, Currency currency) => new(account, amount, 0m, currency);

    public static JournalLine CreditOf(AccountCode account, decimal amount, Currency currency) => new(account, 0m, amount, currency);

    /// <summary>The line with its sides swapped: how a reversal mirrors an entry.</summary>
    public JournalLine Mirror() => new(Account, Credit, Debit, Currency);

    public Money DebitMoney => new(Debit, Currency);

    public Money CreditMoney => new(Credit, Currency);
}
