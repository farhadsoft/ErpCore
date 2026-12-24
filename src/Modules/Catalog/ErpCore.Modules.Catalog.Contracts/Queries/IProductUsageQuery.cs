namespace ErpCore.Modules.Catalog.Contracts;

/// <summary>
/// Whether a module has recorded something about a product that reads its unit of measure: a stock movement, a line of a stock count
/// (also a draft), a line of an open sales order, a line of a posted invoice. Each module that records quantities implements it on its
/// own tables, under the current company; the catalog asks every implementation before it lets a product's unit change.
/// </summary>
public interface IProductUsageQuery
{
    Task<bool> IsUsedAsync(Guid productId, CancellationToken cancellationToken);
}
