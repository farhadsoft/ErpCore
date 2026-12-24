using ErpCore.Modules.Catalog.Contracts;
using ErpCore.Modules.Catalog.Domain;
using Microsoft.EntityFrameworkCore;

namespace ErpCore.Modules.Catalog.Infrastructure;

/// <summary>Prices of many products on many dates. The caller chooses the list, so whether the cost list may answer is decided there.</summary>
internal static class PriceHistory
{
    public static async Task<IReadOnlyDictionary<ProductOnDate, PriceListPrice>> OnDatesAsync(
        CatalogDbContext db,
        IQueryable<PriceList> list,
        IReadOnlyCollection<ProductOnDate> wanted,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(wanted);
        var prices = new Dictionary<ProductOnDate, PriceListPrice>();
        if (wanted.Count == 0)
        {
            return prices;
        }

        // Plan I: bound a report read so a runaway query is cancelled, not left holding a connection.
        db.Database.SetCommandTimeout(TimeSpan.FromSeconds(60));
        var products = wanted.Select(pair => pair.ProductId).Distinct().Select(id => new ProductId(id)).ToArray();
        var last = wanted.Max(pair => pair.Date);
        var rows = await db.PriceListItems
            .AsNoTracking()
            .Where(item => list.Any(own => own.Id == item.PriceListId))
            .Where(item => products.Contains(item.ProductId) && item.ValidFrom <= last)
            .OrderByDescending(item => item.ValidFrom)
            .Select(item => new { item.ProductId, item.UnitPrice, item.ValidFrom })
            .ToListAsync(cancellationToken);

        // Newest first, so the first price that already held on the date is the one.
        var history = rows.ToLookup(row => row.ProductId.Value, row => new PriceListPrice(row.UnitPrice, row.ValidFrom));
        foreach (var pair in wanted)
        {
            if (history[pair.ProductId].FirstOrDefault(price => price.ValidFrom <= pair.Date) is { } price)
            {
                prices[pair] = price;
            }
        }

        return prices;
    }
}
