using ErpCore.SharedKernel;

namespace ErpCore.Modules.Parties.Application;

/// <summary>
/// The party use cases behind <c>/api/parties</c>: one party with its address book and contacts, the child rows, and the role that
/// turns a customer into a supplier without creating a second party. Implemented in Infrastructure, where the DbContext lives.
/// </summary>
internal interface IPartyService
{
    Task<Result<PartyView>> GetAsync(Guid id, CancellationToken cancellationToken);

    Task<Result<PartyView>> AddAddressAsync(Guid partyId, AddressInput input, CancellationToken cancellationToken);

    Task<Result<PartyView>> UpdateAddressAsync(
        Guid partyId,
        Guid addressId,
        AddressInput input,
        CancellationToken cancellationToken);

    Task<Result<PartyView>> DeleteAddressAsync(Guid partyId, Guid addressId, CancellationToken cancellationToken);

    Task<Result<PartyView>> AddContactAsync(Guid partyId, ContactInput input, CancellationToken cancellationToken);

    Task<Result<PartyView>> UpdateContactAsync(
        Guid partyId,
        Guid contactId,
        ContactInput input,
        CancellationToken cancellationToken);

    Task<Result<PartyView>> DeleteContactAsync(Guid partyId, Guid contactId, CancellationToken cancellationToken);

    Task<Result<PartyView>> GrantRoleAsync(Guid partyId, string role, CancellationToken cancellationToken);
}

/// <summary>The body of an address create or update.</summary>
internal sealed record AddressInput(
    string Kind,
    string Line1,
    string? Line2,
    string City,
    string PostalCode,
    string Country,
    bool IsPrimary);

/// <summary>The body of a contact create or update.</summary>
internal sealed record ContactInput(string Name, string? Role, string? Email, string? Phone);

/// <summary>One party with its address book and contacts, as the party endpoints present it.</summary>
internal sealed record PartyView(
    Guid Id,
    int Version,
    string Kind,
    bool IsCustomer,
    bool IsSupplier,
    string Name,
    string? TaxId,
    string Country,
    string? Email,
    string? Phone,
    MoneyView? CreditLimit,
    IReadOnlyList<AddressView> Addresses,
    IReadOnlyList<ContactView> Contacts);

internal sealed record AddressView(
    Guid Id,
    string Kind,
    string Line1,
    string? Line2,
    string City,
    string PostalCode,
    string Country,
    bool IsPrimary);

internal sealed record ContactView(Guid Id, string Name, string? Role, string? Email, string? Phone);

/// <summary>A money value on the wire: the amount as a decimal string, like every other amount in the API.</summary>
internal sealed record MoneyView(string Amount, string Currency);
