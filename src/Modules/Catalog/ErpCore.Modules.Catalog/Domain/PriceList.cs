using ErpCore.Infrastructure.Persistence;
using ErpCore.SharedKernel;

namespace ErpCore.Modules.Catalog.Domain;

/// <summary>
/// A named list of prices, for example "Retail" or "Wholesale". At most one list per company is the default, and every list keeps the
/// company's base currency from the moment it is created: a price list never changes currency.
/// </summary>
internal sealed class PriceList : ITenantOwned
{
    private PriceList()
    {
        Name = string.Empty;
        Currency = string.Empty;
    }

    public PriceListId Id { get; private set; }

    public TenantId TenantId { get; private set; }

    public string Name { get; private set; }

    public bool IsDefault { get; private set; }

    public string Currency { get; private set; }

    /// <summary>One of <see cref="StandardPriceKinds"/>, or null for a list the company added itself. Set once, never changed.</summary>
    public string? StandardKind { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset UpdatedAt { get; private set; }

    public static PriceList Create(TenantId tenantId, string name, bool isDefault, string currency, DateTimeOffset now) =>
        new()
        {
            Id = PriceListId.New(),
            TenantId = tenantId,
            Name = name.Trim(),
            IsDefault = isDefault,
            Currency = currency,
            CreatedAt = now,
            UpdatedAt = now,
        };

    /// <summary>One of the three lists every company has. The cost list is never the default.</summary>
    public static PriceList CreateStandard(
        TenantId tenantId,
        StandardPriceKind kind,
        string countryCode,
        bool isDefault,
        string currency,
        DateTimeOffset now)
    {
        var list = Create(tenantId, kind.NameFor(countryCode), isDefault, currency, now);
        list.BecomeStandard(kind.Code, now);
        return list;
    }

    /// <summary>Makes a list the company already had one of the three standard ones; its id, name and prices stay.</summary>
    public void BecomeStandard(string kind, DateTimeOffset now)
    {
        if (StandardKind is not null)
        {
            throw new InvalidOperationException("The standard kind of a price list never changes.");
        }

        if (kind == StandardPriceKinds.Cost && IsDefault)
        {
            throw new InvalidOperationException("The cost list is never the default.");
        }

        StandardKind = kind;
        UpdatedAt = now;
    }

    /// <summary>Makes this list the default; the caller clears the previous one in the same save.</summary>
    public void SetDefault(bool isDefault, DateTimeOffset now)
    {
        IsDefault = isDefault;
        UpdatedAt = now;
    }
}

/// <summary>One net price of one product in one list, valid from a date; a later date is a later price, not an edit.</summary>
internal sealed class PriceListItem : ITenantOwned
{
    private PriceListItem()
    {
    }

    public PriceListItemId Id { get; private set; }

    public TenantId TenantId { get; private set; }

    public PriceListId PriceListId { get; private set; }

    public ProductId ProductId { get; private set; }

    /// <summary>Net, in the list's currency, to four decimals.</summary>
    public decimal UnitPrice { get; private set; }

    public DateOnly ValidFrom { get; private set; }

    /// <summary>The price-setting document that wrote this row, or null for a price set by hand on the product card.</summary>
    public PriceSettingDocumentId? SourceDocumentId { get; private set; }

    public static PriceListItem Create(
        TenantId tenantId,
        PriceListId priceListId,
        ProductId productId,
        decimal unitPrice,
        DateOnly validFrom,
        PriceSettingDocumentId? sourceDocumentId = null) =>
        new()
        {
            Id = PriceListItemId.New(),
            TenantId = tenantId,
            PriceListId = priceListId,
            ProductId = productId,
            UnitPrice = unitPrice,
            ValidFrom = validFrom,
            SourceDocumentId = sourceDocumentId,
        };

    /// <summary>
    /// The upsert of a price: the same (list, product, date) is the same row, so the price is replaced in place. A hand edit names no
    /// document, so unposting a document never takes it back.
    /// </summary>
    public void SetPrice(decimal unitPrice)
    {
        UnitPrice = unitPrice;
        SourceDocumentId = null;
    }

    /// <summary>A price document writes the row: the price and the document's id, so unposting finds it again.</summary>
    public void SetPriceFromDocument(decimal unitPrice, PriceSettingDocumentId documentId)
    {
        UnitPrice = unitPrice;
        SourceDocumentId = documentId;
    }

    /// <summary>Unposting puts back what the document replaced: the earlier price and the document (or none) that wrote it.</summary>
    public void Restore(decimal unitPrice, PriceSettingDocumentId? sourceDocumentId)
    {
        UnitPrice = unitPrice;
        SourceDocumentId = sourceDocumentId;
    }
}
