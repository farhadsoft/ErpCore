using ErpCore.Modules.Inventory.Contracts;
using ErpCore.Modules.Inventory.Domain;
using ErpCore.SharedKernel;

namespace ErpCore.Modules.Inventory.Application;

/// <summary>
/// Stock documents: a receipt, issue, transfer or opening stock with a header and a number of its own. Everything but Sales posts through here;
/// Sales posts through <see cref="IStockService"/>, because its invoice is the document.
/// </summary>
internal interface IStockDocumentService
{
    /// <summary>
    /// Creates the document and posts it, in one transaction this service owns. <paramref name="typed"/> holds, line by line, a value
    /// of the product's characteristic typed as text on a receipt or opening stock: it is found, or added to the product's list,
    /// before the posting, and stays in the list if the posting is then refused.
    /// </summary>
    Task<Result<StockDocumentView>> PostAsync(
        StockPosting posting, Guid? employeeId, IReadOnlyList<string?>? typed, CancellationToken cancellationToken);

    /// <summary>
    /// Creates an opening stock document dated <paramref name="asOf"/> and posts it, or refuses it before anything is written: the
    /// date, the company's country and its chart of accounts here, the products with the posting.
    /// </summary>
    Task<Result<StockDocumentView>> PostOpeningAsync(
        StockPosting posting, DateOnly? asOf, Guid? employeeId, IReadOnlyList<string?>? typed, CancellationToken cancellationToken);

    /// <summary>
    /// Cancels an opening stock document: reversal movements take its stock and journal entry back, and the document stays, marked
    /// cancelled. Refused if it is already cancelled or a product of it has moved in the warehouse since.
    /// </summary>
    Task<Result<StockDocumentDetail>> CancelOpeningAsync(Guid id, Guid? employeeId, CancellationToken cancellationToken);

    /// <summary>
    /// Cancels a posted goods receipt (ERPCO-713): reversal movements take its stock back and its journal entries are mirrored by the
    /// ledger, and the document stays, marked cancelled with the reason. Refused (R1 to R7) when it is already cancelled, there is not
    /// enough of its goods in stock, they were counted after it, its entry was reversed, its debt is paid in part or in full, the stock has
    /// no value to take out, or today is inside the closed period; nothing is written then.
    /// </summary>
    Task<Result<StockDocumentDetail>> CancelReceiptAsync(Guid id, string? reason, CancellationToken cancellationToken);

    /// <summary>
    /// Records what arrived of a transfer that is on the way: it may be repeated for what is still expected, and more than that is
    /// refused. Refused if the document is not such a transfer, or nothing of it is left on the way.
    /// </summary>
    Task<Result<StockDocumentDetail>> ReceiveAsync(Guid id, TransferReceiptInput input, Guid? employeeId, CancellationToken cancellationToken);

    /// <summary>
    /// The sending warehouse confirms goods the receiving side sent back, in part or all; more than is going back is refused.
    /// </summary>
    Task<Result<StockDocumentDetail>> ConfirmReturnAsync(Guid id, TransferReturnInput input, Guid? employeeId, CancellationToken cancellationToken);

    /// <summary>
    /// The sending warehouse takes back goods that never arrived, or never left, up to what is on the way and not going back.
    /// </summary>
    Task<Result<StockDocumentDetail>> ReturnUnarrivedAsync(Guid id, TransferReturnInput input, Guid? employeeId, CancellationToken cancellationToken);

    /// <summary>Gives up goods on the way as lost: the loss is booked at the cost they were sent at, and no balance changes.</summary>
    Task<Result<StockDocumentDetail>> WriteOffAsync(Guid id, TransferWriteOffInput input, Guid? employeeId, CancellationToken cancellationToken);

    /// <summary>Receipts and transfers that are saved and not posted, newest first, in keyset pages; those marked for deletion too.</summary>
    Task<Result<StockDraftList>> ListDraftsAsync(StockDraftFilter filter, CancellationToken cancellationToken);

    /// <summary>How many receipts and transfers are saved and not posted, without those marked for deletion.</summary>
    Task<int> CountDraftsAsync(CancellationToken cancellationToken);

