namespace ErpCore.Modules.Inventory.Contracts;

/// <summary>
/// The goods receipts a company owes its suppliers for, with what each cost. Posted ones only, not the cancelled ones; the return of
/// sold goods, opening stock and count differences are no receipts and nobody is owed for them.
///
/// It answers with a cost and checks no permission: a route that shows any of it requires <see cref="InventoryPermissions.CostRead"/>.
/// </summary>
public interface ISupplierReceiptQuery
{
    /// <summary>The receipts of one supplier, or of all and of none with null, in the order they were posted.</summary>
    Task<IReadOnlyList<SupplierReceipt>> ListAsync(Guid? supplierId, CancellationToken cancellationToken);
}

/// <summary>
/// One receipt. <see cref="Total"/> is the sum of its movements as each was rounded, which is what the ledger booked.
/// <see cref="SupplierId"/> is null when nobody was named.
/// </summary>
public sealed record SupplierReceipt(
    Guid DocumentId,
    Guid? SupplierId,
    string? SupplierName,
    string? Number,
    DateOnly Date,
    DateTimeOffset PostedAt,
    Guid WarehouseId,
    string WarehouseName,
    decimal Total);
