using ErpCore.SharedKernel;

namespace ErpCore.Modules.Inventory.Contracts;

/// <summary>
/// One stock movement, published after the transaction that recorded it committed. <paramref name="Quantity"/> and
/// <paramref name="TotalCost"/> are signed the same way: positive into a warehouse, negative out of it. A transfer publishes one
/// negative and one positive movement. <paramref name="SourceKey"/> is the document that caused the movement, when there is one
/// (<c>sales:invoice:…</c>), so a consumer can tell a sales-driven movement from a warehouse one.
/// <paramref name="DocumentDate"/> is the company's calendar date of the movement; it is empty only on an event stored before GH #53.
/// <paramref name="ReversesMovementId"/> is set on an <c>opening_cancel</c> movement: the movement it takes back.
/// <paramref name="ReceiptCost"/> is set on a <c>receipt_cancel</c> movement: the receipt's own positive cost taken out of GRNI.
/// </summary>
public sealed record StockMoved(
    Guid MovementId,
    TenantId TenantId,
    Guid DocumentId,
    string Kind,
    Guid WarehouseId,
    Guid ProductId,
    decimal Quantity,
    Money TotalCost,
    DateTimeOffset OccurredAt,
    string? SourceKey,
    Guid? ActorUserId,
    DateOnly? DocumentDate = null,
    Guid? ReversesMovementId = null,
    Money? ReceiptCost = null) : ICompanyEvent;
