using ErpCore.Modules.Sales.Application;
using ErpCore.Modules.Sales.Contracts;
using ErpCore.Modules.Sales.Domain;
using Microsoft.EntityFrameworkCore;

namespace ErpCore.Modules.Sales.Infrastructure;

/// <summary>
/// Reads the company's rows dated on or before the date (row-level security keeps them to the current company) and lets
/// <see cref="VatStatusHistory.IsPayerOn"/> decide, so the rule lives in one place.
/// </summary>
internal sealed class VatStatusReader(SalesDbContext db) : IVatStatusReader, IVatStatusQuery
{
    public async Task<bool> IsPayerOnAsync(DateOnly date, CancellationToken cancellationToken)
    {
        var rows = await db.VatStatuses.AsNoTracking()
            .Where(row => row.EffectiveFrom <= date)
            .ToListAsync(cancellationToken);

        return VatStatusHistory.IsPayerOn(rows, date);
    }
}
