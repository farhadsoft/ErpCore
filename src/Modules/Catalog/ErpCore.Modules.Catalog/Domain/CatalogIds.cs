using ErpCore.SharedKernel;

namespace ErpCore.Modules.Catalog.Domain;

internal readonly record struct ProductId(Guid Value) : IStronglyTypedId
{
    public static ProductId New() => new(Guid.CreateVersion7());
}

internal readonly record struct ProductBarcodeId(Guid Value) : IStronglyTypedId
{
    public static ProductBarcodeId New() => new(Guid.CreateVersion7());
}

internal readonly record struct PriceListId(Guid Value) : IStronglyTypedId
{
    public static PriceListId New() => new(Guid.CreateVersion7());
}

internal readonly record struct PriceListItemId(Guid Value) : IStronglyTypedId
{
    public static PriceListItemId New() => new(Guid.CreateVersion7());
}

internal readonly record struct VatRateSettingId(Guid Value) : IStronglyTypedId
{
    public static VatRateSettingId New() => new(Guid.CreateVersion7());
}

internal readonly record struct ProductGroupId(Guid Value) : IStronglyTypedId
{
    public static ProductGroupId New() => new(Guid.CreateVersion7());
}
