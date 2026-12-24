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
}

/// <summary>One price list; <see cref="Currency"/> is the ISO code every price in it is in.</summary>
public sealed record PriceListInfo(Guid Id, string Name, bool IsDefault, string Currency);

/// <summary>A net unit price and the date it holds from.</summary>
public sealed record PriceListPrice(decimal UnitPrice, DateOnly ValidFrom);
