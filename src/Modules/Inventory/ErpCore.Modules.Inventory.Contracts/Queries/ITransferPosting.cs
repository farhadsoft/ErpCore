using System.Data.Common;
using ErpCore.SharedKernel;

namespace ErpCore.Modules.Inventory.Contracts;

/// <summary>
/// A transfer another module posts for a thing of its own, as Sales does from a customer order (plan 60, H1). It is the transfer of the
/// public route in every way, the sent and received switch included, except that the caller owns the transaction and the answer is not
/// recorded. <see cref="IStockService"/> stays as it is: it writes movements without a header.
/// </summary>
public interface ITransferPosting
{
    /// <summary>
    /// Writes the <c>YR</c> document and its movements on the caller's <paramref name="transaction"/>, and commits nothing. Refused as
    /// a transfer is: a source that is the target, a warehouse that is not active, not enough stock, a closed date. The caller has
    /// asked whether its user may send from the source, publishes the events that are answered, and records its own answer. After a
    /// refusal the caller's transaction is still usable; after a fault the caller ends it.
    /// </summary>
    Task<Result<PostedTransfer>> PostAsync(
        SourcedTransfer transfer,
        DbTransaction transaction,
        CancellationToken cancellationToken);
}

/// <summary>What a transfer was posted for. Set by the module that posts it, never taken from a request; it names no person.</summary>
/// <param name="Kind">One of <see cref="TransferSourceKinds"/>.</param>
public sealed record TransferSource(string Kind, Guid Id);

/// <summary>The things a transfer is posted for.</summary>
public static class TransferSourceKinds
{
    /// <summary>A customer order of Sales.</summary>
    public const string SalesOrder = "sales_order";
}

/// <summary>A transfer to post. The employee is the one the document names.</summary>
public sealed record SourcedTransfer(
    Guid FromWarehouseId,
    Guid ToWarehouseId,
    IReadOnlyList<StockPostingLine> Lines,
    TransferSource Source,
    Guid EmployeeId,
    string EmployeeName);

/// <summary>The posted document and the events of its movements, for the caller to publish.</summary>
public sealed record PostedTransfer(Guid DocumentId, string Number, IReadOnlyList<StockMoved> Events);
