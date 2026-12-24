using System.Globalization;
using ErpCore.Infrastructure.Persistence;
using ErpCore.SharedKernel;
using Microsoft.AspNetCore.Identity;

namespace ErpCore.Modules.Catalog.Domain;

/// <summary>The states of a price-setting document: a draft is posted, a posted one can be unposted, and that is the end (GH #775).</summary>
internal static class PriceSettingStatus
{
    public const string Draft = "draft";

    public const string Posted = "posted";

    public const string Unposted = "unposted";
}

/// <summary>The one range and scale a price has, on the card route and in a document: 0 to 99 999 999 999 999,9999, four decimals at most.</summary>
internal static class PriceValue
{
    public const decimal Max = 99_999_999_999_999.9999m;

    public static bool TryParse(string? text, out decimal value) =>
        DecimalText.TryParse(text, out value) && value >= 0 && value <= Max && decimal.Round(value, 4) == value;

    public static string Format(decimal value) => value.ToString("0.####", CultureInfo.InvariantCulture);
}

/// <summary>
/// The header of a price-setting document: a date, a comment, the choice about zero prices and the state. A draft has no number; the
/// number comes with posting. After posting the database refuses every change except the one to <c>unposted</c> (trigger
/// <c>catalog.guard_price_setting</c>).
/// </summary>
internal sealed class PriceSettingDocument : ITenantOwned
{
    public const int CommentMaxLength = 1000;

    private PriceSettingDocument()
    {
        Status = PriceSettingStatus.Draft;
        Comment = string.Empty;
    }

    public PriceSettingDocumentId Id { get; private set; }

    public TenantId TenantId { get; private set; }

    [NotPersonalData("a status word")]
    public string Status { get; private set; }

    [NotPersonalData("a document number")]
    public string? Number { get; private set; }

    public DateOnly DocumentDate { get; private set; }

    [PersonalData]
    public string Comment { get; private set; }

    public bool ZeroPricesOff { get; private set; }

    public Guid? CreatedBy { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public Guid? PostedBy { get; private set; }

    public DateTimeOffset? PostedAt { get; private set; }

    public Guid? UnpostedBy { get; private set; }

    public DateTimeOffset? UnpostedAt { get; private set; }

    public DateTimeOffset UpdatedAt { get; private set; }

    /// <summary>1 on creation, plus one per change to the draft; the draft's save names the version it read.</summary>
    public int Version { get; private set; }

    public static PriceSettingDocument CreateDraft(TenantId tenantId, DateOnly date, string comment, bool zeroPricesOff, DateTimeOffset now, Guid? userId) =>
        new()
        {
            Id = PriceSettingDocumentId.New(),
            TenantId = tenantId,
            DocumentDate = date,
            Comment = comment,
            ZeroPricesOff = zeroPricesOff,
            CreatedBy = userId,
            CreatedAt = now,
            UpdatedAt = now,
            Version = 1,
        };

    public void ChangeDraft(DateOnly date, string comment, bool zeroPricesOff, DateTimeOffset now)
    {
        DocumentDate = date;
        Comment = comment;
        ZeroPricesOff = zeroPricesOff;
        UpdatedAt = now;
        Version++;
    }

    /// <summary>Draft to posted: the number and the moment come together, which is what the database guard asks for.</summary>
    public void Post(string number, DateTimeOffset now, Guid? userId)
    {
        Status = PriceSettingStatus.Posted;
        Number = number;
        PostedAt = now;
        PostedBy = userId;
        UpdatedAt = now;
        Version++;
    }

    /// <summary>Posted to unposted, the end of the road; the number stays. The guard lets only status, the two unposted fields and the version differ.</summary>
    public void Unpost(DateTimeOffset now, Guid? userId)
    {
        Status = PriceSettingStatus.Unposted;
        UnpostedAt = now;
        UnpostedBy = userId;
        Version++;
    }
}

/// <summary>One price list that has a column in the document.</summary>
internal sealed class PriceSettingList : ITenantOwned
{
    private PriceSettingList()
    {
    }

