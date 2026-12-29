using ErpCore.Infrastructure.Records;
using ErpCore.Modules.Parties.Contracts;
using ErpCore.Modules.Parties.Domain;
using Microsoft.EntityFrameworkCore;

namespace ErpCore.Modules.Parties.Infrastructure;

/// <summary>The <c>IPartyQuery</c> the sales module asks before it puts a buyer on a document, inventory before it puts a supplier on a receipt, and the reports ask for their labels.</summary>
internal sealed class PartyQuery(PartiesDbContext db) : IPartyQuery, IPartyNameQuery
{
    /// <summary>
    /// The most parties one text names to the search box and the other modules' document searches, so a short text in a company with thousands of parties does not send
    /// thousands of ids into each of their queries. Customers and suppliers share it: those whose name starts with the text first, then
    /// by name, so a short whole name is not pushed out by longer names that hold it. What is then missed: a document of a party beyond
    /// the first 200 is not found by the name the party has now. It is still found by its number, and a posted invoice or a receipt by
    /// the name printed on it; a draft invoice or credit note has neither, so only more of the name finds it.
    /// </summary>
    private const int MostNames = 200;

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

    public async Task<IReadOnlySet<Guid>> RetailBuyersAmongAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(ids);
        if (ids.Count == 0)
        {
            return new HashSet<Guid>();
        }

        var wanted = ids.Select(id => new PartyId(id)).ToArray();
        var found = await db.Parties
            .AsNoTracking()
            .Where(party => wanted.Contains(party.Id) && party.RetailWarehouseId != null)
            .Select(party => party.Id)
            .ToListAsync(cancellationToken);
        return found.Select(id => id.Value).ToHashSet();
    }

    public async Task<IReadOnlyList<Guid>> IdsByNameAsync(string text, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(text);
        var pattern = LikePattern.ContainsSearch(text.Trim());
        // The same pattern without its leading wildcard: the names that start with the text.
        var start = pattern[1..];
        return await Named(pattern)
            .OrderByDescending(party => EF.Functions.Like(LikePattern.Folded(party.Name), start, "\\"))
            // Folded here too: as a letter of its own "ı" sorts after "i", and "Alı" would come behind every "Aliyev".
            .ThenBy(party => LikePattern.Folded(party.Name))
            .ThenBy(party => party.Name)
            .ThenBy(party => party.Id)
            .Take(MostNames)
            .Select(party => party.Id.Value)
            .ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<Guid>> EveryIdByNameAsync(string text, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(text);
        return await Named(LikePattern.ContainsSearch(text.Trim())).Select(party => party.Id.Value).ToListAsync(cancellationToken);
    }

    private IQueryable<Party> Named(string pattern) =>
        db.Parties.AsNoTracking().Where(party => EF.Functions.Like(LikePattern.Folded(party.Name), pattern, "\\"));

    public async Task<IReadOnlyList<PartySearchHit>> SearchAsync(
        string text,
        PartyRole role,
        int limit,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(text);
        var pattern = LikePattern.ContainsSearch(text.Trim());
        var parties = db.Parties.AsNoTracking();
        parties = role == PartyRole.Customer ? parties.Where(party => party.IsCustomer) : parties.Where(party => party.IsSupplier);
        return await parties
            .Where(party => EF.Functions.Like(LikePattern.Folded(party.Name), pattern, "\\")
                || (party.TaxId != null && EF.Functions.Like(LikePattern.Folded(party.TaxId), pattern, "\\")))
            .OrderBy(party => party.Name)
            .ThenBy(party => party.Id)
            .Take(limit)
            .Select(party => new PartySearchHit(party.Id.Value, party.Name, party.TaxId, party.IsActive))
            .ToListAsync(cancellationToken);
    }
}
