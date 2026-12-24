using ErpCore.Modules.Catalog.Contracts;
using ErpCore.Modules.Sales.Domain;
using Microsoft.EntityFrameworkCore;

namespace ErpCore.Modules.Sales.Infrastructure;

/// <summary>
/// A product is used by sales once it is on a posted invoice (a service has no stock movement, so this is its only record) or on an
/// open order, whose line keeps a quantity without a unit and may reserve stock. A draft invoice keeps its unit and is checked at posting.
/// </summary>
internal sealed class SalesProductUsage(SalesDbContext db) : IProductUsageQuery
{
    public async Task<bool> IsUsedAsync(Guid productId, CancellationToken cancellationToken) =>
        await db.InvoiceLines.AnyAsync(
            line => line.ProductId == productId
                && db.Invoices.Any(invoice => invoice.Id == line.InvoiceId && invoice.Status != InvoiceStatus.Draft),
            cancellationToken)
        || await db.OrderLines.AnyAsync(
            line => line.ProductId == productId
                && db.Orders.Any(order => order.Id == line.OrderId && order.Status == SalesOrderStatus.Draft),
            cancellationToken);
}
