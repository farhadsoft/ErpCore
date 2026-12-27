namespace ErpCore.Modules.Sales.Application;

/// <summary>What was sold at an order's older price, for whoever may override a price (decision 85). Posting writes the rows.</summary>
internal interface IOldPriceSales
{
    /// <summary>The rows of the member's shops, the latest posting first.</summary>
    Task<IReadOnlyList<OldPriceSaleView>> ListAsync(OldPriceSaleFilter filter, CancellationToken cancellationToken);
}

/// <summary><c>From</c> and <c>To</c> bound the invoice's issue date; <c>Cursor</c> is the last id of the page before;
/// <c>WarehouseId</c> narrows to one shop, inside the member's own.</summary>
internal sealed record OldPriceSaleFilter(DateOnly? From, DateOnly? To, int Limit, Guid? Cursor, Guid? WarehouseId = null);

/// <summary><c>Deposit</c> is money taken for the order: only a caller who may read payments is shown it.</summary>
internal sealed record OldPriceSaleView(
    Guid Id,
    DateOnly SoldOn,
    Guid OrderId,
    string OrderNumber,
    Guid InvoiceId,
    string? InvoiceNumber,
    int LineNo,
    Guid WarehouseId,
    Guid ProductId,
    string ProductName,
    string UnitCode,
    decimal Quantity,
    decimal UnitPrice,
    decimal DiscountPercent,
    decimal? LowestPrice,
    decimal Deposit,
    string Currency,
    Guid? CreatedBy,
    Guid PostedBy,
    DateTimeOffset RecordedAt);
