using ErpCore.Infrastructure.Records;
using ErpCore.Modules.Sales.Contracts;
using ErpCore.Modules.Sales.Domain;
using ErpCore.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace ErpCore.Modules.Sales.Infrastructure;

/// <summary>
/// The <c>ISalesInvoiceQuery</c>: one invoice's balance for the payments module, and the posted document rows the reports aggregate
/// without reading the <c>sales</c> schema themselves (architecture rule 3).
/// </summary>
internal sealed class SalesInvoiceQuery(SalesDbContext db) : ISalesInvoiceQuery
{
    public async Task<InvoiceBalanceInfo?> GetAsync(Guid invoiceId, CancellationToken cancellationToken)
    {
        var id = new InvoiceId(invoiceId);
        var invoice = await db.Invoices.AsNoTracking()
            .FirstOrDefaultAsync(
                entity => entity.Id == id && entity.Kind == InvoiceKind.Invoice && entity.Status == InvoiceStatus.Posted,
                cancellationToken);
        if (invoice is null)
        {
            return null;
        }

        // One read, so the sum and the latest date always speak of the same notes.
        var notes = await db.Invoices.AsNoTracking()
            .Where(note => note.CorrectsInvoiceId == id
                && note.Kind == InvoiceKind.CreditNote
                && note.Status == InvoiceStatus.Posted)
            .Select(note => new { note.GrossAmount, note.IssueDate })
            .ToListAsync(cancellationToken);
        var currency = new Currency(invoice.Currency);
        return new InvoiceBalanceInfo(
            invoice.Id.Value,
            invoice.Number!,
            invoice.CustomerId,
            new Money(invoice.GrossAmount, currency),
            new Money(notes.Sum(note => note.GrossAmount), currency),
            notes.Max(note => (DateOnly?)note.IssueDate),
            invoice.WarehouseId == Guid.Empty ? null : invoice.WarehouseId);
    }

    public async Task<IReadOnlyList<PostedDocumentInfo>> PostedAsync(
        DateOnly? from,
        DateOnly? until,
        CancellationToken cancellationToken)
    {
        // Plan I: bound a report read so a runaway query is cancelled, not left holding a connection.
        db.Database.SetCommandTimeout(TimeSpan.FromSeconds(60));
        var query = db.Invoices.AsNoTracking().Where(invoice => invoice.Status == InvoiceStatus.Posted);
        if (from is { } start)
        {
            query = query.Where(invoice => invoice.IssueDate >= start);
        }

        if (until is { } end)
        {
            query = query.Where(invoice => invoice.IssueDate <= end);
        }

        var documents = await query
            .OrderBy(invoice => invoice.IssueDate)
            .ThenBy(invoice => invoice.Id)
            .ToListAsync(cancellationToken);

        return [.. documents.Select(document => new PostedDocumentInfo(
            document.Id.Value,
            document.Kind == InvoiceKind.CreditNote ? SalesDocumentKinds.CreditNote : SalesDocumentKinds.Invoice,
            document.CorrectsInvoiceId?.Value,
            document.Number,
            document.CustomerId,
            document.IssueDate,
            document.DueDate,
            document.Currency,
            document.NetAmount,
            document.VatAmount,
            document.GrossAmount))];
    }