    /// <summary>One draft with its lines; <c>inventory.draft_posted</c>, naming the number, once it is posted.</summary>
    Task<Result<StockDraftView>> GetDraftAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>Saves a new draft. It moves no stock and takes no number.</summary>
    Task<Result<StockDraftView>> CreateDraftAsync(StockDraftInput input, CancellationToken cancellationToken);

    /// <summary>
    /// Replaces the draft of <paramref name="version"/>. Without <paramref name="seesCost"/> a line sent back with its id, the same
    /// product and no cost keeps the cost that is stored.
    /// </summary>
    Task<Result<StockDraftView>> SaveDraftAsync(
        Guid id, StockDraftInput input, int? version, bool seesCost, CancellationToken cancellationToken);

    /// <summary>Marks a draft for deletion, or takes the mark off. Nothing removes a draft.</summary>
    Task<Result<StockDraftView>> MarkDraftAsync(Guid id, bool marked, CancellationToken cancellationToken);

    /// <summary>
    /// Posts the draft of <paramref name="version"/> under its own id, with every check of a document posted in one step. A line that
    /// is not finished is refused with every other one named.
    /// </summary>
    Task<Result<StockDocumentView>> PostDraftAsync(
        Guid id, int? version, Guid? employeeId, DateOnly? documentDate, CancellationToken cancellationToken);

    /// <summary>The company's stock documents, latest document date first, in keyset pages.</summary>
    Task<Result<StockDocumentList>> ListAsync(StockDocumentFilter filter, CancellationToken cancellationToken);

    /// <summary>One document with its lines, or <c>inventory.not_found</c>.</summary>
    Task<Result<StockDocumentDetail>> GetAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>
    /// The report of transfer differences and losses (decision 57): the rows of the transfers the member sees, newest difference
    /// first. It writes nothing. The costs are returned always; the endpoint leaves them out without the right.
    /// </summary>
    Task<Result<TransferDifferenceList>> ListDifferencesAsync(TransferDifferenceFilter filter, CancellationToken cancellationToken);
}

/// <summary>
/// The journal filter. <c>From</c> and <c>To</c> bound the document date, inclusive; <c>WarehouseId</c> matches either side of a
/// transfer; <c>Cursor</c> is the id of the last document of the page before; <c>OnTheWay</c> keeps the transfers that still have
/// goods in no warehouse.
/// </summary>
internal sealed record StockDocumentFilter(
    string? Kind, Guid? WarehouseId, DateOnly? From, DateOnly? To, Guid? Cursor, int? Limit, bool OnTheWay = false)
{
    public const int PageDefault = 50;

    public const int PageMax = 200;
}

/// <summary>What the journal and the document itself both show. A document older than the numbering has no number.</summary>
internal sealed record StockDocumentHeader(
    Guid Id,
    string Kind,
    string? Number,
    DateOnly DocumentDate,
    string Status,
    Guid WarehouseId,
    Guid? TargetWarehouseId,
    string? Comment,
    DateTimeOffset? CancelledAt,
    Guid? CancelledBy,
    Guid? ReversalDocumentId,
    Guid? EmployeeId = null,
    string? EmployeeName = null,
    Guid? CancelledEmployeeId = null,
    string? CancelledEmployeeName = null,
    string? SupplierName = null,
    string? SupplierDocumentNumber = null,
    string? TransitState = null,
    string? CancelReason = null);

/// <summary>
/// A journal row. <c>HasZeroCost</c> is true where posting the document warned about a zero cost. <c>Transit</c> is set on a
/// transfer sent in two steps only. <c>TotalCost</c> is set on a goods receipt only: what its lines brought into stock, as posted.
/// </summary>
internal sealed record StockDocumentRow(
    StockDocumentHeader Header, int LineCount, bool HasZeroCost, StockTransitProgress? Transit = null, Money? TotalCost = null);

/// <summary>
/// How far a transfer sent in two steps is: <c>Received</c> once the receiving side has recorded anything, <c>Differed</c> once
/// anything did not simply arrive (short, sent back, returned or written off), and per sent line still open what is on the way and
/// how much of that is going back.
/// </summary>
internal sealed record StockTransitProgress(bool Received, bool Differed, IReadOnlyList<StockOpenLine> Open);

internal sealed record StockOpenLine(Guid ProductId, decimal Quantity, decimal GoingBack);

