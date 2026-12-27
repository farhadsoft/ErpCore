namespace ErpCore.Modules.Catalog.Contracts;

/// <summary>The price-setting documents the global search finds. The caller has checked <c>catalog.read</c>.</summary>
public interface IPriceDocumentSearchQuery
{
    /// <summary>At most <paramref name="limit"/> price documents whose number contains <paramref name="text"/>, newest first; a draft has no number.</summary>
    Task<IReadOnlyList<PriceDocumentSearchHit>> ByNumberAsync(string text, int limit, CancellationToken cancellationToken);
}

/// <summary>One price document a search found, without any price.</summary>
public sealed record PriceDocumentSearchHit(Guid Id, string Number, DateOnly Date);