    public async Task<IReadOnlyList<PostedLineInfo>> PostedLinesAsync(
        DateOnly? from,
        DateOnly? until,
        IReadOnlyCollection<Guid>? warehouseIds,
        CancellationToken cancellationToken)
    {
        // Plan I: bound a report read so a runaway query is cancelled, not left holding a connection.
        db.Database.SetCommandTimeout(TimeSpan.FromSeconds(60));
        var query = from line in db.InvoiceLines.AsNoTracking()
                    join invoice in db.Invoices.AsNoTracking() on line.InvoiceId equals invoice.Id
                    join corrected in db.Invoices.AsNoTracking() on invoice.CorrectsInvoiceId equals (InvoiceId?)corrected.Id into originals
                    from original in originals.DefaultIfEmpty()
                    where invoice.Status == InvoiceStatus.Posted
                    select new
                    {
                        line,
                        invoice.Kind,
                        invoice.CreditKind,
                        invoice.CustomerId,
                        invoice.IssueDate,
                        InvoiceId = invoice.Id,
                        invoice.Currency,
                        invoice.WarehouseId,
                        invoice.SaleDate,
                        OriginalSaleDate = original == null ? (DateOnly?)null : original.SaleDate,
                    };

        if (from is { } start)
        {
            query = query.Where(row => row.IssueDate >= start);
        }

        if (until is { } end)
        {
            query = query.Where(row => row.IssueDate <= end);
        }

        if (warehouseIds is not null)
        {
            var shops = warehouseIds.ToArray();
            query = query.Where(row => shops.Contains(row.WarehouseId));
        }

        var rows = await query
            .OrderBy(row => row.IssueDate)
            .ThenBy(row => row.InvoiceId)
            .ThenBy(row => row.line.LineNo)
            .ToListAsync(cancellationToken);

        return [.. rows.Select(row => new PostedLineInfo(
            row.InvoiceId.Value,
            row.Kind == InvoiceKind.CreditNote ? SalesDocumentKinds.CreditNote : SalesDocumentKinds.Invoice,
            row.CustomerId,
            row.IssueDate,
            row.line.ProductId,
            row.line.ProductName,
            // A price change lowers the money of what was sold, not the amount sold; its line quantity is what was still on
            // the invoice, so a report summing sold or returned units reads zero for it.
            row.CreditKind == CreditKind.Price ? 0m : row.line.Quantity,
            row.line.VatRateCode,
            row.line.NetAmount,
            row.line.VatAmount,
            row.line.GrossAmount,
            row.Currency,
            row.line.UnitCode,
            row.WarehouseId == Guid.Empty ? null : row.WarehouseId,
            row.SaleDate,
            row.OriginalSaleDate,
            row.line.ProductKind))];
    }

    public async Task<IReadOnlySet<Guid>> InWarehousesAsync(
        IReadOnlyCollection<Guid> invoiceIds,
        IReadOnlyCollection<Guid> warehouseIds,
        CancellationToken cancellationToken)
    {
        if (invoiceIds.Count == 0 || warehouseIds.Count == 0)
        {
            return new HashSet<Guid>();
        }

        var ids = invoiceIds.Select(id => new InvoiceId(id)).ToArray();
        var shops = warehouseIds.ToArray();
        var found = await db.Invoices.AsNoTracking()
            .Where(invoice => ids.Contains(invoice.Id) && shops.Contains(invoice.WarehouseId))
            .Select(invoice => invoice.Id)
            .ToListAsync(cancellationToken);
        return found.Select(id => id.Value).ToHashSet();
    }

    public async Task<IReadOnlyList<DocumentSearchHit>> SearchByNumberAsync(
        string text,
        int limit,
        IReadOnlyCollection<Guid>? warehouseIds,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(text);
        var pattern = LikePattern.Contains(text.Trim());

        // Most recently created first (version-7 GUIDs order by creation), not by issue date or posting.
        var numbered = db.Invoices
            .AsNoTracking()
            .Where(invoice => invoice.Number != null && EF.Functions.ILike(invoice.Number, pattern, "\\"));

        // Before the limit, so a member's own hits are not crowded out by another shop's.
        if (warehouseIds is not null)
        {
            var shops = warehouseIds.ToArray();
            numbered = numbered.Where(invoice => shops.Contains(invoice.WarehouseId));
        }

        var documents = await numbered
            .OrderByDescending(invoice => invoice.Id)
            .Take(limit)
            .Select(invoice => new { invoice.Id, invoice.Kind, invoice.Number, invoice.IssueDate, invoice.CustomerId, invoice.BuyerName })
            .ToListAsync(cancellationToken);
        return
        [
            .. documents.Select(document => new DocumentSearchHit(
                document.Id.Value,
                document.Kind == InvoiceKind.CreditNote ? SalesDocumentKinds.CreditNote : SalesDocumentKinds.Invoice,
                document.Number!,
                document.IssueDate,
                document.CustomerId,
                document.BuyerName)),
        ];
    }
}
