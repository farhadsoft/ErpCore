using ErpCore.Modules.Catalog.Contracts;
using ErpCore.Modules.Sales.Contracts;
using ErpCore.Modules.Sales.Domain;
using Microsoft.EntityFrameworkCore;

namespace ErpCore.Modules.Sales.Infrastructure;

/// <summary>
/// The <c>IReservationQuery</c>: what the open orders, and the draft invoices made from them, hold back. An order line
/// reserves while the order is a draft; invoicing moves the reservation to the draft invoice (the order is then "invoiced"), and
/// posting the invoice ends it, because the goods have left. A deletion mark on either document releases it. Row-level security keeps
/// every read inside the current company.
/// </summary>
internal sealed class ReservationQuery(SalesDbContext db, IProductQuery products) : IReservationQuery
{
    public Task<IReadOnlyList<ReservationInfo>> ReservedAsync(CancellationToken cancellationToken) =>
        ReservedAsync(exceptInvoice: null, warehouseId: null, cancellationToken);

    /// <summary>
    /// The reservations, optionally without the draft invoice <paramref name="exceptInvoice"/> (its own lines are what it asks about,
    /// not what others hold) and optionally only in <paramref name="warehouseId"/>.
    /// </summary>
    public async Task<IReadOnlyList<ReservationInfo>> ReservedAsync(
        InvoiceId? exceptInvoice,
        Guid? warehouseId,
        CancellationToken cancellationToken)
    {
        var ordered = from line in db.OrderLines.AsNoTracking()
                      join order in db.Orders.AsNoTracking() on line.OrderId equals order.Id
                      where order.Status == SalesOrderStatus.Draft && !order.DeletionMarked
                      select new { order.WarehouseId, line.ProductId, line.Quantity };
        if (warehouseId is { } orderWarehouse)
        {
            ordered = ordered.Where(row => row.WarehouseId == orderWarehouse);
        }

        var orderRows = await ordered
            .GroupBy(row => new { row.WarehouseId, row.ProductId })
            .Select(group => new { group.Key.WarehouseId, group.Key.ProductId, Quantity = group.Sum(row => row.Quantity) })
            .ToListAsync(cancellationToken);

        // An invoice line knows its product kind (snapshotted when it was priced); an order line does not, so Catalog says which are goods.
        var invoiced = from line in db.InvoiceLines.AsNoTracking()
                       join invoice in db.Invoices.AsNoTracking() on line.InvoiceId equals invoice.Id
                       where invoice.Kind == InvoiceKind.Invoice
                           && invoice.Status == InvoiceStatus.Draft
                           && invoice.OrderId != null
                           && !invoice.DeletionMarked
                           && line.ProductKind == ProductKinds.Goods
                       select new { invoice.Id, invoice.WarehouseId, line.ProductId, line.Quantity };
        if (exceptInvoice is { } except)
        {
            invoiced = invoiced.Where(row => row.Id != except);
        }

        if (warehouseId is { } invoiceWarehouse)
        {
            invoiced = invoiced.Where(row => row.WarehouseId == invoiceWarehouse);
        }

        var invoiceRows = await invoiced
            .GroupBy(row => new { row.WarehouseId, row.ProductId })
            .Select(group => new { group.Key.WarehouseId, group.Key.ProductId, Quantity = group.Sum(row => row.Quantity) })
            .ToListAsync(cancellationToken);

        var kinds = await products.GetKindsAsync([.. orderRows.Select(row => row.ProductId).Distinct()], cancellationToken);
        return
        [
            .. orderRows
                .Where(row => kinds.GetValueOrDefault(row.ProductId) == ProductKinds.Goods)
                .Select(row => new ReservationInfo(row.WarehouseId, row.ProductId, row.Quantity))
                .Concat(invoiceRows.Select(row => new ReservationInfo(row.WarehouseId, row.ProductId, row.Quantity)))
                .GroupBy(row => (row.WarehouseId, row.ProductId))
                .Select(group => new ReservationInfo(group.Key.WarehouseId, group.Key.ProductId, group.Sum(row => row.Quantity)))
                .Where(row => row.Quantity != 0m)
                .OrderBy(row => row.WarehouseId)
                .ThenBy(row => row.ProductId),
        ];
    }
}
