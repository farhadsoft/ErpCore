using System.Data.Common;
using ErpCore.SharedKernel;

namespace ErpCore.Modules.Inventory.Contracts;

/// <summary>
/// Posts stock movements as one document. A caller that already owns a transaction passes it and never gets a commit; the movement
/// events are then returned in <see cref="StockPostingResult.Events"/> for the caller to publish through its own outbox in that same
/// transaction. With no transaction the service owns one, enlists the events in the Wolverine outbox inside that transaction, and
/// flushes them when it commits; delivery follows the commit.
///
/// The posting itself runs on the connection the transaction belongs to, so its statements join that transaction: the transaction is open,
/// and its connection already carries the company (a module context's tenant interceptor publishes it when it opens the connection).
/// Reads of the product catalogue and the tenant profile use their own connections and are outside the caller's transaction.
///
/// The whole posting (validation, the empty balances of new products, the balance locks and <c>SaveChanges</c>) runs under a
/// savepoint of its own. A posting that fails with an exception (a lock timeout <c>55P03</c>, a cancellation, or any other in-posting
/// fault) rolls back to that savepoint and rethrows the original exception; a refusal (a <see cref="Result"/> failure,
/// <c>inventory.already_posted</c> included) rolls back to the savepoint and is returned. In both cases the caller's transaction stays
/// usable and its earlier work stays intact, and the posting leaves nothing of itself behind.
/// </summary>
public interface IStockService
{
    /// <summary>Posts <paramref name="posting"/>. The kinds <c>opening</c>, <c>opening_cancel</c> and <c>receipt_cancel</c>, a supplier and a comment are refused here.</summary>
    Task<Result<StockPostingResult>> PostAsync(
        StockPosting posting,
        DbTransaction? transaction,
        CancellationToken cancellationToken);

    /// <summary>
    /// What a sale of <paramref name="lines"/> from the warehouse dated <paramref name="saleDate"/> would be refused for now, as
    /// <see cref="PostAsync"/> refuses it: what an earlier date does not allow (<c>inventory.short_on_date</c>,
    /// <c>inventory.sold_before_count</c>, <c>inventory.sold_before_opening</c>), else <c>inventory.insufficient_stock</c>, else
    /// success. It writes nothing and takes no lock, so a posting after it is still checked.
    /// </summary>
    Task<Result> CheckIssueAsync(
        Guid warehouseId,
        IReadOnlyList<StockPostingLine> lines,
        DateOnly saleDate,
        CancellationToken cancellationToken);
}

/// <summary>
/// The movements to post. <see cref="SourceKey"/> is the idempotency key: posting the same key twice answers
/// <c>inventory.already_posted</c> the second time and changes nothing. <see cref="DocumentDate"/> is the date the user chose for a
/// receipt (GH #786), no later than the company's today; without one the posting is dated today, and every other kind takes none.
/// <see cref="SupplierId"/> and <see cref="SupplierDocumentNumber"/> say who the goods of a receipt came from and the number on their
/// paper (GH #81); a receipt and an issue take a <see cref="Comment"/>. All three are written on the header of a stock document, so
/// <see cref="IStockService"/>, which writes none, refuses them.
/// </summary>
public sealed record StockPosting(
    string Kind,
    Guid WarehouseId,
    Guid? TargetWarehouseId,
    IReadOnlyList<StockPostingLine> Lines,
    string? SourceKey,
    DateOnly? DocumentDate = null,
    Guid? SupplierId = null,
    string? SupplierDocumentNumber = null,
    string? Comment = null);

/// <summary>
/// One product and its quantity; <see cref="UnitCost"/> is required for a receipt and ignored otherwise. <see cref="StateId"/> is the
/// goods state an issue or a transfer takes from (plan 58); empty, or the company's own id, is New. Every other posting is New, and a
/// company that has not switched goods states on names none (<c>inventory.states_off</c>). <see cref="CharacteristicId"/> is the value
/// of the product's characteristic (a series, say) the line is of: a line of a product that tracks one names it
/// (<c>inventory.characteristic_required</c>), except a sales return; a company that has not switched characteristics on names none
/// (<c>inventory.characteristics_off</c>).
/// </summary>
public sealed record StockPostingLine(
    Guid ProductId, decimal Quantity, decimal? UnitCost, Guid? StateId = null, Guid? CharacteristicId = null);

/// <summary>The posted document, its movements, and the events the caller publishes when it owns the transaction.</summary>
public sealed record StockPostingResult(
    Guid DocumentId,
    IReadOnlyList<StockMovementDto> Movements,
    IReadOnlyList<StockMoved> Events);

/// <summary>The movement kinds; <c>count_adjustment</c> is the only one whose quantity may be negative.</summary>
public static class StockMovementKinds
{
    public const string Receipt = "receipt";

    public const string Issue = "issue";

    public const string Transfer = "transfer";

    public const string CountAdjustment = "count_adjustment";

    /// <summary>Stock the company already had, entered as of a chosen date. Only the opening-stock route posts it.</summary>
    public const string Opening = "opening";

    /// <summary>The reversal of an opening document. <see cref="IStockService"/> refuses it, as it refuses <see cref="Opening"/>.</summary>
    public const string OpeningCancel = "opening_cancel";

    /// <summary>The reversal of a goods receipt. <see cref="IStockService"/> refuses it, as it refuses <see cref="Opening"/> and <see cref="OpeningCancel"/>.</summary>
    public const string ReceiptCancel = "receipt_cancel";

    public static IReadOnlyList<string> All { get; } = [Receipt, Issue, Transfer, CountAdjustment, Opening, OpeningCancel, ReceiptCancel];

    public static bool Contains(string kind) => All.Contains(kind, StringComparer.Ordinal);
}