    public PriceSettingListId Id { get; private set; }

    public TenantId TenantId { get; private set; }

    public PriceSettingDocumentId DocumentId { get; private set; }

    public PriceListId PriceListId { get; private set; }

    /// <summary>1 to 20, the order of the columns.</summary>
    public int Position { get; private set; }

    public static PriceSettingList Create(TenantId tenantId, PriceSettingDocumentId documentId, PriceListId priceListId, int position) =>
        new() { Id = PriceSettingListId.New(), TenantId = tenantId, DocumentId = documentId, PriceListId = priceListId, Position = position };

    public void MoveTo(int position) => Position = position;
}

/// <summary>One product row of the document.</summary>
internal sealed class PriceSettingLine : ITenantOwned
{
    private PriceSettingLine()
    {
    }

    public PriceSettingLineId Id { get; private set; }

    public TenantId TenantId { get; private set; }

    public PriceSettingDocumentId DocumentId { get; private set; }

    public ProductId ProductId { get; private set; }

    public int RowNo { get; private set; }

    public static PriceSettingLine Create(TenantId tenantId, PriceSettingDocumentId documentId, ProductId productId, int rowNo) =>
        new() { Id = PriceSettingLineId.New(), TenantId = tenantId, DocumentId = documentId, ProductId = productId, RowNo = rowNo };

    public void Renumber(int rowNo) => RowNo = rowNo;
}

/// <summary>
/// A new price of one product in one list. The <c>Previous*</c> fields stay empty until posting replaces a row of the same date; they
/// are what unposting puts back.
/// </summary>
internal sealed class PriceSettingCell : ITenantOwned
{
    private PriceSettingCell()
    {
    }

    public PriceSettingCellId Id { get; private set; }

    public TenantId TenantId { get; private set; }

    public PriceSettingLineId LineId { get; private set; }

    public PriceListId PriceListId { get; private set; }

    public decimal? NewUnitPrice { get; private set; }

    public decimal? PreviousUnitPrice { get; private set; }

    public PriceSettingDocumentId? PreviousSourceDocumentId { get; private set; }

    public bool HadPreviousRow { get; private set; }

    public static PriceSettingCell Create(TenantId tenantId, PriceSettingLineId lineId, PriceListId priceListId, decimal? price) =>
        new() { Id = PriceSettingCellId.New(), TenantId = tenantId, LineId = lineId, PriceListId = priceListId, NewUnitPrice = price };

    public void SetNewPrice(decimal? price) => NewUnitPrice = price;

    /// <summary>Posting replaced a row of the same date: what it held is kept here, for unposting to put back.</summary>
    public void RememberPrevious(decimal price, PriceSettingDocumentId? sourceDocumentId)
    {
        PreviousUnitPrice = price;
        PreviousSourceDocumentId = sourceDocumentId;
        HadPreviousRow = true;
    }
}

/// <summary>A company's one switch for price documents and the card: whether a price may be dated before today. No row means off.</summary>
internal sealed class PriceSettings : ITenantOwned
{
    private PriceSettings()
    {
    }

    public PriceSettingsId Id { get; private set; }

    public TenantId TenantId { get; private set; }

    public bool AllowPastDates { get; private set; }

    public Guid? UpdatedBy { get; private set; }

    public DateTimeOffset UpdatedAt { get; private set; }

    public int Version { get; private set; }

    public static PriceSettings Create(TenantId tenantId, bool allowPastDates, DateTimeOffset now, Guid? userId) =>
        new() { Id = PriceSettingsId.New(), TenantId = tenantId, AllowPastDates = allowPastDates, UpdatedBy = userId, UpdatedAt = now, Version = 1 };

    public void Change(bool allowPastDates, DateTimeOffset now, Guid? userId)
    {
        AllowPastDates = allowPastDates;
        UpdatedBy = userId;
        UpdatedAt = now;
        Version++;
    }
}
