using ErpCore.SharedKernel;

namespace ErpCore.Modules.Catalog.Application;

/// <summary>
/// The reads that fill the table of a price-setting document (GH #775 PR C). They write nothing: which products a fill adds, and the
/// price in force on a date in each chosen list. Prices travel as decimal strings with at most four decimals.
/// </summary>
internal interface IPriceFillService
{
    /// <summary>The products one fill mode names, each with its prices in the chosen lists.</summary>
    Task<Result<PriceFillView>> FillAsync(PriceFillQuery query, CancellationToken cancellationToken);

    /// <summary>The prices in force of the products of a stored document, or of the named products.</summary>
    Task<Result<PriceFillView>> CurrentPricesAsync(CurrentPricesQuery query, CancellationToken cancellationToken);
}

internal sealed record PriceFillQuery(string? Mode, Guid? GroupId, IReadOnlyList<Guid> PriceListIds, Guid? FromListId, DateOnly? On);

internal sealed record CurrentPricesQuery(Guid? DocumentId, IReadOnlyList<Guid> ProductIds, IReadOnlyList<Guid> PriceListIds, DateOnly? On);

internal sealed record PriceFillView(DateOnly On, IReadOnlyList<PriceFillProductView> Products);

/// <summary>One product row. <c>FromPrice</c> is the price to copy, only in the copy mode.</summary>
internal sealed record PriceFillProductView(
    Guid ProductId,
    string Code,
    string Name,
    string UnitCode,
    string? FromPrice,
    IReadOnlyList<PriceFillPriceView> Prices);

/// <summary>The price in force in one list; a list without one on the date is left out, never answered as zero.</summary>
internal sealed record PriceFillPriceView(Guid PriceListId, string UnitPrice);
