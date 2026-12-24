using System.Data.Common;

namespace ErpCore.Modules.Catalog.Contracts;

/// <summary>The price lists of the current company and the sales prices in them: what a sales document reads to fill in its lines.</summary>
public interface IPriceListQuery
{
    /// <summary>Every price list of the current company, the default one first and the rest by name.</summary>
    Task<IReadOnlyList<PriceListInfo>> ListAsync(CancellationToken cancellationToken);

    /// <summary>The list, or null when the current company has none with this id.</summary>
    Task<PriceListInfo?> FindAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>
    /// The price of each product in one list on a date, keyed by product id and read in one query: the row with the latest
    /// <c>ValidFrom</c> not after <paramref name="onDate"/>. A product without a price on that date is absent, never zero.
    /// </summary>
    Task<IReadOnlyDictionary<Guid, PriceListPrice>> PricesAsync(
        Guid priceListId,
        IReadOnlyCollection<Guid> productIds,
        DateOnly onDate,
        CancellationToken cancellationToken);

    /// <summary>
    /// Joins the caller's posting transaction, takes the company's price lock <b>shared</b> and returns which of the price documents are
    /// still posted (GH #775, PR F). A posted invoice keeps the mark of a document that is in this answer and forgets the others; while
    /// the transaction is open no price document of the company can be unposted, posted or changed, so the answer holds until commit.
    /// Called after the caller's own row lock and before it takes a number, so the order of locks is never the other way round.
    /// </summary>
    Task<IReadOnlySet<Guid>> PinAsync(
        IReadOnlyCollection<Guid> priceDocumentIds,
        DbTransaction transaction,
        CancellationToken cancellationToken);

    /// <summary>
    /// The same prices for many products on many dates, read in one query: a report prices each sale on its own date. A pair without a
    /// price is absent, never zero, and the cost list answers nothing here either.
    /// </summary>
    Task<IReadOnlyDictionary<ProductOnDate, PriceListPrice>> PricesAsync(
        Guid priceListId,
        IReadOnlyCollection<ProductOnDate> wanted,
        CancellationToken cancellationToken);
}

/// <summary>
/// The cost list of the current company, for the reports alone. Every answer is a cost, and this read checks no permission: the caller
/// must hold <c>inventory.cost.read</c> before it asks. The list is found by its standard kind, never by its name.
/// </summary>
public interface ICostPriceListQuery
{
    /// <summary>The cost list, or null when the current company has none.</summary>
    Task<PriceListInfo?> FindAsync(CancellationToken cancellationToken);

    /// <summary>The prices in the cost list, by the rules of <see cref="IPriceListQuery"/>: a pair without a price is absent.</summary>
    Task<IReadOnlyDictionary<ProductOnDate, PriceListPrice>> PricesAsync(
        IReadOnlyCollection<ProductOnDate> wanted,
        CancellationToken cancellationToken);
}

/// <summary>One product on one date: what a price is asked for.</summary>
public readonly record struct ProductOnDate(Guid ProductId, DateOnly Date);

/// <summary>One price list; <see cref="Currency"/> is the ISO code every price in it is in.</summary>
public sealed record PriceListInfo(Guid Id, string Name, bool IsDefault, string Currency);

/// <summary>
/// A net unit price and the date it holds from. <paramref name="SourceDocumentId"/> is the price document that wrote the row, null for a
/// price typed on the product card (GH #775): a sales line is marked only with a document's id.
/// </summary>
public sealed record PriceListPrice(decimal UnitPrice, DateOnly ValidFrom, Guid? SourceDocumentId = null);
