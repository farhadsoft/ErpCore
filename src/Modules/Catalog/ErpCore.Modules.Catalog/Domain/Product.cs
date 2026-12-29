using System.ComponentModel.DataAnnotations.Schema;
using ErpCore.Infrastructure.Persistence;
using ErpCore.SharedKernel;

namespace ErpCore.Modules.Catalog.Domain;

/// <summary>What a product is: something stored and shipped, or work that is performed.</summary>
internal enum ProductKind
{
    Goods,
    Service,
}

/// <summary>
/// One product or service: its code, its name, its unit, the VAT rate it is sold under and the prices a price list gives it. A product
/// is never deleted; it is deactivated, so documents and stock movements keep a valid reference.
///
/// <see cref="Version"/> is the optimistic concurrency token: two editors of the same product cannot both win.
/// </summary>
internal sealed class Product : ITenantOwned, ICustomFields
{
    // EF Core materializes the entity through this constructor and the private setters.
    private Product()
    {
        Code = string.Empty;
        Name = string.Empty;
        UnitCode = UnitsOfMeasure.Pieces;
        VatRateCode = string.Empty;
        Custom = "{}";
    }

    public ProductId Id { get; private set; }

    public TenantId TenantId { get; private set; }

    public string Code { get; private set; }

    /// <summary>The vendor's article number (artikul), optional and not unique: two suppliers may use the same one.</summary>
    public string? Article { get; private set; }

    /// <summary>
    /// The article as two articles are compared (decision 188): without case or the letters of Azerbaijani (decision 179). The
    /// database computes it.
    /// </summary>
    public string? ArticleKey { get; private set; }

    /// <summary>The group of the product tree it sits in; null puts it at the top, under "All".</summary>
    public ProductGroupId? GroupId { get; private set; }

    [NotPersonalData("a product name is product data, not a person's name")]
    public string Name { get; private set; }

    public ProductKind Kind { get; private set; }

    public string UnitCode { get; private set; }

    public string VatRateCode { get; private set; }

    public bool IsActive { get; private set; }

    /// <summary>
    /// Whether the product's stock is kept by a characteristic (series, shade, size; plan 58 part B). Goods only. Nothing sets it
    /// yet: its route ships after every stock writer and line carries the value.
    /// </summary>
    public bool HasCharacteristics { get; private set; }

    /// <summary>Marked for deletion ("Silinməyə işarəli"): a state of its own, never read off <see cref="IsActive"/>.</summary>
    public bool DeletionMarked { get; private set; }

    public string Custom { get; private set; }

