using ErpCore.Modules.Inventory.Contracts;
using ErpCore.SharedKernel;

namespace ErpCore.Modules.Inventory.Application;

/// <summary>
/// The inventory use cases that are not a plain movement: warehouses, the company settings, stock counts and the movement list.
/// Posting itself is <see cref="IStockService"/>, the same interface Sales uses.
/// </summary>
internal interface IInventoryService
{
    Task<Result<IReadOnlyList<WarehouseDto>>> ListWarehousesAsync(CancellationToken cancellationToken);

    Task<Result<WarehouseDto>> CreateWarehouseAsync(WarehouseInput input, CancellationToken cancellationToken);

    Task<Result<WarehouseDto>> UpdateWarehouseAsync(Guid id, WarehouseInput input, CancellationToken cancellationToken);

    Task<Result<InventorySettingsDto>> GetSettingsAsync(CancellationToken cancellationToken);

    Task<Result<InventorySettingsDto>> SetSettingsAsync(InventorySettingsInput input, CancellationToken cancellationToken);

    Task<Result<StockCountView>> CreateCountAsync(CountInput input, CancellationToken cancellationToken);

    Task<Result<StockCountView>> SetCountLinesAsync(Guid id, IReadOnlyList<CountLineInput> lines, CancellationToken cancellationToken);

    /// <summary>Posts one adjustment per counted difference, in one transaction with the count's own status change.</summary>
    Task<Result<StockCountView>> PostCountAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>The company's stock counts, newest first, filtered by status, warehouse and the day they were started (UTC, inclusive).</summary>
    Task<Result<IReadOnlyList<StockCountSummary>>> ListCountsAsync(CountFilter filter, CancellationToken cancellationToken);

    Task<Result<StockCountView>> GetCountAsync(Guid id, CancellationToken cancellationToken);

    Task<Result<MovementList>> ListMovementsAsync(MovementFilter filter, CancellationToken cancellationToken);
}

/// <summary>The body of a warehouse creation or change: <c>{"code":"MAIN","name":"Main","isActive":true}</c>.</summary>
internal sealed record WarehouseInput(string? Code, string? Name, bool IsActive);

internal sealed record WarehouseDto(Guid Id, string Code, string Name, bool IsActive, int Version);

/// <summary>The company's inventory settings; a company without a row uses the defaults (negative stock is refused).</summary>
internal sealed record InventorySettingsDto(bool AllowNegativeStock);

internal sealed record InventorySettingsInput(bool AllowNegativeStock);

/// <summary>The body of a count creation: <c>{"warehouseId":"…","lines":[{"productId":"…","countedQuantity":7}]}</c>.</summary>
internal sealed record CountInput(Guid WarehouseId, IReadOnlyList<CountLineInput>? Lines);

internal sealed record CountLineInput(Guid ProductId, decimal CountedQuantity);

internal sealed record StockCountView(
    Guid Id,
    Guid WarehouseId,
    string Status,
    Guid? DocumentId,
    IReadOnlyList<CountLineView> Lines);

/// <summary>The stock count list filter; <c>Status</c> is <c>draft</c> or <c>posted</c>.</summary>
internal sealed record CountFilter(string? Status, Guid? WarehouseId, DateOnly? From, DateOnly? To, int Take = CountFilter.ListTake)
{
    /// <summary>The most counts one list answer carries (a company counts a warehouse a few times a year); an export asks for up to the export cap.</summary>
    public const int ListTake = 500;
}

internal sealed record StockCountSummary(
    Guid Id,
    Guid WarehouseId,
    string Status,
    Guid? DocumentId,
    DateTimeOffset CreatedAt,
    DateTimeOffset? PostedAt,
    int LineCount);

internal sealed record CountLineView(Guid Id, Guid ProductId, decimal CountedQuantity, decimal? ExpectedQuantity);

/// <summary>
/// The movement journal filter. <c>From</c> and <c>To</c> bound the day the movement happened, inclusive, in UTC: a movement's
/// <c>occurredAt</c> is stored as an instant, and the company's own time zone is not applied here. <c>SourceKey</c> keeps only the
/// movements one document posted (see <see cref="MovementSources"/>).
/// </summary>
internal sealed record MovementFilter(
    Guid? ProductId,
    Guid? WarehouseId,
    int? Limit,
    Guid? Cursor,
    DateOnly? From = null,
    DateOnly? To = null,
    string? SourceKey = null,
    int MaxLimit = MovementFilter.PageMax)
{
    /// <summary>The largest page the list serves; an export raises it to the export cap.</summary>
    public const int PageMax = 200;
}

/// <summary>One page of movements, newest first, with the names of the warehouses the page names.</summary>
internal sealed record MovementList(
    IReadOnlyList<StockMovementDto> Items,
    Guid? NextCursor,
    IReadOnlyDictionary<Guid, string>? WarehouseNames = null);

/// <summary>
/// The sales documents whose stock movements can be listed by document, and the source key Sales stamps on them when it posts
/// (SalesService: <c>sales:invoice:{id}</c> for an invoice's issue, <c>sales:credit:{id}</c> for a credit note's return). The key
/// format is Sales' own; the document movement tests post real documents, so a change there turns them red.
/// </summary>
internal static class MovementSources
{
    /// <summary>
    /// How every key Sales stamps starts. The ledger rule and the stock reconciliation read a movement with such a key as one an
    /// invoice already accounts for, so the public posting routes refuse it (GH #772); only the in-process call from Sales may use it.
    /// </summary>
    public const string SalesKeyPrefix = "sales:";

    public const string SalesInvoice = "sales.invoice";

    public const string SalesCreditNote = "sales.credit_note";

    public static string? KeyFor(string? sourceType, Guid sourceId) => sourceType switch
    {
        SalesInvoice => $"sales:invoice:{sourceId}",
        SalesCreditNote => $"sales:credit:{sourceId}",
        _ => null,
    };
}
