using ErpCore.Modules.Sales.Contracts;
using ErpCore.Modules.Sales.Domain;
using Microsoft.EntityFrameworkCore;

namespace ErpCore.Modules.Sales.Infrastructure;

/// <summary>The <c>IUnpostedSalesQuery</c>. Row-level security keeps every read inside the current company.</summary>
internal sealed class UnpostedSalesQuery(SalesDbContext db) : IUnpostedSalesQuery
{
    public async Task<UnpostedSalesInfo> HoldingAsync(
        Guid warehouseId,
        IReadOnlyCollection<Guid> productIds,
        int limit,
        CancellationToken cancellationToken)
    {
        var asked = productIds.ToArray();
        var drafts = db.Invoices.AsNoTracking()
            .Where(invoice => invoice.Status == InvoiceStatus.Draft
                && !invoice.DeletionMarked
                && invoice.WarehouseId == warehouseId
                && invoice.CreditKind != CreditKind.Price
                && db.InvoiceLines.Any(line => line.InvoiceId == invoice.Id && asked.Contains(line.ProductId)));
        var total = await drafts.CountAsync(cancellationToken);
        if (total == 0)
        {
            return new UnpostedSalesInfo(0, []);
        }

        var shown = await drafts
            .OrderByDescending(invoice => invoice.IssueDate)
            .ThenByDescending(invoice => invoice.CreatedAt)
            .ThenByDescending(invoice => invoice.Id)
            .Take(limit)
            .Select(invoice => new { invoice.Id, invoice.Kind, invoice.IssueDate, invoice.CustomerId })
            .ToListAsync(cancellationToken);
        var ids = shown.Select(draft => draft.Id).ToArray();
        var lines = await db.InvoiceLines.AsNoTracking()
            .Where(line => ids.Contains(line.InvoiceId) && asked.Contains(line.ProductId))
            .Select(line => new { line.InvoiceId, line.ProductId, line.Quantity })
            .ToListAsync(cancellationToken);
        var goods = lines.ToLookup(line => line.InvoiceId);

        return new UnpostedSalesInfo(total,
        [
            .. shown.Select(draft => new UnpostedSalesDocumentInfo(
                draft.Id.Value,
                draft.Kind == InvoiceKind.CreditNote ? SalesDocumentKinds.CreditNote : SalesDocumentKinds.Invoice,
                draft.IssueDate,
                draft.CustomerId,
                [
                    .. goods[draft.Id]
                        .GroupBy(line => line.ProductId)
                        .Select(product => new UnpostedSalesGoods(product.Key, product.Sum(line => line.Quantity)))
                        .OrderBy(product => product.ProductId),
                ])),
        ]);
    }
}
