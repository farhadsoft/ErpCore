using System.Net.Mail;
using ErpCore.Infrastructure.Tenancy;
using ErpCore.Modules.Parties.Application;
using ErpCore.Modules.Parties.Domain;
using ErpCore.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace ErpCore.Modules.Parties.Infrastructure;

/// <summary>The party use cases over <see cref="PartiesDbContext"/>; see <see cref="IPartyService"/>.</summary>
internal sealed class PartyService(PartiesDbContext db, ITenantContext tenant, IClock clock) : IPartyService
{
    private static readonly Error NotFound = new("parties.not_found", "No party has that id.");

    private static readonly Error Stale = new(
        "parties.stale",
        "The party changed since it was loaded; reload and save again.");

    public async Task<Result<PartyView>> GetAsync(Guid id, CancellationToken cancellationToken)
    {
        var party = await db.Parties.AsNoTracking().FirstOrDefaultAsync(entity => entity.Id == new PartyId(id), cancellationToken);
        return party is null ? Result.Failure<PartyView>(NotFound) : Result.Success(await ViewAsync(party, cancellationToken));
    }

    public async Task<Result<PartyView>> AddAddressAsync(
        Guid partyId,
        AddressInput input,
        CancellationToken cancellationToken)
    {
        var party = await db.Parties.FirstOrDefaultAsync(entity => entity.Id == new PartyId(partyId), cancellationToken);
        if (party is null)
        {
            return Result.Failure<PartyView>(NotFound);
        }

        if (party.RetailWarehouseId is not null)
        {
            return Result.Failure<PartyView>(Party.RetailBuyerProtected);
        }

        if (Problem(input) is { } invalid)
        {
            return Result.Failure<PartyView>(invalid);
        }

        var address = PartyAddress.Create(
            party.TenantId,
            party.Id,
            Kind(input.Kind),
            input.Line1.Trim(),
            Blank(input.Line2),
            input.City.Trim(),
            input.PostalCode.Trim(),
            input.Country.ToUpperInvariant(),
            input.IsPrimary);

        if (address.IsPrimary)
        {
            await ClearPrimaryAsync(party.Id, address.Kind, null, cancellationToken);
        }

        db.Addresses.Add(address);
        return await SaveAsync(party, cancellationToken);
    }

    public async Task<Result<PartyView>> UpdateAddressAsync(
        Guid partyId,
        Guid addressId,
        AddressInput input,
        CancellationToken cancellationToken)
    {
        var party = await db.Parties.FirstOrDefaultAsync(entity => entity.Id == new PartyId(partyId), cancellationToken);
        var address = await db.Addresses.FirstOrDefaultAsync(
            entity => entity.Id == new PartyAddressId(addressId) && entity.PartyId == new PartyId(partyId),
            cancellationToken);
        if (party is null || address is null)
        {
            return Result.Failure<PartyView>(NotFound);
        }

        if (party.RetailWarehouseId is not null)
        {
            return Result.Failure<PartyView>(Party.RetailBuyerProtected);
        }

        if (Problem(input) is { } invalid)
        {
            return Result.Failure<PartyView>(invalid);
        }

        address.Update(
            Kind(input.Kind),
            input.Line1.Trim(),
            Blank(input.Line2),
            input.City.Trim(),
            input.PostalCode.Trim(),
            input.Country.ToUpperInvariant(),
            input.IsPrimary);

        if (address.IsPrimary)
        {
            await ClearPrimaryAsync(party.Id, address.Kind, address.Id, cancellationToken);
        }

        return await SaveAsync(party, cancellationToken);
    }

    public async Task<Result<PartyView>> DeleteAddressAsync(Guid partyId, Guid addressId, CancellationToken cancellationToken)
    {
        var party = await db.Parties.FirstOrDefaultAsync(entity => entity.Id == new PartyId(partyId), cancellationToken);
        var address = await db.Addresses.FirstOrDefaultAsync(
            entity => entity.Id == new PartyAddressId(addressId) && entity.PartyId == new PartyId(partyId),
            cancellationToken);
        if (party is null || address is null)
        {
            return Result.Failure<PartyView>(NotFound);
        }

        if (party.RetailWarehouseId is not null)
        {
            return Result.Failure<PartyView>(Party.RetailBuyerProtected);
        }

        db.Addresses.Remove(address);
        return await SaveAsync(party, cancellationToken);
    }

