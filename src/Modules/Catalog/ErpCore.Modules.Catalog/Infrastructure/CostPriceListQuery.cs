using ErpCore.Modules.Catalog.Contracts;
using Microsoft.EntityFrameworkCore;

namespace ErpCore.Modules.Catalog.Infrastructure;

/// <summary>The <c>ICostPriceListQuery</c>: the one contract read that answers with the cost list, apart from every sales read.</summary>
internal sealed class CostPriceListQuery(CatalogDbContext db) : ICostPriceListQuery
{
    public Task<PriceListInfo?> FindAsync(CancellationToken cancellationToken) =>
        db.PriceLists.AsNoTracking().OnlyCost().Select(PriceListQuery.Info).FirstOrDefaultAsync(cancellationToken);

    public Task<IReadOnlyDictionary<ProductOnDate, PriceListPrice>> PricesAsync(
        IReadOnlyCollection<ProductOnDate> wanted,
        CancellationToken cancellationToken) =>
        PriceHistory.OnDatesAsync(db, db.PriceLists.OnlyCost(), wanted, cancellationToken);
}
