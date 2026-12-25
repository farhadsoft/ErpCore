using ErpCore.SharedKernel;

namespace ErpCore.Modules.Inventory.Contracts;

/// <summary>
/// One row of <c>inventory.stock_movements</c>: signed quantity and signed total cost, the unit cost positive. <see cref="StateId"/> is
/// the goods state of the quantity (plan 58); empty means New. <see cref="CharacteristicId"/> is the value of the product's
/// characteristic in Catalog; empty means none.
/// </summary>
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
    DateOnly? DocumentDate = null,
    Guid? StateId = null,
    Guid? CharacteristicId = null);
