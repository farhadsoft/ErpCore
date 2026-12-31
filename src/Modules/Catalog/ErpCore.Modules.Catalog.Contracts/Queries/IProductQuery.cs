namespace ErpCore.Modules.Catalog.Contracts;

/// <summary>Whether a product exists in the current company, and what it is: the check a reference field and a stock posting make before they point at it.</summary>
public interface IProductQuery
{
    Task<bool> ExistsAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>The product, or null when it does not exist in the current company.</summary>
    Task<ProductInfo?> GetAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>The products that exist in the current company, keyed by id, read in one query. An id the company does not have is absent.</summary>
    Task<IReadOnlyDictionary<Guid, ProductInfo>> GetManyAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken);

    /// <summary>
    /// The products of the current company with exactly these codes, keyed by code, read in one query: a file names its products by code.
    /// A code the company does not have is absent.
    /// </summary>
    Task<IReadOnlyDictionary<string, ProductInfo>> GetByCodesAsync(IReadOnlyCollection<string> codes, CancellationToken cancellationToken);

    /// <summary>
    /// The names of the products that exist in the current company, keyed by id: a report groups by product and reads its labels in one
    /// query instead of one per row. An id the company does not have is absent.
    /// </summary>
    Task<IReadOnlyDictionary<Guid, string>> GetNamesAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken);

    /// <summary>
    /// The kinds (<see cref="ProductKinds"/>) of the products that exist in the current company, keyed by id, read in one query: the
    /// reservations count goods only. An id the company does not have is absent.
    /// </summary>
    Task<IReadOnlyDictionary<Guid, string>> GetKindsAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken);

    /// <summary>
    /// The unit codes of the products that exist in the current company, keyed by id, read in one query: a report shows each
    /// quantity with its unit and never adds two units. An id the company does not have is absent.
    /// </summary>
    Task<IReadOnlyDictionary<Guid, string>> GetUnitCodesAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken);

    /// <summary>
    /// What a report row shows of a product, for many products in one query: a report names, orders and searches its rows by these. An
    /// id the company does not have is absent.
    /// </summary>
    Task<IReadOnlyDictionary<Guid, ProductLabel>> GetLabelsAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken);

    /// <summary>
    /// The product that carries exactly this barcode in the current company, spaces at the ends aside; null when none does. A part of a
    /// barcode finds nothing.
    /// </summary>
    Task<Guid?> FindByBarcodeAsync(string code, CancellationToken cancellationToken);

    /// <summary>
    /// At most <paramref name="limit"/> products of the current company whose code or name contains <paramref name="text"/>,
    /// case-insensitively, by code. The global search box reads its products here.
    /// </summary>
    Task<IReadOnlyList<ProductSearchHit>> SearchAsync(string text, int limit, CancellationToken cancellationToken);

    /// <summary>
    /// The goods of the current company a new document may name, by code: at most <paramref name="take"/> of them after the first
    /// <paramref name="skip"/>, and how many there are. A service, an inactive product and one marked for deletion are left out. It checks
    /// no permission; the caller must gate it (Inventory: <c>inventory.opening</c>, for the file opening stock is written into).
    /// </summary>
    Task<GoodsPage> GoodsAsync(int skip, int take, CancellationToken cancellationToken);
}

/// <summary>A part of the company's goods; <see cref="Total"/> counts all of them.</summary>
public sealed record GoodsPage(int Total, IReadOnlyList<ProductInfo> Goods);

/// <summary>The labels of one product on a report: its name, code and unit code as they are now.</summary>
public sealed record ProductLabel(string Name, string Code, string UnitCode);

/// <summary>
/// One product a search found: what a result row shows and the id it opens. A product marked for deletion is still found, and
/// <see cref="DeletionMarked"/> says so; the mark does not change <see cref="IsActive"/>.
/// </summary>
public sealed record ProductSearchHit(Guid Id, string Code, string Name, bool IsActive, bool DeletionMarked);

/// <summary>
/// One product as the modules that point at it read it; <see cref="Kind"/> is one of <see cref="ProductKinds"/>. <see cref="Code"/> is what a
/// message shows the user instead of the id.
/// </summary>
public sealed record ProductInfo(Guid Id, string Name, string Kind, string UnitCode, string VatRateCode, bool IsActive, string Code);

/// <summary>The product kinds on the wire, shared by the record provider and every reader so the two cannot drift apart.</summary>
public static class ProductKinds
{
    public const string Goods = "goods";

    public const string Service = "service";
}
