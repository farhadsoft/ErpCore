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

internal readonly record struct PriceSettingDocumentId(Guid Value) : IStronglyTypedId
{
    public static PriceSettingDocumentId New() => new(Guid.CreateVersion7());
}

internal readonly record struct PriceSettingListId(Guid Value) : IStronglyTypedId
{
    public static PriceSettingListId New() => new(Guid.CreateVersion7());
}

internal readonly record struct PriceSettingLineId(Guid Value) : IStronglyTypedId
{
    public static PriceSettingLineId New() => new(Guid.CreateVersion7());
}

internal readonly record struct PriceSettingCellId(Guid Value) : IStronglyTypedId
{
    public static PriceSettingCellId New() => new(Guid.CreateVersion7());
}

internal readonly record struct PriceSettingsId(Guid Value) : IStronglyTypedId
{
    public static PriceSettingsId New() => new(Guid.CreateVersion7());
}

internal readonly record struct ArticleSettingsId(Guid Value) : IStronglyTypedId
{
    public static ArticleSettingsId New() => new(Guid.CreateVersion7());
}

internal readonly record struct ProductCharacteristicId(Guid Value) : IStronglyTypedId
{
    public static ProductCharacteristicId New() => new(Guid.CreateVersion7());
}

internal readonly record struct ProductCardPriceId(Guid Value) : IStronglyTypedId
{
    public static ProductCardPriceId New() => new(Guid.CreateVersion7());
}
