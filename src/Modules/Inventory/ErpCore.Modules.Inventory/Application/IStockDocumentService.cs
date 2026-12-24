using ErpCore.Modules.Inventory.Contracts;
using ErpCore.SharedKernel;

namespace ErpCore.Modules.Inventory.Application;

/// <summary>
/// Stock documents: a receipt, issue, transfer or opening stock with a header and a number of its own. Everything but Sales posts through here;
/// Sales posts through <see cref="IStockService"/>, because its invoice is the document.
/// </summary>
internal interface IStockDocumentService
{
    /// <summary>Creates the document and posts it, in one transaction this service owns.</summary>
    Task<Result<StockDocumentView>> PostAsync(StockPosting posting, Guid? employeeId, CancellationToken cancellationToken);

    /// <summary>
    /// Creates an opening stock document dated <paramref name="asOf"/> and posts it, or refuses it before anything is written: the
    /// date, the company's country and its chart of accounts here, the products with the posting.
    /// </summary>
    Task<Result<StockDocumentView>> PostOpeningAsync(StockPosting posting, DateOnly? asOf, Guid? employeeId, CancellationToken cancellationToken);

    /// <summary>
    /// Cancels an opening stock document: reversal movements take its stock and journal entry back, and the document stays, marked
    /// cancelled. Refused if it is already cancelled or a product of it has moved in the warehouse since.
    /// </summary>
    Task<Result<StockDocumentDetail>> CancelOpeningAsync(Guid id, Guid? employeeId, CancellationToken cancellationToken);

    /// <summary>The company's stock documents, latest document date first, in keyset pages.</summary>
    Task<Result<StockDocumentList>> ListAsync(StockDocumentFilter filter, CancellationToken cancellationToken);

    /// <summary>One document with its lines, or <c>inventory.not_found</c>.</summary>
    Task<Result<StockDocumentDetail>> GetAsync(Guid id, CancellationToken cancellationToken);
}

/// <summary>
/// The journal filter. <c>From</c> and <c>To</c> bound the document date, inclusive; <c>WarehouseId</c> matches either side of a
/// transfer; <c>Cursor</c> is the id of the last document of the page before.
/// </summary>
internal sealed record StockDocumentFilter(string? Kind, Guid? WarehouseId, DateOnly? From, DateOnly? To, Guid? Cursor, int? Limit)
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
    string? SupplierDocumentNumber = null);

/// <summary>A journal row. <c>HasZeroCost</c> is true where posting the document warned about a zero cost.</summary>
internal sealed record StockDocumentRow(StockDocumentHeader Header, int LineCount, bool HasZeroCost);

internal sealed record StockDocumentList(IReadOnlyList<StockDocumentRow> Items, Guid? NextCursor);

/// <summary>
/// <c>ReversalLines</c> are the movements that took a cancelled opening back, with their signs; empty on any other document.
/// </summary>
internal sealed record StockDocumentDetail(
    StockDocumentHeader Header,
    IReadOnlyList<StockDocumentLineView> Lines,
    IReadOnlyList<StockDocumentLineView> ReversalLines);

/// <summary>
/// One line as it was entered: the quantity and the cost of an issue or a transfer are positive, and a moved product is one line, not
/// one per warehouse. A <c>legacy</c> document keeps the signs of its movements, because nothing says which way it went.
/// </summary>
internal sealed record StockDocumentLineView(
    int LineNo,
    Guid ProductId,
    decimal Quantity,
    decimal UnitCost,
    Money TotalCost,
    Guid? StateId = null);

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
