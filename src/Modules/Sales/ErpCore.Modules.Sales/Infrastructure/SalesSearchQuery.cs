using ErpCore.Infrastructure.Authorization;
using ErpCore.Infrastructure.Records;
using ErpCore.Modules.Sales.Contracts;
using ErpCore.Modules.Sales.Domain;
using Microsoft.EntityFrameworkCore;

namespace ErpCore.Modules.Sales.Infrastructure;

/// <summary>The <c>ISalesSearchQuery</c>: orders, invoices and credit notes for the global search.</summary>
internal sealed class SalesSearchQuery(SalesDbContext db, IDataScope dataScope) : ISalesSearchQuery
{
    public async Task<IReadOnlyList<SalesSearchHit>> OrdersAsync(SalesSearch search, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(search);
        var patterns = LikePattern.ContainsWords(search.Text);
        var named = search.Customers.ToList();
        var orders = db.Orders.AsNoTracking().Where(order => named.Contains(order.CustomerId)
            || patterns.All(pattern => EF.Functions.Like(LikePattern.Folded(order.Number), pattern)));

        var scope = await dataScope.GetAsync(cancellationToken);
        if (scope.IsRestricted)
        {
            var shops = scope.WarehouseIds.ToList();
            orders = orders.Where(order => order.WarehouseId != null && shops.Contains(order.WarehouseId.Value));
        }

        var found = await orders
            .OrderByDescending(order => order.Id)
            .Take(search.Limit)
            .Select(order => new { order.Id, order.Number, order.OrderDate, order.CustomerId })
            .ToListAsync(cancellationToken);
        return [.. found.Select(order => new SalesSearchHit(order.Id.Value, order.Number, order.OrderDate, order.CustomerId, null))];
    }

    public Task<IReadOnlyList<SalesSearchHit>> InvoicesAsync(SalesSearch search, CancellationToken cancellationToken) =>
        DocumentsAsync(InvoiceKind.Invoice, search, cancellationToken);

    public Task<IReadOnlyList<SalesSearchHit>> CreditNotesAsync(SalesSearch search, CancellationToken cancellationToken) =>
        DocumentsAsync(InvoiceKind.CreditNote, search, cancellationToken);

    private async Task<IReadOnlyList<SalesSearchHit>> DocumentsAsync(
        InvoiceKind kind,
        SalesSearch search,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(search);
        var patterns = LikePattern.ContainsWords(search.Text);
        var named = search.Customers.ToList();
        var invoices = db.Invoices.AsNoTracking().Where(invoice => invoice.Kind == kind
            && (named.Contains(invoice.CustomerId)
                || patterns.All(pattern => EF.Functions.Like(EF.Property<string>(invoice, SalesDbContext.SearchNumber), pattern))
                || patterns.All(pattern => EF.Functions.Like(EF.Property<string>(invoice, SalesDbContext.SearchBuyer), pattern))));

        var scope = await dataScope.GetAsync(cancellationToken);
        if (scope.IsRestricted)
        {
            var shops = scope.WarehouseIds.ToList();
            invoices = invoices.Where(invoice => shops.Contains(invoice.WarehouseId));
        }

        // Most recently created first (version-7 GUIDs order by creation), not by issue date or posting.
        // The ids first, from the search index alone, then the rows: the index filters only when nothing else is asked of it.
        var ids = await invoices
            .OrderByDescending(invoice => invoice.Id)
            .Take(search.Limit)
            .Select(invoice => invoice.Id)
            .ToListAsync(cancellationToken);
        var found = await db.Invoices.AsNoTracking()
            .Where(invoice => ids.Contains(invoice.Id))
            .OrderByDescending(invoice => invoice.Id)
            .Select(invoice => new { invoice.Id, invoice.Number, invoice.IssueDate, invoice.CustomerId, invoice.BuyerName })
            .ToListAsync(cancellationToken);
        return
        [
            .. found.Select(invoice =>
                new SalesSearchHit(invoice.Id.Value, invoice.Number, invoice.IssueDate, invoice.CustomerId, invoice.BuyerName)),
        ];
    }
}
