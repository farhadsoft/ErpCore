using System.ComponentModel.DataAnnotations.Schema;
using ErpCore.Infrastructure.Auditing;
using ErpCore.Infrastructure.Persistence;
using ErpCore.SharedKernel;
using Microsoft.AspNetCore.Identity;

namespace ErpCore.Modules.Parties.Domain;

/// <summary>
/// One customer, supplier or both. A party is never deleted: it is deactivated (<see cref="IsActive"/>), so the documents that name it
/// keep a valid reference. The tax ID is validated and normalized by country in <see cref="TaxIds"/>, and the pair (country, tax ID) is
/// unique inside a company through a partial index, which is also what tells a second attempt where the existing party is.
///
/// <see cref="Version"/> is the optimistic concurrency token: two editors of the same party cannot both win.
/// </summary>
internal sealed class Party : ITenantOwned, ICustomFields, IJsonPersonalData
{
    /// <summary>What every write of a shop's retail buyer is refused with; only <see cref="Offer"/> and <see cref="Rename"/> change one.</summary>
    public static readonly Error RetailBuyerProtected = new(
        "parties.retail_buyer_protected",
        "This is a shop's retail buyer; it follows its warehouse and cannot be changed here.");

    // EF Core materializes the entity through this constructor and the private setters.
    private Party()
    {
        Name = string.Empty;
        Country = string.Empty;
        Custom = "{}";
    }

    public PartyId Id { get; private set; }

    public TenantId TenantId { get; private set; }

    public PartyKind Kind { get; private set; }

    public bool IsCustomer { get; private set; }

    public bool IsSupplier { get; private set; }

    /// <summary>
    /// The group of the counterparty tree it sits in, the same in the customer and the supplier list; null puts it at the top, under
    /// "All".
    /// </summary>
    public PartyGroupId? GroupId { get; private set; }

    [PersonalData]
    public string Name { get; private set; }

    [PersonalData]
    public string? TaxId { get; private set; }

    [NotPersonalData("ISO 3166-1 country code")]
    public string Country { get; private set; }

    [PersonalData]
    public string? Email { get; private set; }

    [PersonalData]
    public string? Phone { get; private set; }

    /// <summary>The amount of <see cref="CreditLimit"/>; null means no limit is recorded.</summary>
    public decimal? CreditLimitAmount { get; private set; }

    public string? CreditLimitCurrency { get; private set; }

    /// <summary>The limit as one value; mapped through the two columns above, never stored itself.</summary>
    [NotMapped]
    public Money? CreditLimit => CreditLimitAmount is { } amount && CreditLimitCurrency is { } currency
        ? new Money(amount, new Currency(currency))
        : null;

    public string Custom { get; private set; }

