using ErpCore.SharedKernel;

namespace ErpCore.Modules.Reporting.Application;

/// <summary>The two reports with one row per product: what was sold, and what it earned.</summary>
internal interface IProductReports
{
    Task<Result<ProductSalesView>> SalesAsync(ProductReportQuery query, CancellationToken cancellationToken);

    /// <summary>
    /// Sales less their cost: the booked cost, or the prices of <paramref name="priceListId"/> on each sale's date. Refused without the
    /// right to read costs, whichever is chosen.
    /// </summary>
    Task<Result<ProductIncomeView>> IncomeAsync(ProductReportQuery query, Guid? priceListId, CancellationToken cancellationToken);
}
