using ErpCore.Modules.Sales.Contracts;
using ErpCore.Modules.Sales.Domain;
using Microsoft.EntityFrameworkCore;

namespace ErpCore.Modules.Sales.Infrastructure;

internal sealed class SalesOrderNumbers(SalesDbContext db) : ISalesOrderNumbers
{
    public async Task<string?> FindAsync(Guid orderId, CancellationToken cancellationToken) =>
        await db.Orders.AsNoTracking()
            .Where(order => order.Id == new SalesOrderId(orderId))
            .Select(order => order.Number)
            .FirstOrDefaultAsync(cancellationToken);
}
