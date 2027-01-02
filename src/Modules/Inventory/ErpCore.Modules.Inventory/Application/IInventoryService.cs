using ErpCore.Modules.Catalog.Contracts;
using ErpCore.Modules.Inventory.Contracts;
using ErpCore.Modules.Sales.Contracts;
using ErpCore.SharedKernel;

namespace ErpCore.Modules.Inventory.Application;

/// <summary>
/// The inventory use cases that are not a plain movement: warehouses, the company settings, stock counts and the movement list.
/// A receipt, issue or transfer is <see cref="IStockDocumentService"/>; Sales posts through <see cref="IStockService"/>.
/// </summary>
internal interface IInventoryService
{
    Task<Result<IReadOnlyList<WarehouseDto>>> ListWarehousesAsync(CancellationToken cancellationToken);

    Task<Result<WarehouseDto>> CreateWarehouseAsync(WarehouseInput input, CancellationToken cancellationToken);

    Task<Result<WarehouseDto>> UpdateWarehouseAsync(Guid id, WarehouseInput input, CancellationToken cancellationToken);

    Task<Result<InventorySettingsDto>> GetSettingsAsync(CancellationToken cancellationToken);

    Task<Result<InventorySettingsDto>> SetSettingsAsync(InventorySettingsInput input, CancellationToken cancellationToken);

    Task<Result<StockCountView>> CreateCountAsync(CountInput input, CancellationToken cancellationToken);

    /// <summary>Replaces the lines of a draft under the count's row lock; <paramref name="version"/>, when given, must be the stored one.</summary>
    Task<Result<StockCountView>> SetCountLinesAsync(
        Guid id,
        IReadOnlyList<CountLineInput> lines,
        int? version,
        CancellationToken cancellationToken);

    /// <summary>
    /// The open transfers to and from the warehouse, of the named products or of all. A warehouse the company does not have has none.
    /// </summary>
    Task<IReadOnlyList<OpenTransferView>> OpenTransfersAsync(Guid warehouseId, IReadOnlyCollection<Guid> productIds, CancellationToken cancellationToken);

    /// <summary>Posts one adjustment per counted difference, in one transaction with the count's own status change.</summary>
    Task<Result<StockCountView>> PostCountAsync(Guid id, Guid? employeeId, int? version, CancellationToken cancellationToken);

    /// <summary>
    /// The unposted invoices and returns of a warehouse that hold one of the products about to be counted there (decision 148). It only
    /// warns: nothing here or at posting refuses a count because of them.
    /// </summary>
    Task<Result<UnpostedSalesInfo>> UnpostedSalesAsync(
        Guid warehouseId,
        IReadOnlyList<Guid>? productIds,
        CancellationToken cancellationToken);

    /// <summary>The company's stock counts, newest first, filtered by status, warehouse and the day they were started (UTC, inclusive).</summary>
    Task<Result<StockCountList>> ListCountsAsync(CountFilter filter, CancellationToken cancellationToken);

    Task<Result<StockCountView>> GetCountAsync(Guid id, CancellationToken cancellationToken);

    Task<Result<MovementList>> ListMovementsAsync(MovementFilter filter, CancellationToken cancellationToken);

    /// <summary>
    /// The quantity on hand, reserved goods included, of 1 to <see cref="StockQuantityView.MaxProducts"/> products in one warehouse or in
    /// all of them. Only quantities that are not zero, ordered by product and warehouse; an id the company does not have gives no row.
    /// </summary>
    Task<Result<IReadOnlyList<StockQuantityView>>> StockQuantitiesAsync(
        IReadOnlyCollection<Guid> productIds,
        Guid? warehouseId,
        CancellationToken cancellationToken);

    /// <summary>
    /// Everything that lies in one warehouse, with the name, code and unit of each product: the goods of a stock count, in one read.
    /// Only quantities that are not zero; a switched-off product still in stock is listed. A warehouse outside the member's is refused.
    /// </summary>
    Task<Result<IReadOnlyList<WarehouseGoodsView>>> WarehouseGoodsAsync(Guid warehouseId, CancellationToken cancellationToken);

    /// <summary>
    /// The quantity on hand of each value of the characteristic (plan 58 part B: a series, say) of 1 to
    /// <see cref="StockQuantityView.MaxProducts"/> products, in the New state, the one a line that names no state takes; reserved goods
    /// included. Only quantities that are not zero, only of the member's own warehouses; a warehouse outside them is refused.
    /// </summary>
    Task<Result<IReadOnlyList<CharacteristicStockView>>> CharacteristicStockAsync(
        IReadOnlyCollection<Guid> productIds,
        Guid? warehouseId,
        CancellationToken cancellationToken);
}

/// <summary>A product that lies in a warehouse: how much of it, and what it is called; no cost.</summary>
internal sealed record WarehouseGoodsView(StockQuantityView Stock, ProductLabel Product);

/// <summary>How much of one value of a product one warehouse holds; no cost.</summary>
internal sealed record CharacteristicStockView(
    Guid ProductId,
    Guid WarehouseId,
    Guid CharacteristicId,
    string Characteristic,
    bool IsActive,
    decimal Quantity);

/// <summary>
/// How much of a product one warehouse holds. It has no cost, so the answer needs no cost permission. <see cref="Parts"/> and
/// <see cref="SellableQuantity"/> are set only when some of it is of a series or not New, and only for a warehouse in the member's
/// locations.
/// </summary>
internal sealed record StockQuantityView(
    Guid ProductId,
    Guid WarehouseId,
    decimal Quantity,
    IReadOnlyList<StockPart>? Parts = null,
    decimal? SellableQuantity = null)
{
    /// <summary>The most different products one request may ask for.</summary>
    public const int MaxProducts = 100;
}

