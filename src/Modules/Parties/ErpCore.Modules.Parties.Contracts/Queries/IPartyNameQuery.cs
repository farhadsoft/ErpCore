namespace ErpCore.Modules.Parties.Contracts;

/// <summary>
/// The parties a name names, for a module that stores only the id of a customer or a supplier and searches its documents by name
/// without reading the <c>parties</c> schema (architecture rule 3).
/// </summary>
public interface IPartyNameQuery
{
    /// <summary>
    /// The ids of the parties of the current company, of either role, whose name contains <paramref name="text"/>, case-insensitively
    /// also when the text is typed without the letters of Azerbaijani ("sefeq" finds "Şəfəq"): at most 200, those whose name starts
    /// with the text first and then by name, so a party beyond them is not among them.
    /// </summary>
    Task<IReadOnlyList<Guid>> IdsByNameAsync(string text, CancellationToken cancellationToken);

    /// <summary>The same match with no limit, for a journal's own list, which must not leave a matching document out.</summary>
    Task<IReadOnlyList<Guid>> EveryIdByNameAsync(string text, CancellationToken cancellationToken);
}
