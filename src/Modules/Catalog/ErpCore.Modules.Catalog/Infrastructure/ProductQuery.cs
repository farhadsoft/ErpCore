using ErpCore.Infrastructure.Records;
using ErpCore.Modules.Catalog.Contracts;
using ErpCore.Modules.Catalog.Domain;
using Microsoft.EntityFrameworkCore;

namespace ErpCore.Modules.Catalog.Infrastructure;

/// <summary>The <c>IProductQuery</c> the inventory and sales modules ask before they post a document about a product.</summary>
internal sealed class ProductQuery(CatalogDbContext db) : IProductQuery
{
    public Task<bool> ExistsAsync(Guid id, CancellationToken cancellationToken) =>
        db.Products.AnyAsync(product => product.Id == new ProductId(id), cancellationToken);

    public async Task<ProductInfo?> GetAsync(Guid id, CancellationToken cancellationToken)
    {
        var product = await db.Products.FirstOrDefaultAsync(product => product.Id == new ProductId(id), cancellationToken);
        return product is null
            ? null
            : new ProductInfo(
                product.Id.Value,
                product.Name,
                product.Kind == ProductKind.Service ? ProductKinds.Service : ProductKinds.Goods,
                product.UnitCode,
                product.VatRateCode,
                // A product marked for deletion is not offered to a new document, as an inactive one is not.
                product.IsActive && !product.DeletionMarked,
                product.Code);
    }

    public async Task<IReadOnlyDictionary<Guid, string>> GetNamesAsync(
        IReadOnlyCollection<Guid> ids,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(ids);
        if (ids.Count == 0)
        {
            return new Dictionary<Guid, string>();
        }

        var wanted = ids.Select(id => new ProductId(id)).ToArray();
        return await db.Products
            .AsNoTracking()
            .Where(product => wanted.Contains(product.Id))
            .ToDictionaryAsync(product => product.Id.Value, product => product.Name, cancellationToken);
    }

    public async Task<IReadOnlyDictionary<Guid, string>> GetKindsAsync(
        IReadOnlyCollection<Guid> ids,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(ids);
        if (ids.Count == 0)
        {
            return new Dictionary<Guid, string>();
        }

        var wanted = ids.Select(id => new ProductId(id)).ToArray();
        var rows = await db.Products
            .AsNoTracking()
            .Where(product => wanted.Contains(product.Id))
            .Select(product => new { product.Id, product.Kind })
            .ToListAsync(cancellationToken);
        return rows.ToDictionary(
            row => row.Id.Value,
            row => row.Kind == ProductKind.Service ? ProductKinds.Service : ProductKinds.Goods);
    }

    public async Task<IReadOnlyDictionary<Guid, string>> GetUnitCodesAsync(
        IReadOnlyCollection<Guid> ids,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(ids);
        if (ids.Count == 0)
        {
            return new Dictionary<Guid, string>();
        }

        var wanted = ids.Select(id => new ProductId(id)).ToArray();
        return await db.Products
            .AsNoTracking()
            .Where(product => wanted.Contains(product.Id))
            .ToDictionaryAsync(product => product.Id.Value, product => product.UnitCode, cancellationToken);
    }

    public async Task<IReadOnlyList<ProductSearchHit>> SearchAsync(string text, int limit, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(text);
        // Folded as the record lists are, so qızıl finds QIZIL.
        var pattern = LikePattern.ContainsFolded(text.Trim());
        return await db.Products
            .AsNoTracking()
            .Where(product => EF.Functions.ILike(product.Code.Replace("ı", "i").Replace("İ", "i"), pattern, "\\")
                || EF.Functions.ILike(product.Name.Replace("ı", "i").Replace("İ", "i"), pattern, "\\"))
            .OrderBy(product => product.Code)
            .ThenBy(product => product.Id)
            .Take(limit)
            .Select(product => new ProductSearchHit(product.Id.Value, product.Code, product.Name, product.IsActive, product.DeletionMarked))
            .ToListAsync(cancellationToken);
    }
}
