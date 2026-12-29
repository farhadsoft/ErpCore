using ErpCore.SharedKernel;

namespace ErpCore.Modules.Inventory.Domain;

internal readonly record struct WarehouseId(Guid Value) : IStronglyTypedId
{
    public static WarehouseId New() => new(Guid.CreateVersion7());
}

internal readonly record struct StockMovementId(Guid Value) : IStronglyTypedId, IComparable<StockMovementId>
{
    public static StockMovementId New() => new(Guid.CreateVersion7());

    public int CompareTo(StockMovementId other) => Value.CompareTo(other.Value);

    public static bool operator >(StockMovementId left, StockMovementId right) => left.CompareTo(right) > 0;

    public static bool operator <(StockMovementId left, StockMovementId right) => left.CompareTo(right) < 0;
}

internal readonly record struct StockBalanceId(Guid Value) : IStronglyTypedId
{
    public static StockBalanceId New() => new(Guid.CreateVersion7());
}

internal readonly record struct StockBalancePartId(Guid Value) : IStronglyTypedId
{
    public static StockBalancePartId New() => new(Guid.CreateVersion7());
}

internal readonly record struct InventorySettingsId(Guid Value) : IStronglyTypedId
{
    public static InventorySettingsId New() => new(Guid.CreateVersion7());
}

/// <summary>A stock document's id, which its movements carry as their document id.</summary>
internal readonly record struct StockDocumentId(Guid Value) : IStronglyTypedId, IComparable<StockDocumentId>
{
    public static StockDocumentId New() => new(Guid.CreateVersion7());

    public int CompareTo(StockDocumentId other) => Value.CompareTo(other.Value);

    public static bool operator >(StockDocumentId left, StockDocumentId right) => left.CompareTo(right) > 0;

    public static bool operator <(StockDocumentId left, StockDocumentId right) => left.CompareTo(right) < 0;
}

/// <summary>One line of a receipt or a transfer that is saved and not posted yet.</summary>
internal readonly record struct StockDocumentDraftLineId(Guid Value) : IStronglyTypedId
{
    public static StockDocumentDraftLineId New() => new(Guid.CreateVersion7());
}

internal readonly record struct StockCountId(Guid Value) : IStronglyTypedId, IComparable<StockCountId>
{
    public static StockCountId New() => new(Guid.CreateVersion7());

    public int CompareTo(StockCountId other) => Value.CompareTo(other.Value);

    public static bool operator >(StockCountId left, StockCountId right) => left.CompareTo(right) > 0;

    public static bool operator <(StockCountId left, StockCountId right) => left.CompareTo(right) < 0;
}

internal readonly record struct StockCountLineId(Guid Value) : IStronglyTypedId
{
    public static StockCountLineId New() => new(Guid.CreateVersion7());
}

/// <summary>One action on a transfer whose goods are on the way.</summary>
internal readonly record struct StockTransferReceiptId(Guid Value) : IStronglyTypedId
{
    public static StockTransferReceiptId New() => new(Guid.CreateVersion7());
}

internal readonly record struct StockTransferReceiptLineId(Guid Value) : IStronglyTypedId
{
    public static StockTransferReceiptLineId New() => new(Guid.CreateVersion7());
}

/// <summary>
/// A state goods can be in (plan 58). The company's built-in New has a fixed id of its own, so nothing has to look it up: the company's
/// id. Its row is written when the company switches states on; on lines and movements an empty state means New, and only a balance part
/// names New by this id.
/// </summary>
internal readonly record struct StockStateId(Guid Value) : IStronglyTypedId
{
    public static StockStateId New() => new(Guid.CreateVersion7());

    public static StockStateId BuiltInNew(TenantId tenantId) => new(tenantId.Value);
}
