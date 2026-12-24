namespace ErpCore.Modules.Catalog.Contracts;

/// <summary>
/// The question Catalog asks before it unposts a price document: does any posted document of another module still stand on a price
/// this one wrote? Catalog takes every registered answerer; with none registered (until Sales registers one) nothing depends (GH #775).
/// </summary>
public interface IPriceDocumentDependants
{
    /// <summary>The posted documents of the current company that carry the price document's mark: the total, and at most <paramref name="take"/> of them.</summary>
    Task<PriceDocumentDependantsResult> PostedAsync(Guid priceDocumentId, int take, CancellationToken cancellationToken);
}

/// <summary>How many posted documents depend on a price document, and the first few of them.</summary>
public sealed record PriceDocumentDependantsResult(int Total, IReadOnlyList<PriceDocumentDependant> Items);

/// <summary>One dependant, as it is named to the user: its kind, number and date.</summary>
public sealed record PriceDocumentDependant(string Kind, Guid Id, string Number, DateOnly Date);
