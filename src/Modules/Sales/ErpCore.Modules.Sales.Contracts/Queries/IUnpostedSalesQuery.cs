namespace ErpCore.Modules.Sales.Contracts;

/// <summary>
/// The saved, not yet posted sales documents that hold goods somebody is about to count (decision 148). A draft moves no stock: goods
/// that already left or came back under one are counted as short or extra, and move a second time when it is posted. No price and no
/// money is answered, because the person who counts may see neither.
/// </summary>
public interface IUnpostedSalesQuery
{
    /// <summary>
    /// The draft invoices and draft returns of <paramref name="warehouseId"/>, not marked for deletion, with a line of one of
    /// <paramref name="productIds"/>. A price credit note moves no goods and is not one. Answers the newest <paramref name="limit"/>
    /// of them by issue date, and how many there are in all. The caller applies the member's location scope before asking.
    /// </summary>
    Task<UnpostedSalesInfo> HoldingAsync(
        Guid warehouseId,
        IReadOnlyCollection<Guid> productIds,
        int limit,
        CancellationToken cancellationToken);
}

/// <summary><see cref="Total"/> counts every matching document, also those past the limit.</summary>
public sealed record UnpostedSalesInfo(int Total, IReadOnlyList<UnpostedSalesDocumentInfo> Documents);

/// <summary>
/// One draft, which has no number yet. <see cref="Kind"/> is one of <see cref="SalesDocumentKinds"/>; <see cref="Goods"/> names only
/// the products that were asked about.
/// </summary>
public sealed record UnpostedSalesDocumentInfo(
    Guid Id,
    string Kind,
    DateOnly IssueDate,
    Guid CustomerId,
    IReadOnlyList<UnpostedSalesGoods> Goods);

/// <summary>The quantity of one product on the draft, all its lines added up.</summary>
public sealed record UnpostedSalesGoods(Guid ProductId, decimal Quantity);
