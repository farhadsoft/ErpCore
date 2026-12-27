using ErpCore.Modules.Identity.Contracts;
using ErpCore.Modules.Parties.Contracts;
using ErpCore.Modules.Payments.Application;
using ErpCore.Modules.Sales.Contracts;
using Microsoft.EntityFrameworkCore;

namespace ErpCore.Modules.Payments.Infrastructure;

/// <summary>
/// A retail buyer's invoice is paid in full when it is posted (ERPCO-512), so one can owe only after money on it was taken back: a
/// payment undone, or the use of an order's money. Only those invoices are read, never the whole history of sales.
/// </summary>
internal sealed class UnpaidRetailQuery(
    PaymentsDbContext db,
    ReceivableQuery receivables,
    ISalesInvoiceQuery invoices,
    IPartyQuery parties,
    ITenantProfileQuery profiles) : IUnpaidRetailQuery
{
    public async Task<UnpaidRetail> ListAsync(Guid? warehouseId, CancellationToken cancellationToken)
    {
        var profile = await profiles.GetCurrentAsync(cancellationToken)
            ?? throw new InvalidOperationException("No company is selected.");

        var takenBack = await db.Payments.AsNoTracking()
            .Where(payment => payment.ReversesPaymentId != null && payment.InvoiceId != null)
            .Select(payment => payment.InvoiceId!.Value)
            .Union(db.AdvanceApplications.Where(row => row.ReversesId != null).Select(row => row.InvoiceId))
            .ToListAsync(cancellationToken);
        var posted = (await invoices.GetManyAsync(takenBack, cancellationToken))
            .Where(invoice => warehouseId is null || invoice.WarehouseId == warehouseId)
            .ToList();
        var retail = await parties.RetailBuyersAmongAsync([.. posted.Select(invoice => invoice.CustomerId).Distinct()], cancellationToken);
        var sold = posted.Where(invoice => retail.Contains(invoice.CustomerId)).ToList();
        var paid = await receivables.PaidAsync([.. sold.Select(invoice => invoice.InvoiceId)], cancellationToken);

        var owing = sold
            .Select(invoice => new UnpaidRetailInvoice(
                invoice.InvoiceId,
                invoice.Number,
                invoice.Gross.Amount - invoice.Credited.Amount - paid.GetValueOrDefault(invoice.InvoiceId)))
            .Where(invoice => invoice.Outstanding > 0m)
            .OrderBy(invoice => invoice.Number, StringComparer.Ordinal)
            .ToList();
        return new UnpaidRetail(profile.BaseCurrency.Code, owing.Sum(invoice => invoice.Outstanding), owing);
    }
}