    public async Task<Result<PartyView>> AddContactAsync(
        Guid partyId,
        ContactInput input,
        CancellationToken cancellationToken)
    {
        var party = await db.Parties.FirstOrDefaultAsync(entity => entity.Id == new PartyId(partyId), cancellationToken);
        if (party is null)
        {
            return Result.Failure<PartyView>(NotFound);
        }

        if (party.RetailWarehouseId is not null)
        {
            return Result.Failure<PartyView>(Party.RetailBuyerProtected);
        }

        if (Problem(input) is { } invalid)
        {
            return Result.Failure<PartyView>(invalid);
        }

        db.Contacts.Add(PartyContact.Create(
            party.TenantId,
            party.Id,
            input.Name.Trim(),
            Blank(input.Role),
            Blank(input.Email),
            Blank(input.Phone)));
        return await SaveAsync(party, cancellationToken);
    }

    public async Task<Result<PartyView>> UpdateContactAsync(
        Guid partyId,
        Guid contactId,
        ContactInput input,
        CancellationToken cancellationToken)
    {
        var party = await db.Parties.FirstOrDefaultAsync(entity => entity.Id == new PartyId(partyId), cancellationToken);
        var contact = await db.Contacts.FirstOrDefaultAsync(
            entity => entity.Id == new PartyContactId(contactId) && entity.PartyId == new PartyId(partyId),
            cancellationToken);
        if (party is null || contact is null)
        {
            return Result.Failure<PartyView>(NotFound);
        }

        if (party.RetailWarehouseId is not null)
        {
            return Result.Failure<PartyView>(Party.RetailBuyerProtected);
        }

        if (Problem(input) is { } invalid)
        {
            return Result.Failure<PartyView>(invalid);
        }

        contact.Update(input.Name.Trim(), Blank(input.Role), Blank(input.Email), Blank(input.Phone));
        return await SaveAsync(party, cancellationToken);
    }

    public async Task<Result<PartyView>> DeleteContactAsync(Guid partyId, Guid contactId, CancellationToken cancellationToken)
    {
        var party = await db.Parties.FirstOrDefaultAsync(entity => entity.Id == new PartyId(partyId), cancellationToken);
        var contact = await db.Contacts.FirstOrDefaultAsync(
            entity => entity.Id == new PartyContactId(contactId) && entity.PartyId == new PartyId(partyId),
            cancellationToken);
        if (party is null || contact is null)
        {
            return Result.Failure<PartyView>(NotFound);
        }

        if (party.RetailWarehouseId is not null)
        {
            return Result.Failure<PartyView>(Party.RetailBuyerProtected);
        }

        db.Contacts.Remove(contact);
        return await SaveAsync(party, cancellationToken);
    }

    /// <summary>Adds the customer or supplier role; a role the party already has is a no-op, not an error.</summary>
    public async Task<Result<PartyView>> GrantRoleAsync(Guid partyId, string role, CancellationToken cancellationToken)
    {
        var customer = role switch
        {
            "customer" => true,
            "supplier" => false,
            _ => (bool?)null,
        };
        if (customer is null)
        {
            return Result.Failure<PartyView>(new Error(
                "parties.role_invalid",
                "A role is 'customer' or 'supplier'.",
                new Dictionary<string, IReadOnlyList<string>> { ["/role"] = ["A role is 'customer' or 'supplier'."] }));
        }

        var party = await db.Parties.FirstOrDefaultAsync(entity => entity.Id == new PartyId(partyId), cancellationToken);
        if (party is null)
        {
            return Result.Failure<PartyView>(NotFound);
        }

        var granted = party.Grant(customer.Value, clock.UtcNow, tenant.UserId);
        if (granted.IsFailure)
        {
            return Result.Failure<PartyView>(granted.Error!);
        }

        if (granted.Value)
        {
            return await SaveAsync(party, cancellationToken);
        }

        return Result.Success(await ViewAsync(party, cancellationToken));
    }

