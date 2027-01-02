using ErpCore.SharedKernel;

namespace ErpCore.Modules.Payments.Contracts;

/// <summary>What the invoices still owe: one invoice for a caller that has an id, all of them for the receivables report.</summary>
public interface IReceivableQuery
{
    Task<ReceivableInfo?> GetAsync(Guid invoiceId, CancellationToken cancellationToken);

    /// <summary>
    /// The money of one <paramref name="kind"/> dated on or before <paramref name="asOf"/>, in no order: with the invoices themselves
    /// (Sales' own query) the balance is what it was then. A payment is dated by <c>payment_date</c>, the day the money is allocated, a
    /// refund by <c>refund_date</c> and an advance by the day the invoice used it. A row taken back is followed by one of its own with
    /// the opposite amount. The rows come as they are read, so that a reader who adds them up never holds them all.
    /// </summary>
    IAsyncEnumerable<ReceivableMoney> MoneyAsync(ReceivableMoneyKind kind, DateOnly asOf, CancellationToken cancellationToken);

    /// <summary>The old debts that stand from <paramref name="asOf"/> or before, and the rows that take one back.</summary>
    Task<IReadOnlyList<OpeningDebtInfo>> OpeningDebtsAsync(DateOnly asOf, CancellationToken cancellationToken);

    /// <summary>
    /// What each customer's advances from the old program still hold at the end of <paramref name="asOf"/>, one row per customer, none that
    /// holds nothing. They belong to no shop, and they are never taken off what the customer owes.
    /// </summary>
    Task<IReadOnlyList<OpeningAdvancesHeld>> OpeningAdvancesAsync(DateOnly asOf, CancellationToken cancellationToken);

    /// <summary>What the invoices and old debts still owed to the company at a date add up to.</summary>
    Task<ReceivableTotals> TotalsAsOfAsync(DateOnly asOf, CancellationToken cancellationToken);
}

/// <summary>
/// What customers owe at a date and the part of it past its due date (the issue date without one). A customer's credit balance is not
/// taken off: only items with something left to pay count.
/// </summary>
public sealed record ReceivableTotals(decimal Open, decimal Overdue);

/// <summary>
/// The three parts of the balance, all in the company's base currency. <see cref="Paid"/> is net: payments and the advance money
/// used on the invoice, less what was given back. <see cref="Outstanding"/> can go negative when a credit note lands after the payment:
/// the customer then has a credit balance (the approved plan's −24.60). <see cref="Refundable"/> is the most that may be given back now,
/// never below zero, and <see cref="LatestDocumentDate"/> is the latest date among its payments, advances used, credit notes and undone
/// refunds (the undo's date), or null when it has none.
/// </summary>
public sealed record ReceivableInfo(
    Guid InvoiceId,
    Money Gross,
    Money Credited,
    Money Paid,
    Money Outstanding,
    Money Refundable,
    DateOnly? LatestDocumentDate);

/// <summary>The money that changes what an invoice or an old debt still owes.</summary>
public enum ReceivableMoneyKind
{
    Payment,

    /// <summary>Advance money used on an invoice: its order's, or an old advance's of its customer.</summary>
    AdvanceUsed,
    Refund,
}

/// <summary>
/// One row of money. <see cref="Amount"/> is what it takes off the debt: negative for a refund and for a payment or use taken back. A
/// payment names an invoice or an old debt, and money of the other kinds always an invoice.
/// </summary>
public readonly record struct ReceivableMoney(Guid Id, Guid? InvoiceId, Guid? OpeningDebtId, decimal Amount);

/// <summary>What a customer paid before the program and no invoice has used yet; <see cref="Amount"/> is positive.</summary>
public sealed record OpeningAdvancesHeld(Guid CustomerId, decimal Amount);

/// <summary>
/// One row of an old debt. The row that takes a debt back has an id of its own, the <see cref="DebtId"/> of the debt, the same dates and
/// the opposite amount, so a debt taken back adds up to nothing on any day. <see cref="Due"/> is the old document's date without a due
/// date.
/// </summary>
public sealed record OpeningDebtInfo(Guid Id, Guid DebtId, Guid CustomerId, DateOnly Due, string Currency, decimal Amount);
