using ErpCore.Modules.Catalog.Contracts;
using ErpCore.Modules.Inventory.Contracts;

namespace ErpCore.Modules.Inventory.Infrastructure;

/// <summary>
/// The cost list for the opening stock template, and the only place in Inventory that reads it: the contract checks no permission, so
/// every method here asks for the cost right before it reads (<c>CostReadGateTests</c>).
/// </summary>
internal sealed class OpeningCostPrices(ICostAccess access, ICostPriceListQuery costList)
{
    /// <summary>
    /// What the cost list says each product costs on the date, by product. Nothing without the right, and nothing from a list in another
    /// currency than the company's.
    /// </summary>
    public async Task<IReadOnlyDictionary<Guid, decimal>> OnAsync(
        IReadOnlyCollection<Guid> products,
        DateOnly date,
        string currency,
        CancellationToken cancellationToken)
    {
        if (!await access.CanReadAsync(cancellationToken)
            || await costList.FindAsync(cancellationToken) is not { } costs
            || costs.Currency != currency)
        {
            return new Dictionary<Guid, decimal>();
        }

        var prices = await costList.PricesAsync([.. products.Select(product => new ProductOnDate(product, date))], cancellationToken);
        return prices.ToDictionary(price => price.Key.ProductId, price => price.Value.UnitPrice);
    }
}
