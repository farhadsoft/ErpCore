using ErpCore.SharedKernel;

namespace ErpCore.Modules.Catalog.Application;

/// <summary>
/// The catalog's use cases beyond the generic record form: the deletion mark, barcodes, price lists and the price valid on a date. Prices travel as decimal
/// strings, because a JSON number is a float to some clients and a price must not lose its last digit.
/// </summary>
internal interface ICatalogService
{
    /// <summary>Marks a product for deletion or removes the mark; repeating either changes nothing.</summary>
    Task<Result> SetDeletionMarkAsync(Guid productId, bool marked, CancellationToken cancellationToken);

    Task<Result<BarcodeView>> AddBarcodeAsync(Guid productId, BarcodeInput input, CancellationToken cancellationToken);

    Task<Result> DeleteBarcodeAsync(Guid productId, Guid barcodeId, CancellationToken cancellationToken);

    /// <summary>
    /// The barcode with exactly this code, spaces at the ends aside: one or none, since a code is unique in the company. The product may
    /// be inactive or marked for deletion; the caller decides what to do with it.
    /// </summary>
    Task<Result<IReadOnlyList<BarcodeView>>> FindBarcodeAsync(string? code, CancellationToken cancellationToken);

    Task<Result<IReadOnlyList<PriceListView>>> ListPriceListsAsync(CancellationToken cancellationToken);

    Task<Result<PriceListView>> CreatePriceListAsync(PriceListInput input, CancellationToken cancellationToken);

    Task<Result<PriceItemView>> UpsertPriceItemAsync(Guid priceListId, PriceItemInput input, CancellationToken cancellationToken);

    /// <summary>The price of a product in a list on a date: the item with the latest <c>validFrom</c> not after it.</summary>
    Task<Result<PriceItemView>> PriceAsync(Guid priceListId, Guid productId, DateOnly on, CancellationToken cancellationToken);
}

/// <summary>The body of a barcode creation: <c>{"code":"4006381333931","kind":"ean13"}</c>.</summary>
internal sealed record BarcodeInput(string? Code, string? Kind);

/// <summary>The body of a price list creation: <c>{"name":"Retail","isDefault":true}</c>.</summary>
internal sealed record PriceListInput(string? Name, bool IsDefault);

/// <summary>The body of a price upsert: <c>{"productId":"…","unitPrice":"12.5000","validFrom":"2026-01-01"}</c>.</summary>
internal sealed record PriceItemInput(Guid ProductId, string? UnitPrice, DateOnly? ValidFrom);

internal sealed record BarcodeView(Guid Id, Guid ProductId, string Code, string Kind);

internal sealed record PriceListView(Guid Id, string Name, bool IsDefault, string Currency, string? StandardKind);

/// <summary>One price: the amount as the decimal string the caller reads and sends, never a JSON number.</summary>
internal sealed record PriceItemView(Guid Id, Guid PriceListId, Guid ProductId, string UnitPrice, string ValidFrom);
