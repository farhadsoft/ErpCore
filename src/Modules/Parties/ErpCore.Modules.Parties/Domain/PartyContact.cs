using ErpCore.Infrastructure.Persistence;
using ErpCore.SharedKernel;
using Microsoft.AspNetCore.Identity;

namespace ErpCore.Modules.Parties.Domain;

/// <summary>A contact person at a party. The role is a job title, not personal data; the name and the ways to reach them are.</summary>
internal sealed class PartyContact : ITenantOwned
{
    private PartyContact()
    {
        Name = string.Empty;
    }

    public PartyContactId Id { get; private set; }

    public TenantId TenantId { get; private set; }

    public PartyId PartyId { get; private set; }

    [PersonalData]
    public string Name { get; private set; }

    [NotPersonalData("job title")]
    public string? Role { get; private set; }

    [PersonalData]
    public string? Email { get; private set; }

    [PersonalData]
    public string? Phone { get; private set; }

    public static PartyContact Create(
        TenantId tenantId,
        PartyId partyId,
        string name,
        string? role,
        string? email,
        string? phone) =>
        new()
        {
            Id = PartyContactId.New(),
            TenantId = tenantId,
            PartyId = partyId,
            Name = name,
            Role = role,
            Email = email,
            Phone = phone,
        };

    public void Update(string name, string? role, string? email, string? phone)
    {
        Name = name;
        Role = role;
        Email = email;
        Phone = phone;
    }
}
