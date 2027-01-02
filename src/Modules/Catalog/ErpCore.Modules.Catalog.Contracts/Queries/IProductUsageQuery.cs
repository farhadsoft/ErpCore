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
/// <param name="Unseen">
/// Whether others of them exist that the caller may not read. Told only for a kind a line can be removed from
/// (<see cref="ProductUseKinds.IsRemovable"/>): a document of any other kind keeps the unit, seen or not.
/// </param>
public sealed record ProductUse(string Kind, IReadOnlyList<ProductUseDocument> Documents, bool More, bool Unseen)
{
    public const int Shown = 5;
}

/// <summary>A document as a user finds it: its number, or for a draft, which has none, its date and warehouse.</summary>
/// <param name="Number">The number, when it has one.</param>
/// <param name="Date">The document's date.</param>
/// <param name="Warehouse">The warehouse of a draft.</param>
/// <param name="Marked">Whether it is marked for deletion; it holds the product all the same.</param>
public sealed record ProductUseDocument(string? Number, DateOnly? Date, string? Warehouse, bool Marked = false);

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
