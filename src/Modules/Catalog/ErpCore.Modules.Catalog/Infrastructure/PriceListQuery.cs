using System.Linq.Expressions;
using ErpCore.Modules.Catalog.Contracts;
using ErpCore.Modules.Catalog.Domain;
using Microsoft.EntityFrameworkCore;

namespace ErpCore.Modules.Catalog.Infrastructure;

/// <summary>
/// The <c>IPriceListQuery</c> the sales module asks for the lists a document may use and the prices in one of them. The cost list is left
/// out for everyone, whatever their permissions: a document never sells at cost by picking a list.
/// </summary>
internal sealed class PriceListQuery(CatalogDbContext db) : IPriceListQuery
{
    private static readonly Expression<Func<PriceList, PriceListInfo>> Info =
        list => new PriceListInfo(list.Id.Value, list.Name, list.IsDefault, list.Currency);

    public async Task<IReadOnlyList<PriceListInfo>> ListAsync(CancellationToken cancellationToken) =>
        await db.PriceLists
            .AsNoTracking()
            .WithoutCost()
            .OrderByDescending(list => list.IsDefault)
            .ThenBy(list => list.Name)
            .ThenBy(list => list.Id)
            .Select(Info)
            .ToListAsync(cancellationToken);

    public Task<PriceListInfo?> FindAsync(Guid id, CancellationToken cancellationToken) =>
        db.PriceLists
            .AsNoTracking()
            .WithoutCost()
            .Where(list => list.Id == new PriceListId(id))
            .Select(Info)
            .FirstOrDefaultAsync(cancellationToken);

    public async Task<IReadOnlyDictionary<Guid, PriceListPrice>> PricesAsync(
        Guid priceListId,
        IReadOnlyCollection<Guid> productIds,
        DateOnly onDate,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(productIds);
        if (productIds.Count == 0)
        {
            return new Dictionary<Guid, PriceListPrice>();
        }

        var list = new PriceListId(priceListId);
        var sellable = db.PriceLists.WithoutCost();
        var wanted = productIds.Select(id => new ProductId(id)).ToArray();
        // (list, product, date) is unique, so the latest date names exactly one row per product.
        var rows = await db.PriceListItems
            .AsNoTracking()
            .Where(item => sellable.Any(own => own.Id == item.PriceListId))
            .Where(item => item.PriceListId == list && wanted.Contains(item.ProductId) && item.ValidFrom <= onDate)
            .GroupBy(item => item.ProductId)
            .Select(items => items.OrderByDescending(item => item.ValidFrom).First())
            .ToListAsync(cancellationToken);
        return rows.ToDictionary(row => row.ProductId.Value, row => new PriceListPrice(row.UnitPrice, row.ValidFrom));
    }
}