    /// <summary>1 on creation, plus one per change; EF refuses an update whose original version no longer matches.</summary>
    public int Version { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset UpdatedAt { get; private set; }

    public Guid? CreatedBy { get; private set; }

    public Guid? UpdatedBy { get; private set; }

    public static Result<Product> Create(
        TenantId tenantId,
        string code,
        string name,
        ProductKind kind,
        string unitCode,
        string vatRateCode,
        DateTimeOffset now,
        Guid? userId,
        string? article,
        ProductGroupId? groupId)
    {
        if ((Problem(code, name, unitCode, vatRateCode) ?? ArticleProblem(article)) is { } invalid)
        {
            return Result.Failure<Product>(invalid);
        }

        return Result.Success(new Product
        {
            Id = ProductId.New(),
            TenantId = tenantId,
            Code = code.Trim(),
            Article = Normalize(article),
            GroupId = groupId,
            Name = name.Trim(),
            Kind = kind,
            UnitCode = unitCode,
            VatRateCode = vatRateCode,
            IsActive = true,
            Custom = "{}",
            Version = 1,
            CreatedAt = now,
            UpdatedAt = now,
            CreatedBy = userId,
            UpdatedBy = userId,
        });
    }

    public Result Update(
        string code,
        string name,
        ProductKind kind,
        string unitCode,
        string vatRateCode,
        bool isActive,
        DateTimeOffset now,
        Guid? userId,
        string? article,
        ProductGroupId? groupId)
    {
        if ((Problem(code, name, unitCode, vatRateCode) ?? ArticleProblem(article)) is { } invalid)
        {
            return Result.Failure(invalid);
        }

        if (HasCharacteristics && kind == ProductKind.Service)
        {
            return Result.Failure(Error(
                "catalog.kind_tracks_characteristic",
                "A product that tracks a characteristic stays goods: a service has no stock.",
                "/kind"));
        }

        Code = code.Trim();
        Article = Normalize(article);
        GroupId = groupId;
        Name = name.Trim();
        Kind = kind;
        UnitCode = unitCode;
        VatRateCode = vatRateCode;
        IsActive = isActive;
        Version++;
        UpdatedAt = now;
        UpdatedBy = userId;
        return Result.Success();
    }

    /// <summary>
    /// Sets or removes the mark "kept by characteristic"; false when it already is what was asked. A service has no stock, so it
    /// never takes the mark.
    /// </summary>
    public Result<bool> SetCharacteristicTracking(bool tracked, DateTimeOffset now, Guid? userId)
    {
        if (HasCharacteristics == tracked)
        {
            return Result.Success(false);
        }

        if (tracked && Kind == ProductKind.Service)
        {
            return Result.Failure<bool>(Error(
                "catalog.kind_tracks_characteristic",
                "A service has no stock, so it is not kept by a characteristic.",
                "/isTracked"));
        }

        HasCharacteristics = tracked;
        Version++;
        UpdatedAt = now;
        UpdatedBy = userId;
        return Result.Success(true);
    }

    /// <summary>Moves the product to another VAT rate and nothing else; the caller has checked the rate against the country.</summary>
    public void ChangeVatRate(string vatRateCode, DateTimeOffset now, Guid? userId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(vatRateCode);

        VatRateCode = vatRateCode;
        Version++;
        UpdatedAt = now;
        UpdatedBy = userId;
    }

    /// <summary>Sets or removes the deletion mark; false when it already is what was asked, so a repeat changes nothing.</summary>
    public bool SetDeletionMark(bool marked, DateTimeOffset now, Guid? userId)
    {
        if (DeletionMarked == marked)
        {
            return false;
        }

        DeletionMarked = marked;
        Version++;
        UpdatedAt = now;
        UpdatedBy = userId;
        return true;
    }

    /// <summary>Puts the product into a group, or at the top with null; false when it already is there, so a repeat changes nothing.</summary>
    public bool MoveToGroup(ProductGroupId? groupId, DateTimeOffset now, Guid? userId)
    {
        if (GroupId == groupId)
        {
            return false;
        }

        GroupId = groupId;
        Version++;
        UpdatedAt = now;
        UpdatedBy = userId;
        return true;
    }

    public void SetCustom(string custom) => Custom = custom;

    /// <summary>A blank article is no article.</summary>
    private static string? Normalize(string? article) => string.IsNullOrWhiteSpace(article) ? null : article.Trim();

    private static Error? ArticleProblem(string? article) =>
        Normalize(article) is { Length: > 64 }
            ? Error("catalog.article_invalid", "An article is at most 64 characters.", "/article")
            : null;

    /// <summary>The checks the domain can make without a country or a date; the application adds the VAT and unit rules.</summary>
    private static Error? Problem(string code, string name, string unitCode, string vatRateCode)
    {
        if (string.IsNullOrWhiteSpace(code) || code.Trim().Length > 64)
        {
            return Error("catalog.code_invalid", "A product code is 1 to 64 characters.", "/code");
        }

        if (string.IsNullOrWhiteSpace(name) || name.Trim().Length > 200)
        {
            return Error("catalog.name_invalid", "A product name is 1 to 200 characters.", "/name");
        }

        if (!UnitsOfMeasure.Contains(unitCode))
        {
            return Error("catalog.unit_invalid", $"'{unitCode}' is not a unit of measure the catalog knows.", "/unit");
        }

        if (vatRateCode.Length is 0 or > 8)
        {
            return Error("catalog.vat_rate_invalid", "'vatRate' is 1 to 8 characters.", "/vatRate");
        }

        return null;
    }

    private static Error Error(string code, string message, string field) =>
        new(code, message, new Dictionary<string, IReadOnlyList<string>> { [field] = [message] });
}
