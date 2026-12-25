using ErpCore.Modules.Catalog.Contracts;
using ErpCore.Modules.Sales.Contracts;
using ErpCore.Modules.Sales.Domain;
using Microsoft.EntityFrameworkCore;

namespace ErpCore.Modules.Sales.Infrastructure;

/// <summary>
/// The <c>IReservationQuery</c>: what the open orders, and the draft invoices made from them, hold back. An open order reserves, in
/// its own warehouse, what is not yet on an invoice made from it, whatever warehouse that invoice sells from; the draft invoice
/// reserves in its warehouse until posting, when the goods have left. A deletion mark releases what the marked document holds (a
/// marked invoice gives its quantity back to the order). Row-level security keeps every read inside the current company.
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
        var openOrders = db.Orders.AsNoTracking()
            .Where(order => order.Status == SalesOrderStatus.Draft && !order.DeletionMarked);
        if (warehouseId is { } orderWarehouse)
        {
            openOrders = openOrders.Where(order => order.WarehouseId == orderWarehouse);
        }

        var ordered = await (from line in db.OrderLines.AsNoTracking()
                             join order in openOrders on line.OrderId equals order.Id
                             group line.Quantity by new { OrderId = order.Id, order.WarehouseId, line.ProductId }
                             into rows
                             select new { rows.Key.OrderId, rows.Key.WarehouseId, rows.Key.ProductId, Quantity = rows.Sum() })
            .ToListAsync(cancellationToken);

        // What is already on an invoice of an open order, draft or posted: the order no longer holds it. The excepted draft counts
        // here too, its quantity has left the order.
        var sold = await (from line in db.InvoiceLines.AsNoTracking()
                          join invoice in db.Invoices.AsNoTracking() on line.InvoiceId equals invoice.Id
                          where invoice.Kind == InvoiceKind.Invoice
                              && !invoice.DeletionMarked
                              && openOrders.Any(order => order.Id == invoice.OrderId)
                          group line.Quantity by new { invoice.OrderId, line.ProductId }
                          into rows
                          select new { rows.Key.OrderId, rows.Key.ProductId, Quantity = rows.Sum() })
            .ToListAsync(cancellationToken);
        var soldByOrder = sold.ToDictionary(row => (row.OrderId!.Value, row.ProductId), row => row.Quantity);

        // Never below zero: an invoice may hold more than its order asked for, and that frees nothing of another order.
        var orderRows = ordered
            .Select(row => new
            {
                row.WarehouseId,
                row.ProductId,
                Quantity = Math.Max(0m, row.Quantity - soldByOrder.GetValueOrDefault((row.OrderId, row.ProductId))),
            })
            .Where(row => row.Quantity != 0m)
            .ToList();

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
