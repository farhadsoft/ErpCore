using ErpCore.Modules.Catalog.Contracts;
using ErpCore.Modules.Inventory.Contracts;
using ErpCore.Modules.Parties.Contracts;
using ErpCore.Modules.Payments.Contracts;
using ErpCore.Modules.Sales.Contracts;
using ErpCore.SharedKernel;

namespace ErpCore.Modules.Reporting.Application;

/// <summary>
/// The one search box: customers, suppliers, products and documents, each read through its owner module's query contract
/// (architecture rule 3), so the owner's row-level security scopes every hit to the current company and the owner applies its own
/// list's location rule. A kind the caller may not read is not asked at all. No hit carries an amount.
/// </summary>
internal sealed class GlobalSearch(
    IPartyQuery parties,
    IPartyNameQuery partyNames,
    IProductQuery products,
    ISalesSearchQuery sales,
    IStockSearchQuery stock,
    IPriceDocumentSearchQuery prices,
    IMoneySearchQuery money)
{
    /// <summary>The most hits of one kind: a search box suggests, the kind's own list pages.</summary>
    public const int HitsPerKind = 5;

    /// <summary>The longest text searched; anything longer is a mistake, not a search.</summary>
    public const int MaxQueryLength = 100;

    /// <summary>
    /// The shortest text that searches the documents: one letter is in half of their numbers and names, and each kind of them is a
    /// search over a whole table.
    /// </summary>
    public const int MinDocumentLength = 2;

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

        // One after another: the queries of one module share its context, and a context runs one query at a time.
        var more = new List<string>();
        const int Take = HitsPerKind + 1;
        var customers = scope.Parties ? Cut(await parties.SearchAsync(text, PartyRole.Customer, Take, cancellationToken), "customer", more) : null;
        var suppliers = scope.Parties ? Cut(await parties.SearchAsync(text, PartyRole.Supplier, Take, cancellationToken), "supplier", more) : null;
        var productHits = scope.Catalog ? Cut(await products.SearchAsync(text, Take, cancellationToken), "product", more) : null;
        var documents = scope.Sales || scope.Stock || scope.Catalog || scope.MoneyOut || scope.ShopExpenses
            ? await DocumentsAsync(text, scope, more, cancellationToken)
            : null;
        return Result.Success(new SearchView(text, customers, suppliers, productHits, documents, more));
    }

    private async Task<IReadOnlyList<SearchDocument>> DocumentsAsync(
        string text,
        SearchScope scope,
        List<string> more,
        CancellationToken cancellationToken)
    {
        if (text.Length < MinDocumentLength)
        {
            return [];
        }

        const int Take = HitsPerKind + 1;
        IReadOnlyList<Guid> named = scope.Sales || scope.Stock ? await partyNames.IdsByNameAsync(text, cancellationToken) : [];
        var found = new List<Found>();

        if (scope.Sales)
        {
            var search = new SalesSearch(text, named, Take);
            Add("order", await sales.OrdersAsync(search, cancellationToken));
            Add("invoice", await sales.InvoicesAsync(search, cancellationToken));
            Add("credit_note", await sales.CreditNotesAsync(search, cancellationToken));
        }

        if (scope.Stock)
        {
            var search = new StockSearch(text, named, Take);
            AddStock("receipt", await stock.ReceiptsAsync(search, cancellationToken));
            AddStock("issue", await stock.IssuesAsync(search, cancellationToken));
            AddStock("transfer", await stock.TransfersAsync(search, cancellationToken));
            AddStock("opening", await stock.OpeningsAsync(search, cancellationToken));
            AddStock("count", await stock.CountsAsync(search, cancellationToken));
        }

        if (scope.Catalog)
        {
            Keep("price_document", (await prices.ByNumberAsync(text, Take, cancellationToken))
                .Select(hit => new Found(hit.Id, hit.Number, hit.Date)));
        }

        if (scope.MoneyOut)
        {
            AddMoney("supplier_payment", await money.SupplierPaymentsAsync(text, Take, cancellationToken));
            AddMoney("expense", await money.ExpensesAsync(text, Take, cancellationToken));
            AddMoney("money_transfer", await money.TransfersAsync(text, Take, cancellationToken));
            AddMoney("owner_money", await money.OwnerMoneyAsync(text, Take, cancellationToken));
        }
        else if (scope.ShopExpenses)
        {
            AddMoney("expense", await money.ShopExpensesAsync(text, Take, cancellationToken));
        }

        // The names a document did not print itself, in one read.
        var unnamed = found.Where(hit => hit.Name is null && hit.PartyId is not null).Select(hit => hit.PartyId!.Value).Distinct().ToList();
        var names = await parties.GetNamesAsync(unnamed, cancellationToken);
        return
        [
            .. found.Select(hit => new SearchDocument(
                hit.Kind,
                hit.Id,
                hit.Number,
                hit.Date,
                hit.Name ?? (hit.PartyId is { } party ? names.GetValueOrDefault(party) : null),
                hit.Reference)),
        ];

        void Keep(string kind, IEnumerable<Found> hits) =>
            found.AddRange(Cut([.. hits], kind, more).Select(hit => hit with { Kind = kind }));

        void Add(string kind, IReadOnlyList<SalesSearchHit> hits) =>
            Keep(kind, hits.Select(hit => new Found(hit.Id, hit.Number, hit.Date, hit.CustomerId, hit.BuyerName)));

        void AddStock(string kind, IReadOnlyList<StockSearchHit> hits) =>
            Keep(kind, hits.Select(hit =>
                new Found(hit.Id, hit.Number, hit.Date, hit.SupplierId, hit.SupplierName, hit.SupplierDocumentNumber)));

        void AddMoney(string kind, IReadOnlyList<MoneySearchHit> hits) =>
            Keep(kind, hits.Select(hit => new Found(hit.Id, hit.Number, hit.Date, Name: hit.SupplierName)));
    }

    /// <summary>The first <see cref="HitsPerKind"/> of what was asked with one to spare; the spare says the list holds more.</summary>
    private static IReadOnlyList<T> Cut<T>(IReadOnlyList<T> hits, string kind, List<string> more)
    {
        if (hits.Count <= HitsPerKind)
        {
            return hits;
        }

        more.Add(kind);
        return [.. hits.Take(HitsPerKind)];
    }

    /// <summary>A document hit before its party's name is read.</summary>
    private sealed record Found(
        Guid Id,
        string? Number,
        DateOnly Date,
        Guid? PartyId = null,
        string? Name = null,
        string? Reference = null,
        string Kind = "");
}

/// <summary>
/// What the caller may read: <c>parties.read</c>, <c>catalog.read</c> (products and price documents), <c>sales.read</c>,
/// <c>inventory.read</c>, <c>payments.out</c> and <c>payments.shop_expense</c>.
/// </summary>
internal sealed record SearchScope(bool Parties, bool Catalog, bool Sales, bool Stock, bool MoneyOut, bool ShopExpenses);

/// <summary>
/// One document a search found, without any amount: <see cref="Name"/> is its customer or supplier, <see cref="Reference"/> the
/// supplier's own number on a receipt, and a draft has no <see cref="Number"/>.
/// </summary>
internal sealed record SearchDocument(string Kind, Guid Id, string? Number, DateOnly Date, string? Name, string? Reference);

/// <summary>
/// The hits of one search; a null list is one the caller may not read, and <see cref="More"/> names the kinds that hold more hits
/// than are shown.
/// </summary>
internal sealed record SearchView(
    string Query,
    IReadOnlyList<PartySearchHit>? Customers,
    IReadOnlyList<PartySearchHit>? Suppliers,
    IReadOnlyList<ProductSearchHit>? Products,
    IReadOnlyList<SearchDocument>? Documents,
    IReadOnlyList<string> More);
