using ErpCore.Infrastructure.Persistence;
using ErpCore.SharedKernel;
using Microsoft.AspNetCore.Identity;

namespace ErpCore.Modules.Parties.Domain;

internal enum PartyAddressKind
{
    Registered,
    Delivery,
    Billing,
}

/// <summary>One address of a party. At most one address of each kind is primary; the service clears the previous one.</summary>
internal sealed class PartyAddress : ITenantOwned
{
    private PartyAddress()
    {
        Line1 = string.Empty;
        City = string.Empty;
        PostalCode = string.Empty;
        Country = string.Empty;
    }

    public PartyAddressId Id { get; private set; }

    public TenantId TenantId { get; private set; }

    public PartyId PartyId { get; private set; }

    public PartyAddressKind Kind { get; private set; }

    [PersonalData]
    public string Line1 { get; private set; }

    [PersonalData]
    public string? Line2 { get; private set; }

    [PersonalData]
    public string City { get; private set; }

    [PersonalData]
    public string PostalCode { get; private set; }

    [NotPersonalData("ISO 3166-1 country code")]
    public string Country { get; private set; }

    public bool IsPrimary { get; private set; }

    public static PartyAddress Create(
        TenantId tenantId,
        PartyId partyId,
        PartyAddressKind kind,
        string line1,
        string? line2,
        string city,
        string postalCode,
        string country,
        bool isPrimary) =>
        new()
        {
            Id = PartyAddressId.New(),
            TenantId = tenantId,
            PartyId = partyId,
            Kind = kind,
            Line1 = line1,
            Line2 = line2,
            City = city,
            PostalCode = postalCode,
            Country = country,
            IsPrimary = isPrimary,
        };

    public void Update(
        PartyAddressKind kind,
        string line1,
        string? line2,
        string city,
        string postalCode,
        string country,
        bool isPrimary)
    {
        Kind = kind;
        Line1 = line1;
        Line2 = line2;
        City = city;
        PostalCode = postalCode;
        Country = country;
        IsPrimary = isPrimary;
    }

    public void ClearPrimary() => IsPrimary = false;
}
