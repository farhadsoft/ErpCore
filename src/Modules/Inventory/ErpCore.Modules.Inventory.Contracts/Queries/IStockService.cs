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
/// The whole posting (validation, the zero-row balance placeholders, the <c>FOR UPDATE</c> locks and <c>SaveChanges</c>) runs under a
/// savepoint of its own. A posting that fails with an exception (a lock timeout <c>55P03</c>, a cancellation, or any other in-posting
/// fault) rolls back to that savepoint and rethrows the original exception; a refusal (a <see cref="Result"/> failure,
/// <c>inventory.already_posted</c> included) rolls back to the savepoint and is returned. In both cases the caller's transaction stays
/// usable and its earlier work stays intact, and the posting leaves nothing of itself behind.
/// </summary>
public interface IStockService
{
    Task<Result<StockPostingResult>> PostAsync(
        StockPosting posting,
        DbTransaction? transaction,
        CancellationToken cancellationToken);
}

/// <summary>
/// The movements to post. <see cref="SourceKey"/> is the idempotency key: posting the same key twice answers
/// <c>inventory.already_posted</c> the second time and changes nothing.
/// </summary>
public sealed record StockPosting(
    string Kind,
    Guid WarehouseId,
    Guid? TargetWarehouseId,
    IReadOnlyList<StockPostingLine> Lines,
    string? SourceKey);

/// <summary>One product and its quantity; <see cref="UnitCost"/> is required for a receipt and ignored otherwise.</summary>
public sealed record StockPostingLine(Guid ProductId, decimal Quantity, decimal? UnitCost);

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

    public static IReadOnlyList<string> All { get; } = [Receipt, Issue, Transfer, CountAdjustment];

    public static bool Contains(string kind) => All.Contains(kind, StringComparer.Ordinal);
}