/// <summary>
/// The body of a warehouse creation or change: <c>{"code":"MAIN","name":"Main","isActive":true,"kind":"shop"}</c>. Without a
/// <c>kind</c> a new warehouse is a <c>warehouse</c> and a changed one keeps its own.
/// </summary>
internal sealed record WarehouseInput(string? Code, string? Name, bool IsActive, string? Kind = null);

internal sealed record WarehouseDto(Guid Id, string Code, string Name, bool IsActive, int Version, string Kind);

/// <summary>The company's inventory settings; a company without a row uses the defaults (negative stock is refused).</summary>
internal sealed record InventorySettingsDto(bool AllowNegativeStock, bool RequireTransferReceipt, bool UseCharacteristics);

/// <remarks>A switch left out keeps its value.</remarks>
internal sealed record InventorySettingsInput(
    bool AllowNegativeStock, bool? RequireTransferReceipt = null, bool? UseCharacteristics = null);

/// <summary>The body of a count creation: <c>{"warehouseId":"…","lines":[{"productId":"…","countedQuantity":7}]}</c>.</summary>
internal sealed record CountInput(Guid WarehouseId, IReadOnlyList<CountLineInput>? Lines);

/// <summary>
/// <c>Recounted</c> says the person counted the line again, so its book quantity is read again. <c>CharacteristicId</c> names the
/// counted value of the product's characteristic; <c>Characteristic</c> is the value typed as text instead, which is found or added to
/// the product's list when the line is saved.
/// </summary>
internal sealed record CountLineInput(
    Guid ProductId, decimal CountedQuantity, bool Recounted = false, Guid? CharacteristicId = null, string? Characteristic = null);

internal sealed record StockCountView(
    Guid Id,
    Guid WarehouseId,
    string Status,
    Guid? DocumentId,
    string? Number,
    DateOnly? DocumentDate,
    IReadOnlyList<CountLineView> Lines,
    Guid? EmployeeId = null,
    string? EmployeeName = null,
    int Version = 1,
    IReadOnlyList<OpenTransferView>? OpenTransfers = null);

/// <summary>
/// Goods of one product on the way on one transfer, seen from the warehouse asked about: <c>Direction</c> says whether it is the
/// receiving or the sending side, <c>GoingBack</c> is the part of <c>Quantity</c> the receiving side sent back.
/// </summary>
internal sealed record OpenTransferView(
    Guid DocumentId,
    string? Number,
    string Direction,
    Guid OtherWarehouseId,
    Guid ProductId,
    decimal Quantity,
    decimal GoingBack)
{
    public const string ToWarehouse = "to_warehouse";
    public const string FromWarehouse = "from_warehouse";
}

/// <summary>
/// The stock count list filter; <c>Status</c> is <c>draft</c> or <c>posted</c>, and <c>Cursor</c> is the id of the last count of the
/// page before.
/// </summary>
internal sealed record CountFilter(
    string? Status,
    Guid? WarehouseId,
    DateOnly? From,
    DateOnly? To,
    int Take = CountFilter.ListTake,
    Guid? Cursor = null)
{
    /// <summary>The most counts one list answer carries (a company counts a warehouse a few times a year); an export asks for up to the export cap.</summary>
    public const int ListTake = 500;
}

/// <summary>One page of counts; <c>NextCursor</c> is null on the last one.</summary>
internal sealed record StockCountList(IReadOnlyList<StockCountSummary> Items, Guid? NextCursor);

internal sealed record StockCountSummary(
    Guid Id,
    Guid WarehouseId,
    string Status,
    Guid? DocumentId,
    DateTimeOffset CreatedAt,
    DateTimeOffset? PostedAt,
    int LineCount,
    string? Number,
    DateOnly? DocumentDate,
    Guid? EmployeeId = null,
    string? EmployeeName = null);

internal sealed record CountLineView(
    Guid Id, Guid ProductId, decimal CountedQuantity, decimal? ExpectedQuantity, Guid? CharacteristicId = null);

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
    int MaxLimit = MovementFilter.PageMax,
    bool Named = false)
{
    /// <summary>The largest page the list serves; an export raises it to the export cap.</summary>
    public const int PageMax = 200;
}

/// <summary>
/// One page of movements, newest first, with the names of the warehouses the page names and, when the filter asks for them, the
/// document of each movement by movement id.
/// </summary>
internal sealed record MovementList(
    IReadOnlyList<StockMovementDto> Items,
    Guid? NextCursor,
    IReadOnlyDictionary<Guid, string>? WarehouseNames = null,
    IReadOnlyDictionary<Guid, MoveDocument>? Documents = null);

/// <summary>
/// A document behind a movement, as a refusal or the movements list names it. <see cref="Kind"/> is a stock document's kind,
/// <c>count</c>, <c>invoice</c> or <c>credit_note</c>.
/// </summary>
internal sealed record MoveDocument(string Kind, Guid Id, string Number);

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

    /// <summary>How the key of a sales return starts: the only receipt that may carry a negative unit cost (GH #935).</summary>
    public const string SalesReturnKeyPrefix = SalesKeyPrefix + "credit:";

    /// <summary>
    /// How every key this module stamps on its own documents starts (<c>inventory:count:{id}</c>). A source key posts once, so a typed
    /// key of this form would block the document it names; the public posting routes refuse it as well.
    /// </summary>
    public const string InventoryKeyPrefix = "inventory:";

    public const string SalesInvoice = "sales.invoice";

    public const string SalesCreditNote = "sales.credit_note";

    public static string? KeyFor(string? sourceType, Guid sourceId) => sourceType switch
    {
        SalesInvoice => $"sales:invoice:{sourceId}",
        SalesCreditNote => $"sales:credit:{sourceId}",
        _ => null,
    };
}
