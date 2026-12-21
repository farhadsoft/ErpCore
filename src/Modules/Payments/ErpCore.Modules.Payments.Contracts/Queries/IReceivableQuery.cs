using ErpCore.SharedKernel;

namespace ErpCore.Modules.Payments.Contracts;

/// <summary>What the invoices still owe: one invoice for a caller that has an id, all of them for the receivables report.</summary>
public interface IReceivableQuery
{
    Task<ReceivableInfo?> GetAsync(Guid invoiceId, CancellationToken cancellationToken);

    /// <summary>
    /// Every posted invoice issued on or before <paramref name="asOf"/> with its credit notes and payments up to that date, so the
    /// balance is what it was then. The payments are dated by <c>payment_date</c>, the day the money is allocated.
    /// </summary>
    Task<ReceivablesAsOfReport> OpenItemsAsync(DateOnly asOf, CancellationToken cancellationToken);
}

/// <summary>
/// The three parts of the balance, all in the company's base currency. <see cref="Outstanding"/> can go negative when a credit note
/// lands after the payment: the customer then has a credit balance (the approved plan's −24.60).
/// </summary>
public sealed record ReceivableInfo(
    Guid InvoiceId,
    Money Gross,
    Money Credited,
    Money Paid,
    Money Outstanding);

/// <summary>
/// One invoice's balance at a date, with the dates the report needs: the invoice is aged by <see cref="DueDate"/>, and its payments
/// and credit notes are the ones dated on or before the report's date. <see cref="Kind"/> is <c>invoice</c> or <c>credit_note</c>; a
/// credit note is not an open item of its own.
/// </summary>
public sealed record OpenReceivableItem(
    Guid InvoiceId,
    string? Number,
    Guid CustomerId,
    DateOnly IssueDate,
    DateOnly? DueDate,
    string Kind,
    Money Gross,
    Money Credited,
    Money Paid,
    Money Outstanding);

/// <summary>
/// The open items of a date and the payments dated on or before it. The payments are what the reconciliation compares with the ledger,
/// one by one, so a payment the ledger has not posted yet is pending rather than a difference.
/// </summary>
public sealed record ReceivablesAsOfReport(IReadOnlyList<OpenReceivableItem> Items, IReadOnlyList<OpenPayment> Payments);

/// <summary>One payment in scope of a date: what its invoice's balance already took off.</summary>
public sealed record OpenPayment(Guid Id, Guid InvoiceId, decimal Amount);
