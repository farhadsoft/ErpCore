using ErpCore.SharedKernel;

namespace ErpCore.Modules.Payments.Contracts;

/// <summary>What the invoices still owe: one invoice for a caller that has an id, all of them for the receivables report.</summary>
public interface IReceivableQuery
{
    Task<ReceivableInfo?> GetAsync(Guid invoiceId, CancellationToken cancellationToken);

    /// <summary>
    /// Every posted invoice issued on or before <paramref name="asOf"/> with its credit notes, payments, advance money used and refunds
    /// up to that date, so the balance is what it was then. A payment is dated by <c>payment_date</c>, the day the money is allocated, a
    /// refund by <c>refund_date</c> and an advance by the day the invoice used it. An old debt that stands is an open item from its entry
    /// date on, the company's start date.
    /// </summary>
    Task<ReceivablesAsOfReport> OpenItemsAsync(DateOnly asOf, CancellationToken cancellationToken);

    /// <summary>What the open items of <see cref="OpenItemsAsync"/> that are owed to the company add up to, without the items themselves.</summary>
    Task<ReceivableTotals> TotalsAsOfAsync(DateOnly asOf, CancellationToken cancellationToken);
}

/// <summary>
/// What customers owe at a date and the part of it past its due date (the issue date without one). A customer's credit balance is not
/// taken off: only items with something left to pay count.
/// </summary>
public sealed record ReceivableTotals(decimal Open, decimal Overdue);

/// <summary>
/// The three parts of the balance, all in the company's base currency. <see cref="Paid"/> is net: payments and the order's advance money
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

/// <summary>
/// One invoice's balance at a date, with the dates the report needs: the invoice is aged by <see cref="DueDate"/>, and its payments,
/// advances used and credit notes are the ones dated on or before the report's date. <see cref="Kind"/> is <c>invoice</c> or
/// <c>credit_note</c>; a credit note is not an open item of its own. An old debt is of <see cref="ReceivableKinds.OpeningDebt"/>: it has
/// <see cref="OpeningDebtId"/> and no <see cref="InvoiceId"/> (exactly one of the two is set), its number is the old document's and its
/// issue date that document's date.
/// </summary>
public sealed record OpenReceivableItem(
    Guid? InvoiceId,
    string? Number,
    Guid CustomerId,
    DateOnly IssueDate,
    DateOnly? DueDate,
    string Kind,
    Money Gross,
    Money Credited,
    Money Paid,
    Money Outstanding,
    Guid? OpeningDebtId = null);

/// <summary>The kind of an open item that is not a sales document.</summary>
public static class ReceivableKinds
{
    public const string OpeningDebt = "opening_debt";
}

/// <summary>
/// The open items of a date and the payments, refunds, advances used and old debts dated on or before it. Those are what the reconciliation compares
/// with the ledger, one by one, so a row the ledger has not posted yet is pending rather than a difference.
/// </summary>
public sealed record ReceivablesAsOfReport(
    IReadOnlyList<OpenReceivableItem> Items,
    IReadOnlyList<OpenPayment> Payments,
    IReadOnlyList<OpenRefund> Refunds,
    IReadOnlyList<OpenApplication> Applications,
    IReadOnlyList<OpenDebtRow> Debts);

/// <summary>One payment in scope of a date: what the balance of its invoice, or of its old debt, already took off.</summary>
public sealed record OpenPayment(Guid Id, Guid? InvoiceId, decimal Amount, Guid? OpeningDebtId = null);

/// <summary>One refund in scope of a date; the amount is positive, and its invoice's balance already added it back.</summary>
public sealed record OpenRefund(Guid Id, Guid InvoiceId, decimal Amount);

/// <summary>Advance money one invoice used, in scope of a date: its balance already took it off. The row that takes a use back is negative.</summary>
public sealed record OpenApplication(Guid Id, Guid InvoiceId, decimal Amount);

/// <summary>One row of an old debt in scope of a date; the row that takes a debt back has a negative amount.</summary>
public sealed record OpenDebtRow(Guid Id, decimal Amount);
