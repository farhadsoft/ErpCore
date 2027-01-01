namespace ErpCore.Modules.Catalog.Contracts;

/// <summary>
/// What a module has recorded about a product that reads its unit of measure: a stock movement, a line of a stock count (also a
/// draft), a line of an open sales order, a line of a posted invoice. Each module that records quantities implements it on its own
/// tables, under the current company; the catalog asks every implementation before it lets a product's unit change.
/// </summary>
public interface IProductUsageQuery
{
    /// <summary>One entry for each kind of document that holds the product; empty when none does.</summary>
    Task<IReadOnlyList<ProductUse>> UsesAsync(Guid productId, CancellationToken cancellationToken);
}

/// <summary>
/// The documents of one kind that hold a product. <paramref name="Documents"/> are the first of those the caller may read, at most
/// <see cref="Shown"/>; it is empty for a caller who may read none, who learns the kind alone.
/// </summary>
/// <param name="Kind">One of <see cref="ProductUseKinds"/>.</param>
/// <param name="Documents">The documents to name.</param>
/// <param name="More">Whether the caller may read more of them than are listed.</param>
public sealed record ProductUse(string Kind, IReadOnlyList<ProductUseDocument> Documents, bool More)
{
    public const int Shown = 5;
}

/// <summary>A document as a user finds it: its number, or for a draft, which has none, its date and warehouse.</summary>
public sealed record ProductUseDocument(string? Number, DateOnly? Date, string? Warehouse);

public static class ProductUseKinds
{
    public const string CountDraft = "count_draft";
    public const string ReceiptDraft = "receipt_draft";
    public const string TransferDraft = "transfer_draft";
    public const string OpenOrder = "order";
    public const string Count = "count";
    public const string Stock = "stock";
    public const string Sale = "sale";

    /// <summary>The kinds a line can be removed from; a product on any other keeps its unit for good.</summary>
    public static bool IsRemovable(string kind) => kind is CountDraft or ReceiptDraft or TransferDraft or OpenOrder;
}
