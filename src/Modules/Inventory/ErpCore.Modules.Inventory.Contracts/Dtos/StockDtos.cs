using ErpCore.SharedKernel;

namespace ErpCore.Modules.Inventory.Contracts;

/// <summary>One row of <c>inventory.stock_movements</c>: signed quantity and signed total cost, the unit cost positive.</summary>
public sealed record StockMovementDto(
    Guid Id,
    Guid DocumentId,
    int LineNo,
    string Kind,
    Guid WarehouseId,
    Guid ProductId,
    decimal Quantity,
    decimal UnitCost,
    Money TotalCost,
    DateTimeOffset OccurredAt,
    DateOnly? DocumentDate = null);
