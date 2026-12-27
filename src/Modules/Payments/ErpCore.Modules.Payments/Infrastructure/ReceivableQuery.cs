using ErpCore.Modules.Identity.Contracts;
using ErpCore.Modules.Payments.Contracts;
using ErpCore.Modules.Sales.Contracts;
using ErpCore.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace ErpCore.Modules.Payments.Infrastructure;

/// <summary>
/// The balance of one invoice, or of every open invoice and old debt at a date. The invoices come from Sales through its query contract
/// (architecture rule 3: no cross-schema join), the payments, refunds and advance money used are this module's own rows, and the
/// currency is the invoice's.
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

        var payments = db.Payments.AsNoTracking().Where(payment => payment.InvoiceId == invoiceId);
        var received = await payments.SumAsync(payment => payment.Amount, cancellationToken);

        // An undone payment and its undo cancel out in the sum, and neither is a document a refund has to wait for.
        var lastPayment = await payments
            .Where(payment => payment.ReversesPaymentId == null && !db.Payments.Any(undo => undo.ReversesPaymentId == payment.Id))
            .MaxAsync(payment => (DateOnly?)payment.PaymentDate, cancellationToken);

        // Advance money of the order that the invoice used pays it like a payment does.
        var applications = db.AdvanceApplications.AsNoTracking().Where(row => row.InvoiceId == invoiceId);
        received += await applications.SumAsync(row => row.Amount, cancellationToken);
        var lastApplication = await applications
            .Where(row => row.ReversesId == null && !db.AdvanceApplications.Any(back => back.ReversesId == row.Id))
            .MaxAsync(row => (DateOnly?)row.Date, cancellationToken);
        var refunds = db.Refunds.AsNoTracking().Where(refund => refund.InvoiceId == invoiceId);
        var givenBack = await refunds.SumAsync(refund => refund.Amount, cancellationToken);

        // Until its undo's date a refund still counts, so another one dated earlier would give the same money back twice in a past report.
        var lastRefundUndo = await refunds
            .Where(refund => refund.ReversesRefundId != null)
            .MaxAsync(refund => (DateOnly?)refund.RefundDate, cancellationToken);
        var paid = received - givenBack;

        var gross = invoice.Gross;
        var outstanding = gross.Amount - invoice.Credited.Amount - paid;

        // What the invoice owes the buyer, and never more than was paid: a second bound on money going out, should the credited total
        // ever exceed the invoice.
        var refundable = Math.Max(0m, Math.Min(-outstanding, paid));
        return new ReceivableInfo(
            invoice.InvoiceId,
            gross,
            invoice.Credited,
            new Money(paid, gross.Currency),
            new Money(outstanding, gross.Currency),
            new Money(refundable, gross.Currency),
            Later(Later(Later(lastPayment, lastApplication), invoice.LatestCreditNoteDate), lastRefundUndo));
    }

    private static DateOnly? Later(DateOnly? one, DateOnly? other) => one is null || other > one ? other : one;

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
        // the payments dated on or before it. An undo is a negative row with a date of its own: before that date the payment counts.
        var payments = await db.Payments.AsNoTracking()
            .Where(payment => payment.PaymentDate <= asOf)
            .ToListAsync(cancellationToken);
        var paid = payments
            .Where(payment => payment.InvoiceId != null)
            .GroupBy(payment => payment.InvoiceId!.Value)
            .ToDictionary(group => group.Key, group => group.Sum(payment => payment.Amount));
        var paidDebts = payments
            .Where(payment => payment.OpeningDebtId != null)
            .GroupBy(payment => payment.OpeningDebtId!.Value)
            .ToDictionary(group => group.Key, group => group.Sum(payment => payment.Amount));
        var applications = await db.AdvanceApplications.AsNoTracking()
            .Where(row => row.Date <= asOf)
            .ToListAsync(cancellationToken);
        var advanced = applications
            .GroupBy(row => row.InvoiceId)
            .ToDictionary(group => group.Key, group => group.Sum(row => row.Amount));
        var refunds = await db.Refunds.AsNoTracking()
            .Where(refund => refund.RefundDate <= asOf)
            .ToListAsync(cancellationToken);
        var givenBack = refunds
            .GroupBy(refund => refund.InvoiceId)
            .ToDictionary(group => group.Key, group => group.Sum(refund => refund.Amount));

        var items = new List<OpenReceivableItem>();
        foreach (var document in documents.Where(document => document.Kind == SalesDocumentKinds.Invoice))
        {
            var currency = new Currency(document.Currency);
            var creditedAmount = credited.GetValueOrDefault(document.Id);
            var paidAmount = paid.GetValueOrDefault(document.Id) + advanced.GetValueOrDefault(document.Id) - givenBack.GetValueOrDefault(document.Id);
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

        // A debt and the row that takes it back share one entry date, so a debt taken back owes nothing on any day. Payments made before
        // it was taken back were undone first; between the payment's date and the undo's it is a credit balance, as the ledger has it.
        var debts = await db.CustomerOpeningDebts.AsNoTracking()
            .Where(debt => debt.EntryDate <= asOf)
            .ToListAsync(cancellationToken);
        var reversed = debts.Where(debt => debt.ReversesDebtId is not null).Select(debt => debt.ReversesDebtId!.Value).ToHashSet();
        foreach (var debt in debts.Where(debt => debt.ReversesDebtId is null))
        {
            var currency = new Currency(debt.Currency);
            var owed = reversed.Contains(debt.Id) ? 0m : debt.Amount;
            var paidAmount = paidDebts.GetValueOrDefault(debt.Id);
            if (owed == paidAmount)
            {
                continue;
            }

            items.Add(new OpenReceivableItem(
                InvoiceId: null,
                debt.OldNumber,
                debt.CustomerId,
                debt.DocumentDate,
                debt.DueDate,
                ReceivableKinds.OpeningDebt,
                new Money(owed, currency),
                new Money(0m, currency),
                new Money(paidAmount, currency),
                new Money(owed - paidAmount, currency),
                debt.Id.Value));
        }

        return new ReceivablesAsOfReport(
            items,
            [.. payments.Select(payment => new OpenPayment(payment.Id.Value, payment.InvoiceId, payment.Amount, payment.OpeningDebtId?.Value))],
            [.. refunds.Select(refund => new OpenRefund(refund.Id.Value, refund.InvoiceId, refund.Amount))],
            [.. applications.Select(row => new OpenApplication(row.Id.Value, row.InvoiceId, row.Amount))],
            [.. debts.Select(debt => new OpenDebtRow(debt.Id.Value, debt.Amount))]);
    }
}