internal sealed record StockDocumentList(IReadOnlyList<StockDocumentRow> Items, Guid? NextCursor);

/// <summary>
/// The report's filters. <c>From</c> and <c>To</c> are days, both included, of the action that first recorded the difference.
/// <c>All</c> asks for every row at once, for a file; otherwise the answer is one page after <c>Cursor</c>.
/// </summary>
internal sealed record TransferDifferenceFilter(
    DateOnly? From,
    DateOnly? To,
    Guid? FromWarehouseId,
    Guid? ToWarehouseId,
    Guid? ProductId,
    string? Reason,
    Guid? Cursor = null,
    int? Limit = null,
    bool All = false);

/// <summary>One row of the report with the header of its transfer.</summary>
internal sealed record TransferDifferenceRow(
    Guid DocumentId,
    string Number,
    DateOnly SentDate,
    Guid FromWarehouseId,
    Guid ToWarehouseId,
    TransferDifference Difference);

/// <summary>A page of the report. The count and the two cost totals are of every row the filters leave, not of the page.</summary>
internal sealed record TransferDifferenceList(
    IReadOnlyList<TransferDifferenceRow> Items,
    Guid? NextCursor,
    int Count,
    decimal WrittenOffCost,
    decimal StillOpenCost,
    Currency Currency);

/// <summary>
/// <c>ReversalLines</c> are the movements that took a cancelled opening back, with their signs; empty on any other document.
/// <c>Receipts</c> are the actions on a transfer sent in two steps, oldest first; empty on any other document.
/// <c>SalesOrder</c> is the order a transfer was sent for; null on any other document.
/// </summary>
internal sealed record StockDocumentDetail(
    StockDocumentHeader Header,
    IReadOnlyList<StockDocumentLineView> Lines,
    IReadOnlyList<StockDocumentLineView> ReversalLines,
    IReadOnlyList<StockTransferReceiptView> Receipts,
    StockDocumentOrder? SalesOrder = null);

/// <summary>The customer order a transfer was sent for. <c>Number</c> is empty for an order that has none.</summary>
internal sealed record StockDocumentOrder(Guid Id, string? Number);

/// <summary>One action on a transfer: what was done, when, and by whom.</summary>
internal sealed record StockTransferReceiptView(
    Guid Id,
    string Kind,
    DateOnly Date,
    Guid? RecordedBy,
    DateTimeOffset RecordedAt,
    Guid EmployeeId,
    string EmployeeName,
    string? Note,
    IReadOnlyList<StockTransferReceiptLineView> Lines);

/// <summary>One outcome of one line; <c>LineNo</c> is the document line's, and is empty for a wrong item.</summary>
internal sealed record StockTransferReceiptLineView(
    int? LineNo,
    Guid ProductId,
    string Outcome,
    decimal Quantity,
    Money Cost,
    string? Reason,
    string? Note);

/// <summary>
/// One line as it was entered: the quantity and the cost of an issue or a transfer are positive, and a moved product is one line, not
/// one per warehouse. A <c>legacy</c> document keeps the signs of its movements, because nothing says which way it went.
/// </summary>
/// <remarks><c>Open</c> and <c>GoingBack</c> are set on a transfer sent in two steps: what of the line is still on the way, and how much of that is going back.</remarks>
internal sealed record StockDocumentLineView(
    int LineNo,
    Guid ProductId,
    decimal Quantity,
    decimal UnitCost,
    Money TotalCost,
    Guid? StateId = null,
    decimal? Open = null,
    decimal? GoingBack = null,
    Guid? CharacteristicId = null);

/// <summary>A posted stock document. The posting's id is the document's id.</summary>
internal sealed record StockDocumentView(
    StockPostingResult Posting,
    string Number,
    DateOnly DocumentDate,
    string Status,
    IReadOnlyList<string> Warnings,
    Guid? EmployeeId = null,
    string? EmployeeName = null);

/// <summary>What a posted document may say about itself; a warning refuses nothing.</summary>
internal static class StockDocumentWarnings
{
    /// <summary>A received line has unit cost 0, which lowers the average cost of the product.</summary>
    public const string UnitCostZero = "unit_cost_zero";

    /// <summary>An issued or moved line cost 0 in total.</summary>
    public const string IssueCostZero = "issue_cost_zero";
}
