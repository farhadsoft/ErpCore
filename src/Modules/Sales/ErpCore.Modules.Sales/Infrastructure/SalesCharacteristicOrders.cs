using ErpCore.Modules.Catalog.Contracts;
using ErpCore.Modules.Sales.Domain;
using Microsoft.EntityFrameworkCore;

namespace ErpCore.Modules.Sales.Infrastructure;

/// <summary>
/// The <c>ICharacteristicOrderQuery</c>: the open orders that still have something to sell on a line naming a value. What counts is
/// the open quantity, as the order screen shows it, not the order's state: a part invoiced order whose named lines are all on
/// invoices, draft or posted, holds nothing back. An order marked for deletion holds nothing back either. Row-level security keeps
/// every read inside the current company.
/// </summary>
internal sealed class SalesCharacteristicOrders(SalesDbContext db) : ICharacteristicOrderQuery
{
    public async Task<IReadOnlyList<string>> NamingAsync(Guid? productId, int take, CancellationToken cancellationToken)
    {
        var lines = db.OrderLines.Where(line => line.CharacteristicId != null);
        if (productId is { } product)
        {
            lines = lines.Where(line => line.ProductId == product);
        }

        // Only a draft order has anything open: it reads invoiced as soon as everything on it is on invoices.
        var orders = db.Orders.AsNoTracking()
            .Where(order => order.Status == SalesOrderStatus.Draft && !order.DeletionMarked)
            .Where(order => lines.Any(line => line.OrderId == order.Id));

        var naming = (await ReservationQuery.OpenLinesAsync(db, orders, cancellationToken))
            .Where(row => row.Held.Quantity > 0m
                && row.Held.CharacteristicId != null
                && (productId is null || row.Held.ProductId == productId))
            .Select(row => row.OrderId)
            .ToHashSet();

        var numbers = await orders.OrderBy(order => order.Number).Select(order => new { order.Id, order.Number }).ToListAsync(cancellationToken);
        return [.. numbers.Where(order => naming.Contains(order.Id)).Select(order => order.Number).Take(take)];
    }
}
