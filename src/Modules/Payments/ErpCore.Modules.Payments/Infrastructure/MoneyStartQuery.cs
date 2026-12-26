using ErpCore.Modules.Payments.Contracts;
using Microsoft.EntityFrameworkCore;

namespace ErpCore.Modules.Payments.Infrastructure;

/// <summary><see cref="IMoneyStartQuery"/>. It needs nothing but the table, because Inventory's posting service depends on it.</summary>
internal sealed class MoneyStartQuery(PaymentsDbContext db) : IMoneyStartQuery
{
    public async Task<DateOnly?> CompanyStartAsync(CancellationToken cancellationToken) =>
        await db.MoneyStarts.AsNoTracking().Select(row => (DateOnly?)row.StartDate).SingleOrDefaultAsync(cancellationToken);
}
