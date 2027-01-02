using ErpCore.SharedKernel;

namespace ErpCore.Modules.Inventory.Application;

/// <summary>
/// A receipt or a transfer as somebody saves it to go on later (ERPCO-807). <c>Kind</c> cannot change once the draft is there. Without
/// <c>EmployeeId</c> it is the signed-in user's own. <c>DocumentDate</c> is the date chosen for a receipt (ERPCO-1071); without it the
/// draft takes the company's day of the save.
/// </summary>
internal sealed record StockDraftInput(
    string? Kind,
    Guid WarehouseId,
    Guid? TargetWarehouseId,
    Guid? SupplierId,
    string? SupplierDocumentNumber,
    string? Comment,
    Guid? EmployeeId,
    IReadOnlyList<StockDraftLineInput> Lines,
    DateOnly? DocumentDate = null);

/// <summary>
/// A typed line; a quantity or a cost may be missing. <c>Id</c> names the line it was before: somebody who may not see costs sends it
/// back so that the cost another person typed stays.
/// </summary>
internal sealed record StockDraftLineInput(
    Guid? Id,
    Guid ProductId,
    decimal? Quantity,
    decimal? UnitCost,
    Guid? StateId,
    Guid? CharacteristicId,
    string? Characteristic);

/// <summary>
/// What the list and the draft itself both show. <c>SavedOn</c> is the draft's date: the one chosen for a receipt, else the company's day of the last save. <c>AgeDays</c> the company's
/// days since the first one; <c>Old</c> is more than 30 of them. <c>TotalCost</c> is what the lines with a quantity and a cost come to,
/// of a receipt only.
/// </summary>
internal sealed record StockDraftSummary(
    Guid Id,
    string Kind,
    Guid WarehouseId,
    Guid? TargetWarehouseId,
    string? SupplierName,
    DateOnly SavedOn,
    DateTimeOffset CreatedAt,
    int AgeDays,
    bool Old,
    Guid? EmployeeId,
    string? EmployeeName,
    bool DeletionMarked,
    int Version,
    int LineCount,
    Money? TotalCost);

internal sealed record StockDraftList(IReadOnlyList<StockDraftSummary> Items, Guid? NextCursor);

internal sealed record StockDraftView(
    StockDraftSummary Summary,
    Guid? SupplierId,
    string? SupplierDocumentNumber,
    string? Comment,
    IReadOnlyList<StockDraftLineView> Lines);

internal sealed record StockDraftLineView(
    Guid Id,
    int LineNo,
    Guid ProductId,
    decimal? Quantity,
    decimal? UnitCost,
    Guid? StateId,
    Guid? CharacteristicId,
    string? Characteristic);

/// <summary>The filter of the list of drafts; <c>WarehouseId</c> matches either side of a transfer.</summary>
internal sealed record StockDraftFilter(string? Kind, Guid? WarehouseId, Guid? Cursor, int? Limit);
