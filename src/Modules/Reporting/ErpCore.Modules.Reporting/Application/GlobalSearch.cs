using ErpCore.Modules.Catalog.Contracts;
using ErpCore.Modules.Parties.Contracts;
using ErpCore.Modules.Sales.Contracts;
using ErpCore.SharedKernel;

namespace ErpCore.Modules.Reporting.Application;

/// <summary>
/// The one search box: customers, suppliers, products and sales documents, each read through its owner module's query contract
/// (architecture rule 3), so the owner's row-level security scopes every hit to the current company. A kind the caller may not read
/// is not asked at all and comes back null, never empty.
/// </summary>
internal sealed class GlobalSearch(IPartyQuery parties, IProductQuery products, ISalesInvoiceQuery documents)
{
    /// <summary>The most hits of one kind: a search box suggests, the kind's own list pages.</summary>
    public const int HitsPerKind = 5;

    /// <summary>The longest text searched; anything longer is a mistake, not a search.</summary>
    public const int MaxQueryLength = 100;

    public static readonly Error QueryRequired = new("search.query_required", "Type something to search for.");

    public static readonly Error QueryInvalid = new("search.query_invalid", "The search text cannot hold control characters.");

    public static readonly Error QueryTooLong = new("search.query_too_long", $"Search for at most {MaxQueryLength} characters.");

    public async Task<Result<SearchView>> SearchAsync(string? query, SearchScope scope, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(scope);
        var text = query?.Trim();
        if (string.IsNullOrEmpty(text))
        {
            return Result.Failure<SearchView>(QueryRequired);
        }

        if (text.Length > MaxQueryLength)
        {
            return Result.Failure<SearchView>(QueryTooLong);
        }

        // PostgreSQL text cannot hold U+0000, so a NUL would fail the query; no control character belongs in a search box.
        if (text.Any(char.IsControl))
        {
            return Result.Failure<SearchView>(QueryInvalid);
        }

        // One after another: customers and suppliers share the parties context, and a context runs one query at a time.
        var customers = scope.Parties ? await parties.SearchAsync(text, PartyRole.Customer, HitsPerKind, cancellationToken) : null;
        var suppliers = scope.Parties ? await parties.SearchAsync(text, PartyRole.Supplier, HitsPerKind, cancellationToken) : null;
        var productHits = scope.Products ? await products.SearchAsync(text, HitsPerKind, cancellationToken) : null;
        var documentHits = scope.Documents ? await documents.SearchByNumberAsync(text, HitsPerKind, scope.DocumentWarehouses, cancellationToken) : null;
        return Result.Success(new SearchView(text, customers, suppliers, productHits, documentHits));
    }
}

/// <summary>
/// Which kinds the caller may read: <c>parties.read</c>, <c>catalog.read</c> and <c>sales.read</c>.
/// <paramref name="DocumentWarehouses"/> are the shops of a member limited to some locations, and null for one who is not.
/// </summary>
internal sealed record SearchScope(bool Parties, bool Products, bool Documents, IReadOnlyCollection<Guid>? DocumentWarehouses = null);

/// <summary>The hits of one search; a null kind is one the caller may not read.</summary>
internal sealed record SearchView(
    string Query,
    IReadOnlyList<PartySearchHit>? Customers,
    IReadOnlyList<PartySearchHit>? Suppliers,
    IReadOnlyList<ProductSearchHit>? Products,
    IReadOnlyList<DocumentSearchHit>? Documents);