    private async Task<Result<PartyView>> SaveAsync(Party party, CancellationToken cancellationToken)
    {
        try
        {
            await db.SaveChangesAsync(cancellationToken);
            return Result.Success(await ViewAsync(party, cancellationToken));
        }
        catch (DbUpdateConcurrencyException)
        {
            db.ChangeTracker.Clear();
            return Result.Failure<PartyView>(Stale);
        }
    }

    private async Task<PartyView> ViewAsync(Party party, CancellationToken cancellationToken)
    {
        var addresses = await db.Addresses.AsNoTracking()
            .Where(address => address.PartyId == party.Id)
            .OrderBy(address => address.Kind)
            .ThenByDescending(address => address.IsPrimary)
            .Select(address => new AddressView(
                address.Id.Value,
                KindName(address.Kind),
                address.Line1,
                address.Line2,
                address.City,
                address.PostalCode,
                address.Country,
                address.IsPrimary))
            .ToListAsync(cancellationToken);

        var contacts = await db.Contacts.AsNoTracking()
            .Where(contact => contact.PartyId == party.Id)
            .OrderBy(contact => contact.Name)
            .Select(contact => new ContactView(contact.Id.Value, contact.Name, contact.Role, contact.Email, contact.Phone))
            .ToListAsync(cancellationToken);

        return new PartyView(
            party.Id.Value,
            party.Version,
            party.Kind == PartyKind.Individual ? "individual" : "legal",
            party.IsCustomer,
            party.IsSupplier,
            party.Name,
            party.TaxId,
            party.Country,
            party.Email,
            party.Phone,
            party.CreditLimit is { } limit
                ? new MoneyView(DecimalText.Amount(limit.Amount), limit.Currency.Code)
                : null,
            addresses,
            contacts);
    }

    private async Task ClearPrimaryAsync(
        PartyId partyId,
        PartyAddressKind kind,
        PartyAddressId? except,
        CancellationToken cancellationToken)
    {
        var current = await db.Addresses
            .Where(address => address.PartyId == partyId && address.Kind == kind && address.IsPrimary)
            .ToListAsync(cancellationToken);
        foreach (var address in current.Where(address => address.Id != except))
        {
            address.ClearPrimary();
        }
    }

    private static Error? Problem(AddressInput input)
    {
        var fields = new Dictionary<string, IReadOnlyList<string>>();
        Required(fields, "line1", input.Line1);
        Required(fields, "city", input.City);
        Required(fields, "postalCode", input.PostalCode);
        if (string.IsNullOrWhiteSpace(input.Country) || input.Country.Trim().Length != 2)
        {
            fields["/country"] = ["A country is a two-letter code."];
        }

        if (!Enum.TryParse<PartyAddressKind>(input.Kind, ignoreCase: true, out var kind)
            || !Enum.IsDefined(kind))
        {
            fields["/kind"] = ["A kind is registered, delivery or billing."];
        }

        return fields.Count == 0
            ? null
            : new Error("parties.address_invalid", "The address is not valid.", fields);
    }

    private static Error? Problem(ContactInput input)
    {
        var fields = new Dictionary<string, IReadOnlyList<string>>();
        Required(fields, "name", input.Name);
        if (!string.IsNullOrWhiteSpace(input.Email) && !MailAddress.TryCreate(input.Email, out _))
        {
            fields["/email"] = [$"'{input.Email}' is not an email address."];
        }

        return fields.Count == 0
            ? null
            : new Error("parties.contact_invalid", "The contact is not valid.", fields);
    }

    private static void Required(Dictionary<string, IReadOnlyList<string>> fields, string name, string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            fields[$"/{name}"] = [$"'{name}' is required."];
        }
    }

    private static PartyAddressKind Kind(string kind) =>
        Enum.Parse<PartyAddressKind>(kind, ignoreCase: true);

    private static string KindName(PartyAddressKind kind) => kind switch
    {
        PartyAddressKind.Delivery => "delivery",
        PartyAddressKind.Billing => "billing",
        _ => "registered",
    };

    private static string? Blank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
