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

internal readonly record struct InventorySettingsId(Guid Value) : IStronglyTypedId
{
    public static InventorySettingsId New() => new(Guid.CreateVersion7());
}

internal readonly record struct StockCountId(Guid Value) : IStronglyTypedId
{
    public static StockCountId New() => new(Guid.CreateVersion7());
}

internal readonly record struct StockCountLineId(Guid Value) : IStronglyTypedId
{
    public static StockCountLineId New() => new(Guid.CreateVersion7());
}
