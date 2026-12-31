namespace ErpCore.Modules.Parties.Contracts;

/// <summary>One party as the documents that name it read it: a snapshot source, never a live reference.</summary>
public interface IPartyQuery
{
    /// <summary>The party, or null when it does not exist in the current company.</summary>
    Task<PartyInfo?> GetAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>
    /// The names of the parties that exist in the current company, keyed by id. A report that groups by customer reads its labels in
    /// one query instead of one per row; an id the company does not have is simply absent.
    /// </summary>
    Task<IReadOnlyDictionary<Guid, string>> GetNamesAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken);

    /// <summary>Those of <paramref name="ids"/> that are a shop's retail buyer in the current company, offered or not, in one read.</summary>
    Task<IReadOnlySet<Guid>> RetailBuyersAmongAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken);

    /// <summary>
    /// At most <paramref name="limit"/> parties of the current company in <paramref name="role"/> whose name or tax id contains
    /// <paramref name="text"/>, case-insensitively, by name. The global search box reads its customers and suppliers here.
    /// </summary>
    Task<IReadOnlyList<PartySearchHit>> SearchAsync(string text, PartyRole role, int limit, CancellationToken cancellationToken);

    /// <summary>The parties of <paramref name="ids"/> that exist in the current company, keyed by id, in one read.</summary>
    Task<IReadOnlyDictionary<Guid, PartySummary>> GetManyAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken);

    /// <summary>
    /// Whom the rows of a file mean, one answer per row and in the same order: the parties of the current company in
    /// <paramref name="role"/> with the row's tax id, or, when the row has none, with exactly its name, letter case aside. Nothing is
    /// guessed: two parties are both answered, deactivated ones too, and a row nobody is found for only gets a hint.
    /// </summary>
    Task<IReadOnlyList<PartyMatch>> MatchAsync(
        PartyRole role, IReadOnlyList<PartyDescription> rows, CancellationToken cancellationToken);
}

/// <summary>How a row of a file names a party; the tax id is as it is written there.</summary>
public sealed record PartyDescription(string? TaxId, string? Name);

/// <summary>
/// Whom a row means. <see cref="Nearest"/> is only for a row nobody was found for: the name of the one active party whose name is close,
/// for a person to read. It is never a choice.
/// </summary>
public sealed record PartyMatch(IReadOnlyList<PartySummary> Found, string? Nearest = null);

/// <summary>What decides whether a document may name a party.</summary>
public sealed record PartySummary(
    Guid Id, string Name, string? TaxId, bool IsCustomer, bool IsSupplier, bool IsActive, bool IsRetailBuyer);

/// <summary>The role a party is searched in: one party can be both, and then it is a hit in both.</summary>
public enum PartyRole
{
    Customer,
    Supplier,
}

/// <summary>
/// One party a search found: what a result row shows and the id it opens. A deactivated party is still found (its documents name it)
/// and says so in <see cref="IsActive"/>.
/// </summary>
public sealed record PartySearchHit(Guid Id, string Name, string? TaxId, bool IsActive);

/// <summary>
/// A customer or supplier with the address a document prints: the primary billing address, else the primary registered one, else
/// nothing. The tax id and the address are what a tax document has to carry. <see cref="RetailWarehouseId"/> is set on a shop's retail
/// buyer and names its warehouse.
/// </summary>
public sealed record PartyInfo(
    Guid Id,
    string Name,
    string? TaxId,
    string Country,
    string? Email,
    bool IsCustomer,
    bool IsSupplier,
    bool IsActive,
    PartyAddressInfo? Address,
    Guid? RetailWarehouseId = null);

/// <summary>One postal address of a party, as a document prints it.</summary>
public sealed record PartyAddressInfo(string Line1, string? Line2, string City, string? PostalCode, string Country);
