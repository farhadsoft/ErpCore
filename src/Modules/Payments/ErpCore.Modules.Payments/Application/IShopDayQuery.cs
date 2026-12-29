using ErpCore.SharedKernel;

namespace ErpCore.Modules.Payments.Application;

/// <summary>What a cashier closing the day asks about invoices (decision 183).</summary>
internal interface IShopDayQuery
{
    /// <summary>
    /// The invoices one shop dated <paramref name="date"/> (yyyy-MM-dd, the company's today when null) that owe money now, newest
    /// number first. Refused for a shop that is not one of the member's.
    /// </summary>
    Task<Result<SoldUnpaid>> SoldUnpaidAsync(string? date, Guid warehouseId, CancellationToken cancellationToken);

    /// <summary>What is paid and left on the posted invoices among these, those of the member's shops only, in one batch.</summary>
    Task<IReadOnlyList<InvoiceBalance>> BalancesAsync(IReadOnlyCollection<Guid> invoiceIds, CancellationToken cancellationToken);
}

/// <summary>The invoices of one shop and day that owe money, and what they owe together in each currency.</summary>
internal sealed record SoldUnpaid(DateOnly Date, IReadOnlyList<Money> Totals, IReadOnlyList<SoldUnpaidInvoice> Invoices);

internal sealed record SoldUnpaidInvoice(
    Guid InvoiceId,
    string Number,
    Guid CustomerId,
    string CustomerName,
    Money Amount,
    decimal Outstanding);

/// <summary>One invoice's money, all in the invoice's currency: <see cref="Outstanding"/> is the gross less credit notes and what is paid.</summary>
internal sealed record InvoiceBalance(Guid InvoiceId, Money Gross, decimal Credited, decimal Paid, decimal Outstanding);
