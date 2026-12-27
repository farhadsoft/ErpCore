namespace ErpCore.Modules.Inventory.Contracts;

/// <summary>
/// What the global search finds among the stock documents and counts. Each method shows what its list shows the member, their locations
/// applied before the limit, newest first. The caller has checked <c>inventory.read</c>.
/// </summary>
public interface IStockSearchQuery
{
    /// <summary>Receipts by number, by the supplier's document number or by supplier.</summary>
    Task<IReadOnlyList<StockSearchHit>> ReceiptsAsync(StockSearch search, CancellationToken cancellationToken);

    /// <summary>Issues by number.</summary>
    Task<IReadOnlyList<StockSearchHit>> IssuesAsync(StockSearch search, CancellationToken cancellationToken);

    /// <summary>Transfers by number; a member sees those from or to their warehouses.</summary>
    Task<IReadOnlyList<StockSearchHit>> TransfersAsync(StockSearch search, CancellationToken cancellationToken);

    /// <summary>Opening stock documents by number.</summary>
    Task<IReadOnlyList<StockSearchHit>> OpeningsAsync(StockSearch search, CancellationToken cancellationToken);

    /// <summary>Stock counts by number.</summary>
    Task<IReadOnlyList<StockSearchHit>> CountsAsync(StockSearch search, CancellationToken cancellationToken);
}

/// <summary>
/// One search of the stock documents: <paramref name="Text"/> matches numbers and the supplier's name on a receipt;
/// <paramref name="Suppliers"/> are the suppliers it names now.
/// </summary>
public sealed record StockSearch(string Text, IReadOnlyCollection<Guid> Suppliers, int Limit);

/// <summary>
/// One stock document a search found, without any quantity or cost. Only a receipt has a supplier and the supplier's own number.
/// </summary>
public sealed record StockSearchHit(
    Guid Id,
    string? Number,
    DateOnly Date,
    Guid? SupplierId = null,
    string? SupplierName = null,
    string? SupplierDocumentNumber = null);
