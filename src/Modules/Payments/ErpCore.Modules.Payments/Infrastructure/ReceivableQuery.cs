using ErpCore.Modules.Identity.Contracts;
using ErpCore.Modules.Payments.Contracts;
using ErpCore.Modules.Sales.Contracts;
using ErpCore.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace ErpCore.Modules.Payments.Infrastructure;

/// <summary>
/// The balance of one invoice, or of every open invoice at a date. The invoices come from Sales through its query contract
/// (architecture rule 3: no cross-schema join), the payments are this module's own rows, and the currency is the invoice's.
/// </summary>
internal sealed class ReceivableQuery(PaymentsDbContext db, ISalesInvoiceQuery invoices) : IReceivableQuery
{
    public async Task<ReceivableInfo?> GetAsync(Guid invoiceId, CancellationToken cancellationToken)
    {
        var invoice = await invoices.GetAsync(invoiceId, cancellationToken);
        if (invoice is null)
        {
            return null;
        }

        var paid = await db.Payments.AsNoTracking()
            .Where(payment => payment.InvoiceId == invoiceId)
            .SumAsync(payment => payment.Amount, cancellationToken);

        var gross = invoice.Gross;
        var outstanding = gross.Amount - invoice.Credited.Amount - paid;
        return new ReceivableInfo(
            invoice.InvoiceId,
            gross,
            invoice.Credited,
            new Money(paid, gross.Currency),
            new Money(outstanding, gross.Currency));
    }

    public async Task<ReceivablesAsOfReport> OpenItemsAsync(DateOnly asOf, CancellationToken cancellationToken)
    {
        // Plan I: bound a report read so a runaway query is cancelled, not left holding a connection.
        db.Database.SetCommandTimeout(TimeSpan.FromSeconds(60));
        // Every posted document up to the date: the invoices to age, and the credit notes that reduced them.
        var documents = await invoices.PostedAsync(null, asOf, cancellationToken);
        var credited = documents
            .Where(document => document.Kind == SalesDocumentKinds.CreditNote && document.CorrectsInvoiceId is not null)
            .GroupBy(document => document.CorrectsInvoiceId!.Value)
            .ToDictionary(group => group.Key, group => group.Sum(document => document.Gross));

        // The payment date is the allocation date: a payment names one invoice and is never reassigned, so the balance at a date is
        // the payments dated on or before it.
        var payments = await db.Payments.AsNoTracking()
            .Where(payment => payment.PaymentDate <= asOf)
            .ToListAsync(cancellationToken);
        var paid = payments
            .GroupBy(payment => payment.InvoiceId)
            .ToDictionary(group => group.Key, group => group.Sum(payment => payment.Amount));

        var items = new List<OpenReceivableItem>();
        foreach (var document in documents.Where(document => document.Kind == SalesDocumentKinds.Invoice))
        {
            var currency = new Currency(document.Currency);
            var creditedAmount = credited.GetValueOrDefault(document.Id);
            var paidAmount = paid.GetValueOrDefault(document.Id);
            var outstanding = document.Gross - creditedAmount - paidAmount;
            if (outstanding == 0m)
            {
                // Settled before the date: not an open item, and not a credit balance either.
                continue;
            }

            items.Add(new OpenReceivableItem(
                document.Id,
                document.Number,
                document.CustomerId,
                document.IssueDate,
                document.DueDate,
                document.Kind,
                new Money(document.Gross, currency),
                new Money(creditedAmount, currency),
                new Money(paidAmount, currency),
                new Money(outstanding, currency)));
        }

        return new ReceivablesAsOfReport(
            items,
            [.. payments.Select(payment => new OpenPayment(payment.Id.Value, payment.InvoiceId, payment.Amount))]);
    }
}
