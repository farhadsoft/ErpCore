using ErpCore.Modules.Ledger.Contracts;
using ErpCore.Modules.Sales.Contracts;
using ErpCore.Modules.Sales.Domain;
using Microsoft.EntityFrameworkCore;

namespace ErpCore.Modules.Sales.Infrastructure;

/// <summary>The posted invoices and credit notes the journal should have. One worth nothing that moved no cost posts nothing.</summary>
internal sealed class SalesJournalDue(SalesDbContext db) : IJournalDueQuery
{
    public async Task<IReadOnlyList<JournalDue>> DueAsync(DateTimeOffset? from, DateTimeOffset before, CancellationToken cancellationToken)
    {
        // Plan I: bound the read so a runaway query is cancelled, not left holding a connection.
        db.Database.SetCommandTimeout(TimeSpan.FromSeconds(60));
        var documents = await db.Invoices.AsNoTracking()
            .Where(invoice => invoice.Status == InvoiceStatus.Posted
                && invoice.PostedAt < before
                && (from == null || invoice.PostedAt >= from)
                && (invoice.CostAmount != 0m
                    || invoice.GrossAmount != 0m
                    || db.InvoiceLines.Any(line => line.InvoiceId == invoice.Id && (line.NetAmount != 0m || line.VatAmount != 0m))))
            .Select(invoice => new { invoice.Id, invoice.Kind, invoice.PostedAt, invoice.Number })
            .ToListAsync(cancellationToken);
        return [.. documents.Select(document => document.Kind == InvoiceKind.CreditNote
            ? new JournalDue(
                typeof(SalesCreditNotePosted), LedgerSourceTypes.SalesCreditNote, document.Id.Value, document.PostedAt!.Value, document.Number)
            : new JournalDue(
                typeof(SalesInvoicePosted), LedgerSourceTypes.SalesInvoice, document.Id.Value, document.PostedAt!.Value, document.Number))];
    }
}
