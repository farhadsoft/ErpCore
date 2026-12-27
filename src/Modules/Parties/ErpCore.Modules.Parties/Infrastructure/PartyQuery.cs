using ErpCore.Infrastructure.Records;
using ErpCore.Modules.Parties.Contracts;
using ErpCore.Modules.Parties.Domain;
using Microsoft.EntityFrameworkCore;

namespace ErpCore.Modules.Parties.Infrastructure;

/// <summary>The <c>IPartyQuery</c> the sales module asks before it puts a buyer on a document, inventory before it puts a supplier on a receipt, and the reports ask for their labels.</summary>
internal sealed class PartyQuery(PartiesDbContext db) : IPartyQuery
{
    public async Task<PartyInfo?> GetAsync(Guid id, CancellationToken cancellationToken)
    {
        var partyId = new PartyId(id);
        var party = await db.Parties.FirstOrDefaultAsync(entity => entity.Id == partyId, cancellationToken);
        if (party is null)
        {
            return null;
        }

        // One query for the primary addresses of both kinds, then the documented order: billing first, registered second.
        var primaries = await db.Addresses
            .Where(address => address.PartyId == partyId && address.IsPrimary)
            .ToListAsync(cancellationToken);
        var address = primaries.FirstOrDefault(candidate => candidate.Kind == PartyAddressKind.Billing)
            ?? primaries.FirstOrDefault(candidate => candidate.Kind == PartyAddressKind.Registered);

        return new PartyInfo(
            party.Id.Value,
            party.Name,
            party.TaxId,
            party.Country,
            party.Email,
            party.IsCustomer,
            party.IsSupplier,
            party.IsActive,
            address is null
                ? null
                : new PartyAddressInfo(address.Line1, address.Line2, address.City, address.PostalCode, address.Country),
            party.RetailWarehouseId);
    }

    public async Task<IReadOnlyDictionary<Guid, string>> GetNamesAsync(
        IReadOnlyCollection<Guid> ids,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(ids);
        if (ids.Count == 0)
        {
            return new Dictionary<Guid, string>();
        }

        var wanted = ids.Select(id => new PartyId(id)).ToArray();
        return await db.Parties
            .AsNoTracking()
            .Where(party => wanted.Contains(party.Id))
            .ToDictionaryAsync(party => party.Id.Value, party => party.Name, cancellationToken);
    }

    public async Task<IReadOnlyList<PartySearchHit>> SearchAsync(
        string text,
        PartyRole role,
        int limit,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(text);
        // Folded as the record lists are, so qızıl finds QIZIL.
        var pattern = LikePattern.ContainsFolded(text.Trim());
        var parties = db.Parties.AsNoTracking();
        parties = role == PartyRole.Customer ? parties.Where(party => party.IsCustomer) : parties.Where(party => party.IsSupplier);
        return await parties
            .Where(party => EF.Functions.ILike(party.Name.Replace("ı", "i").Replace("İ", "i"), pattern, "\\")
                || (party.TaxId != null && EF.Functions.ILike(party.TaxId, pattern, "\\")))
            .OrderBy(party => party.Name)
            .ThenBy(party => party.Id)
            .Take(limit)
            .Select(party => new PartySearchHit(party.Id.Value, party.Name, party.TaxId, party.IsActive))
            .ToListAsync(cancellationToken);
    }
}
