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
    public async Task<IReadOnlyList<ReservationInfo>> ReservedAsync(CancellationToken cancellationToken) =>
    [
        .. (await HeldAsync(exceptInvoice: null, warehouseId: null, cancellationToken))
            .GroupBy(row => (row.WarehouseId, row.ProductId))
            .Select(group => new ReservationInfo(group.Key.WarehouseId, group.Key.ProductId, group.Sum(row => row.Quantity)))
            .OrderBy(row => row.WarehouseId)
            .ThenBy(row => row.ProductId),
    ];

    /// <summary>
    /// The reservations by warehouse, product and value of its characteristic, optionally without the draft invoice
    /// <paramref name="exceptInvoice"/> (its own lines are what it asks about, not what others hold) and optionally only in
    /// <paramref name="warehouseId"/>.
    /// </summary>
    public async Task<IReadOnlyList<HeldQuantity>> HeldAsync(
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

        var orderRows = (await OpenLinesAsync(db, openOrders, cancellationToken))
            .Select(row => row.Held)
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
                       select new { invoice.Id, invoice.WarehouseId, line.ProductId, line.CharacteristicId, line.Quantity };
        if (exceptInvoice is { } except)
        {
            invoiced = invoiced.Where(row => row.Id != except);
        }

        if (warehouseId is { } invoiceWarehouse)
        {
            invoiced = invoiced.Where(row => row.WarehouseId == invoiceWarehouse);
        }

        var invoiceRows = await invoiced
            .GroupBy(row => new { row.WarehouseId, row.ProductId, row.CharacteristicId })
            .Select(group => new { group.Key.WarehouseId, group.Key.ProductId, group.Key.CharacteristicId, Quantity = group.Sum(row => row.Quantity) })
            .ToListAsync(cancellationToken);

        var kinds = await products.GetKindsAsync([.. orderRows.Select(row => row.ProductId).Distinct()], cancellationToken);
        return
        [
            .. orderRows
                .Where(row => kinds.GetValueOrDefault(row.ProductId) == ProductKinds.Goods)
                .Concat(invoiceRows.Select(row => new HeldQuantity(row.WarehouseId, row.ProductId, row.CharacteristicId, row.Quantity)))
                .GroupBy(row => (row.WarehouseId, row.ProductId, row.CharacteristicId))
                .Select(group => new HeldQuantity(
                    group.Key.WarehouseId, group.Key.ProductId, group.Key.CharacteristicId, group.Sum(row => row.Quantity)))
                .Where(row => row.Quantity != 0m),
        ];
    }

    /// <summary>
    /// Every line of <paramref name="openOrders"/>, in line order, with what is still to be sold of it, which may be nothing. The one
    /// place that says what is open on many orders at once.
    /// </summary>
    internal static async Task<IReadOnlyList<(SalesOrderId OrderId, HeldQuantity Held)>> OpenLinesAsync(
        SalesDbContext db,
        IQueryable<SalesOrder> openOrders,
        CancellationToken cancellationToken)
    {
        var ordered = await (from line in db.OrderLines.AsNoTracking()
                             join order in openOrders on line.OrderId equals order.Id
                             orderby line.LineNo
                             select new
                             {
                                 OrderId = order.Id,
                                 order.WarehouseId,
                                 line.Id,
                                 line.ProductId,
                                 line.CharacteristicId,
                                 line.Quantity,
                                 line.UnitPrice,
                                 line.DiscountPercent,
                             })
            .ToListAsync(cancellationToken);

        // What is already on an invoice of an open order, draft or posted: the order no longer holds it. The excepted draft counts
        // here too, its quantity has left the order.
        var sold = await (from line in db.InvoiceLines.AsNoTracking()
                          join invoice in db.Invoices.AsNoTracking() on line.InvoiceId equals invoice.Id
                          where invoice.Kind == InvoiceKind.Invoice
                              && !invoice.DeletionMarked
                              && openOrders.Any(order => order.Id == invoice.OrderId)
                          orderby line.LineNo
                          select new
                          {
                              invoice.OrderId,
                              InvoiceId = invoice.Id,
                              invoice.Status,
                              invoice.PostedAt,
                              line.ProductId,
                              line.CharacteristicId,
                              line.Quantity,
                              line.UnitPrice,
                              line.DiscountPercent,
                          })
            .ToListAsync(cancellationToken);
        var soldByOrder = sold.ToLookup(row => row.OrderId!.Value);

        // What is left is matched exactly as the order screen matches it, invoice after invoice, so what is reserved of a value is
        // what the screen shows open for it. A line never goes below zero: an invoice may hold more than its order asked for, and
        // that frees nothing of another order.
        return ordered
            .GroupBy(row => row.OrderId)
            .SelectMany(order =>
            {
                var open = OrderMatching.Open(
                    [.. order.Select(row => new OrderedPiece(
                        row.Id.Value, row.ProductId, row.Quantity, row.UnitPrice, row.DiscountPercent, row.CharacteristicId))],
                    soldByOrder[order.Key]
                        .GroupBy(row => (row.InvoiceId, row.Status, row.PostedAt))
                        .OrderBy(invoice => invoice.Key.Status == InvoiceStatus.Posted ? 0 : 1)
                        .ThenBy(invoice => invoice.Key.PostedAt)
                        .ThenBy(invoice => invoice.Key.InvoiceId)
                        .Select(invoice => (IReadOnlyList<SoldPiece>)[.. invoice.Select(row =>
                            new SoldPiece(
                            row.ProductId, row.Quantity, row.UnitPrice, row.DiscountPercent, row.CharacteristicId))]));
                return order.Select(row =>
                    (order.Key, new HeldQuantity(row.WarehouseId, row.ProductId, row.CharacteristicId, open[row.Id.Value])));
            })
            .ToList();
    }
}

/// <summary>What is reserved of one product, or of one value of its characteristic, in one warehouse.</summary>
internal sealed record HeldQuantity(Guid? WarehouseId, Guid ProductId, Guid? CharacteristicId, decimal Quantity);
