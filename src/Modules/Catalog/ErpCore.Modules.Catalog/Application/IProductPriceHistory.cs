using ErpCore.SharedKernel;

namespace ErpCore.Modules.Catalog.Application;

/// <summary>Every price a product was given, by a price document or on its card, the newest first (decision 172).</summary>
internal interface IProductPriceHistory
{
    Task<Result<ProductPriceHistoryView>> ListAsync(Guid productId, int? offset, int? limit, CancellationToken cancellationToken);
}

/// <summary>One page of the history; <c>Total</c> counts every row the caller may see.</summary>
internal sealed record ProductPriceHistoryView(int Total, IReadOnlyList<ProductPriceHistoryRow> Rows);

/// <summary>
/// One price document's prices of the product, or one price set on the card. <c>Kind</c> is <c>document</c> or <c>card</c>;
/// <c>SetAt</c> and <c>SetBy</c> are null for a card price older than this history.
/// </summary>
internal sealed record ProductPriceHistoryRow(
    string Kind,
    Guid? DocumentId,
    string? Number,
    string? Status,
    DateOnly ValidFrom,
    DateTimeOffset? SetAt,
    Guid? SetBy,
    IReadOnlyList<ProductPriceHistoryPrice> Prices);

/// <summary>A price in one list; <c>InForce</c> marks the one that counts today.</summary>
internal sealed record ProductPriceHistoryPrice(Guid PriceListId, string Price, bool InForce);
