using ErpCore.Modules.Catalog.Domain;

namespace ErpCore.Modules.Catalog.Infrastructure;

/// <summary>
/// The one filter that hides the cost list (GH #775). Every read that can answer with a price list goes through it: always for sales
/// (<see cref="PriceListQuery"/>), and for a caller without the cost permission in <see cref="CatalogService"/>.
/// </summary>
internal static class PriceListVisibility
{
    public static IQueryable<PriceList> WithoutCost(this IQueryable<PriceList> lists) =>
        lists.Where(list => list.StandardKind != StandardPriceKinds.Cost);

    /// <summary>The cost list alone, for the one read that is allowed to answer with it (<see cref="CostPriceListQuery"/>).</summary>
    public static IQueryable<PriceList> OnlyCost(this IQueryable<PriceList> lists) =>
        lists.Where(list => list.StandardKind == StandardPriceKinds.Cost);
}
