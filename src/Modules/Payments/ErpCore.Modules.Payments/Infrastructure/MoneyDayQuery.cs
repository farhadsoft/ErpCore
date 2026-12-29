using ErpCore.Modules.Payments.Contracts;
using Microsoft.EntityFrameworkCore;

namespace ErpCore.Modules.Payments.Infrastructure;

/// <summary><see cref="IMoneyDayQuery"/>: the rows the day total reads, added up in the database.</summary>
internal sealed class MoneyDayQuery(PaymentsDbContext db) : IMoneyDayQuery
{
    public async Task<IReadOnlyList<ShopMoney>> ReceivedByShopAsync(DateOnly day, CancellationToken cancellationToken)
    {
        db.Database.SetCommandTimeout(TimeSpan.FromSeconds(60));
        var shops = await db.Payments.AsNoTracking()
            .Where(row => row.PaymentDate == day)
            .Select(row => new { row.WarehouseId, row.Amount })
            .Concat(db.Refunds.AsNoTracking()
                .Where(row => row.RefundDate == day)
                .Select(row => new { row.WarehouseId, Amount = -row.Amount }))
            .Concat(db.OrderAdvances.AsNoTracking()
                .Where(row => row.Date == day)
                .Select(row => new { row.WarehouseId, Amount = row.Kind == AdvanceKinds.Refund ? -row.Amount : row.Amount }))
            .GroupBy(row => row.WarehouseId)
            .Select(shop => new { shop.Key, Amount = shop.Sum(row => row.Amount) })
            .ToListAsync(cancellationToken);
        return [.. shops.Select(shop => new ShopMoney(shop.Key, shop.Amount))];
    }
}
