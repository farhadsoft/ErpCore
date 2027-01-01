using System.Linq.Expressions;
using System.Text;
using ErpCore.Infrastructure.Import;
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

    /// <summary>How many different names one file gets a hint for: each is compared with every name of the company.</summary>
    private const int MostHints = 100;

    /// <summary>A shorter name is part of too many others to be a hint.</summary>
    private const int ShortestHint = 4;

    private static readonly Expression<Func<Party, PartySummary>> Summary = party => new PartySummary(
        party.Id.Value, party.Name, party.TaxId, party.IsCustomer, party.IsSupplier, party.IsActive, party.RetailWarehouseId != null);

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
        // The whole text without the leading wildcard: the names that start with it come first.
        var start = LikePattern.ContainsSearch(text.Trim())[1..];
        return await Named(LikePattern.ContainsWords(text))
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
        return await Named(LikePattern.ContainsWords(text)).Select(party => party.Id.Value).ToListAsync(cancellationToken);
    }

    private IQueryable<Party> Named(string[] patterns) =>
        db.Parties.AsNoTracking().Where(party => patterns.All(pattern => EF.Functions.Like(LikePattern.Folded(party.Name), pattern)));

    public async Task<IReadOnlyList<PartySearchHit>> SearchAsync(
        string text,
        PartyRole role,
        int limit,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(text);
        var patterns = LikePattern.ContainsWords(text);
        return await InRole(role)
            .Where(party => patterns.All(pattern => EF.Functions.Like(LikePattern.Folded(party.Name), pattern))
                || (party.TaxId != null && patterns.All(pattern => EF.Functions.Like(LikePattern.Folded(party.TaxId), pattern))))
            .OrderBy(party => party.Name)
            .ThenBy(party => party.Id)
            .Take(limit)
            .Select(party => new PartySearchHit(party.Id.Value, party.Name, party.TaxId, party.IsActive))
            .ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyDictionary<Guid, PartySummary>> GetManyAsync(
        IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(ids);
        if (ids.Count == 0)
        {
            return new Dictionary<Guid, PartySummary>();
        }

        var wanted = ids.Select(id => new PartyId(id)).ToArray();
        return await db.Parties
            .AsNoTracking()
            .Where(party => wanted.Contains(party.Id))
            .Select(Summary)
            .ToDictionaryAsync(party => party.Id, cancellationToken);
    }

    public async Task<IReadOnlyList<PartyMatch>> MatchAsync(
        PartyRole role, IReadOnlyList<PartyDescription> rows, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(rows);
        var asked = rows.Select(row => (TaxIds: TaxIds.StoredForms(row.TaxId), Name: NameKey(row.Name))).ToList();
        string[] taxIds = [.. asked.SelectMany(row => row.TaxIds).Distinct(StringComparer.Ordinal)];

        // The database folds more letters into one than an exact name allows, so its answer is narrowed below.
        string[] names =
        [
            .. rows.Zip(asked)
                .Where(row => row.Second.TaxIds.Count == 0 && row.Second.Name is not null)
                .Select(row => LikePattern.SearchKey(row.First.Name!.Trim()))
                .Distinct(StringComparer.Ordinal),
        ];
        var found = taxIds.Length == 0 && names.Length == 0
            ? []
            : await InRole(role)
                .Where(party => (party.TaxId != null && taxIds.Contains(party.TaxId)) || names.Contains(LikePattern.Folded(party.Name)))
                .OrderBy(party => party.Name)
                .ThenBy(party => party.Id)
                .Select(Summary)
                .ToListAsync(cancellationToken);
        var byTaxId = found.Where(party => party.TaxId is not null).ToLookup(party => party.TaxId!, StringComparer.Ordinal);
        var byName = found.ToLookup(party => NameKey(party.Name)!, StringComparer.Ordinal);
        List<PartySummary>[] matches =
        [
            .. asked.Select(row => row.TaxIds.Count > 0
                ? row.TaxIds.SelectMany(taxId => byTaxId[taxId]).ToList()
                : row.Name is null ? [] : byName[row.Name].ToList()),
        ];

        var unknown = rows.Zip(matches).Where(row => row.Second.Count == 0).Select(row => row.First.Name).ToList();
        var nearest = await NearestAsync(role, unknown, cancellationToken);
        return
        [
            .. rows.Zip(matches).Select(row => new PartyMatch(
                row.Second,
                row.Second.Count == 0 && row.First.Name is { } name ? nearest.GetValueOrDefault(LikePattern.SearchKey(name.Trim())) : null)),
        ];
    }

    /// <summary>For each folded name the one active party whose name holds it or is held by it; a name with two such parties is absent.</summary>
    private async Task<Dictionary<string, string>> NearestAsync(
        PartyRole role, IReadOnlyCollection<string?> unknown, CancellationToken cancellationToken)
    {
        var nearest = new Dictionary<string, string>(StringComparer.Ordinal);
        string[] keys =
        [
            .. unknown.OfType<string>()
                .Select(name => LikePattern.SearchKey(name.Trim()))
                .Where(key => key.Length >= ShortestHint)
                .Distinct(StringComparer.Ordinal)
                .Take(MostHints),
        ];
        if (keys.Length == 0)
        {
            return nearest;
        }

        var names = (await InRole(role)
                .Where(party => party.IsActive && party.RetailWarehouseId == null)
                .Select(party => party.Name)
                .ToListAsync(cancellationToken))
            .Select(name => (Name: name, Key: LikePattern.SearchKey(name)))
            .Where(party => party.Key.Length >= ShortestHint)
            .ToList();
        foreach (var key in keys)
        {
            var close = names
                .Where(party => party.Key.Contains(key, StringComparison.Ordinal) || key.Contains(party.Key, StringComparison.Ordinal))
                .Take(2)
                .ToList();
            if (close.Count == 1)
            {
                nearest[key] = close[0].Name;
            }
        }

        return nearest;
    }

    /// <summary>A name as two spellings of it are compared: the letters stay, only their case goes. Null for a name with nothing in it.</summary>
    private static string? NameKey(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return null;
        }

        try
        {
            return ImportText.Fold(name.Normalize(NormalizationForm.FormC));
        }
        catch (ArgumentException)
        {
            // Not valid Unicode, so it cannot be composed and is compared as it came.
            return ImportText.Fold(name);
        }
    }

    private IQueryable<Party> InRole(PartyRole role) => role == PartyRole.Customer
        ? db.Parties.AsNoTracking().Where(party => party.IsCustomer)
        : db.Parties.AsNoTracking().Where(party => party.IsSupplier);
}
