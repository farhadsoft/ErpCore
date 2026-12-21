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
    public bool Grant(bool customer, DateTimeOffset now, Guid? userId)
    {
        if (customer ? IsCustomer : IsSupplier)
        {
            return false;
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
        return true;
    }

    /// <summary>
    /// Sets the group as part of a create or an edit, which counts the version itself; the caller has read the group under row-level
    /// security first.
    /// </summary>
    public void SetGroup(PartyGroupId? groupId) => GroupId = groupId;

    /// <summary>Puts the party into a group, or at the top with null; false when it already is there, so a repeat changes nothing.</summary>
    public bool MoveToGroup(PartyGroupId? groupId, DateTimeOffset now, Guid? userId)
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

    public IReadOnlyCollection<string> PersonalKeys(string propertyName) =>
        propertyName == nameof(Custom) ? PersonalFieldNames : [];

    private void SetCreditLimit(Money? creditLimit)
    {
        CreditLimitAmount = creditLimit?.Amount;
        CreditLimitCurrency = creditLimit?.Currency.Code;
    }
}