    /// <summary>1 on creation, plus one per change; EF refuses an update whose original version no longer matches.</summary>
    public int Version { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset UpdatedAt { get; private set; }

    public Guid? CreatedBy { get; private set; }

    public Guid? UpdatedBy { get; private set; }

    public bool IsActive { get; private set; }

    /// <summary>
    /// The warehouse whose retail buyer this record is; null on every ordinary record. Set when the record is created, never changed or
    /// cleared. <see cref="IsActive"/> of such a record says whether the shop offers it.
    /// </summary>
    public Guid? RetailWarehouseId { get; private set; }

    /// <summary>The definition's personal custom fields, set by the provider (never stored).</summary>
    public IReadOnlyCollection<string> PersonalFieldNames { get; set; } = [];

    public static Result<Party> Create(
        TenantId tenantId,
        PartyKind kind,
        string name,
        string? taxId,
        string country,
        string? email,
        string? phone,
        Money? creditLimit,
        bool isCustomer,
        bool isSupplier,
        DateTimeOffset now,
        Guid? userId)
    {
        var normalized = TaxIds.Normalize(country, kind, taxId);
        if (normalized.IsFailure)
        {
            return Result.Failure<Party>(normalized.Error!);
        }

        var party = new Party
        {
            Id = PartyId.New(),
            TenantId = tenantId,
            Kind = kind,
            Name = name,
            TaxId = normalized.Value,
            Country = country,
            Email = email,
            Phone = phone,
            Custom = "{}",
            Version = 1,
            CreatedAt = now,
            UpdatedAt = now,
            CreatedBy = userId,
            UpdatedBy = userId,
            IsCustomer = isCustomer,
            IsSupplier = isSupplier,
            IsActive = true,
        };
        party.SetCreditLimit(creditLimit);
        return Result.Success(party);
    }

    /// <summary>The retail buyer of one warehouse: an individual customer of the company's country with no tax ID.</summary>
    public static Result<Party> CreateRetailBuyer(
        TenantId tenantId,
        Guid warehouseId,
        string name,
        string country,
        DateTimeOffset now,
        Guid? userId)
    {
        var created = Create(
            tenantId, PartyKind.Individual, name, taxId: null, country, email: null, phone: null, creditLimit: null,
            isCustomer: true, isSupplier: false, now, userId);
        if (created.IsSuccess)
        {
            created.Value.RetailWarehouseId = warehouseId;
        }

        return created;
    }

    public Result Update(
        PartyKind kind,
        string name,
        string? taxId,
        string country,
        string? email,
        string? phone,
        Money? creditLimit,
        DateTimeOffset now,
        Guid? userId,
        bool? isActive = null)
    {
        if (RetailWarehouseId is not null)
        {
            return Result.Failure(RetailBuyerProtected);
        }

        var normalized = TaxIds.Normalize(country, kind, taxId);
        if (normalized.IsFailure)
        {
            return Result.Failure(normalized.Error!);
        }

        if (isActive is { } active)
        {
            IsActive = active;
        }

        Kind = kind;
        Name = name;
        TaxId = normalized.Value;
        Country = country;
        Email = email;
        Phone = phone;
        SetCreditLimit(creditLimit);
        Version++;
        UpdatedAt = now;
        UpdatedBy = userId;
        return Result.Success();
    }

    /// <summary>Adds the customer or supplier role; false when the party already had it.</summary>
    public Result<bool> Grant(bool customer, DateTimeOffset now, Guid? userId)
    {
        if (RetailWarehouseId is not null)
        {
            return Result.Failure<bool>(RetailBuyerProtected);
        }

        if (customer ? IsCustomer : IsSupplier)
        {
            return Result.Success(false);
        }

        if (customer)
        {
            IsCustomer = true;
        }
        else
        {
            IsSupplier = true;
        }

        Version++;
        UpdatedAt = now;
        UpdatedBy = userId;
        return Result.Success(true);
    }

    /// <summary>
    /// Sets the group as part of a create or an edit, which counts the version itself; the caller has read the group under row-level
    /// security first.
    /// </summary>
    public void SetGroup(PartyGroupId? groupId) => GroupId = groupId;

    /// <summary>Puts the party into a group, or at the top with null; false when it already is there, so a repeat changes nothing.</summary>
    public Result<bool> MoveToGroup(PartyGroupId? groupId, DateTimeOffset now, Guid? userId)
    {
        if (RetailWarehouseId is not null)
        {
            return Result.Failure<bool>(RetailBuyerProtected);
        }

        if (GroupId == groupId)
        {
            return Result.Success(false);
        }

        GroupId = groupId;
        Version++;
        UpdatedAt = now;
        UpdatedBy = userId;
        return Result.Success(true);
    }

    /// <summary>Starts or stops offering a retail buyer; false when it already is so.</summary>
    public bool Offer(bool offered, DateTimeOffset now, Guid? userId)
    {
        RequireRetailBuyer();
        if (IsActive == offered)
        {
            return false;
        }

        IsActive = offered;
        Version++;
        UpdatedAt = now;
        UpdatedBy = userId;
        return true;
    }

    /// <summary>Gives a retail buyer its warehouse's name of today; false when it already has it.</summary>
    public bool Rename(string name, DateTimeOffset now, Guid? userId)
    {
        RequireRetailBuyer();
        if (Name == name)
        {
            return false;
        }

        Name = name;
        Version++;
        UpdatedAt = now;
        UpdatedBy = userId;
        return true;
    }

    public void SetCustom(string custom) => Custom = custom;

    public IReadOnlyCollection<string> PersonalKeys(string propertyName) =>
        propertyName == nameof(Custom) ? PersonalFieldNames : [];

    private void RequireRetailBuyer()
    {
        if (RetailWarehouseId is null)
        {
            throw new InvalidOperationException("Only a retail buyer is offered and renamed this way.");
        }
    }

    private void SetCreditLimit(Money? creditLimit)
    {
        CreditLimitAmount = creditLimit?.Amount;
        CreditLimitCurrency = creditLimit?.Currency.Code;
    }
}
