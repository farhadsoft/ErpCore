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
        return product is null ? null : Info(product);
    }

    public async Task<IReadOnlyDictionary<Guid, ProductInfo>> GetManyAsync(
        IReadOnlyCollection<Guid> ids,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(ids);
        if (ids.Count == 0)
        {
            return new Dictionary<Guid, ProductInfo>();
        }

        var wanted = ids.Select(id => new ProductId(id)).ToArray();
        var found = await db.Products.AsNoTracking().Where(product => wanted.Contains(product.Id)).ToListAsync(cancellationToken);
        return found.ToDictionary(product => product.Id.Value, Info);
    }

    public async Task<IReadOnlyDictionary<string, ProductInfo>> GetByCodesAsync(
        IReadOnlyCollection<string> codes,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(codes);
        if (codes.Count == 0)
        {
            return new Dictionary<string, ProductInfo>(StringComparer.Ordinal);
        }

        var wanted = codes.Distinct(StringComparer.Ordinal).ToArray();
        var found = await db.Products.AsNoTracking().Where(product => wanted.Contains(product.Code)).ToListAsync(cancellationToken);
        return found.ToDictionary(product => product.Code, Info, StringComparer.Ordinal);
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

    public async Task<IReadOnlyDictionary<Guid, ProductLabel>> GetLabelsAsync(
        IReadOnlyCollection<Guid> ids,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(ids);
        if (ids.Count == 0)
        {
            return new Dictionary<Guid, ProductLabel>();
        }

        var wanted = ids.Select(id => new ProductId(id)).ToArray();
        return await db.Products
            .AsNoTracking()
            .Where(product => wanted.Contains(product.Id))
            .Select(product => new { product.Id, product.Name, product.Code, product.UnitCode })
            .ToDictionaryAsync(
                product => product.Id.Value,
                product => new ProductLabel(product.Name, product.Code, product.UnitCode),
                cancellationToken);
    }

    public async Task<Guid?> FindByBarcodeAsync(string code, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(code);
        var wanted = code.Trim();
        if (!Barcodes.CanBeStored(wanted))
        {
            return null;
        }

        var found = await db.Barcodes
            .AsNoTracking()
            .Where(barcode => barcode.Code == wanted)
            .Select(barcode => new { barcode.ProductId })
            .FirstOrDefaultAsync(cancellationToken);
        return found?.ProductId.Value;
    }

    public async Task<IReadOnlyList<ProductSearchHit>> SearchAsync(string text, int limit, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(text);
        // Folded as the record lists are, so qızıl finds QIZIL.
        var patterns = LikePattern.ContainsWords(text);
        return await db.Products
            .AsNoTracking()
            .Where(product => patterns.All(pattern => EF.Functions.Like(EF.Property<string>(product, CatalogDbContext.SearchCode), pattern))
                || patterns.All(pattern => EF.Functions.Like(EF.Property<string>(product, CatalogDbContext.SearchName), pattern)))
            .OrderBy(product => product.Code)
            .ThenBy(product => product.Id)
            .Take(limit)
            .Select(product => new ProductSearchHit(product.Id.Value, product.Code, product.Name, product.IsActive, product.DeletionMarked))
            .ToListAsync(cancellationToken);
    }

    public async Task<GoodsPage> GoodsAsync(int skip, int take, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(skip);
        ArgumentOutOfRangeException.ThrowIfNegative(take);
        var goods = db.Products
            .AsNoTracking()
            .Where(product => product.Kind == ProductKind.Goods && product.IsActive && !product.DeletionMarked);
        var total = await goods.CountAsync(cancellationToken);
        var found = take == 0
            ? []
            : await goods
                .OrderBy(product => product.Code)
                .ThenBy(product => product.Id)
                .Skip(skip)
                .Take(take)
                .ToListAsync(cancellationToken);
        return new GoodsPage(total, [.. found.Select(Info)]);
    }

    private static ProductInfo Info(Product product) =>
        new(
            product.Id.Value,
            product.Name,
            product.Kind == ProductKind.Service ? ProductKinds.Service : ProductKinds.Goods,
            product.UnitCode,
            product.VatRateCode,
            // A product marked for deletion is not offered to a new document, as an inactive one is not.
            product.IsActive && !product.DeletionMarked,
            product.Code);
}
