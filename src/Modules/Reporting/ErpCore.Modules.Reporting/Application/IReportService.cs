using ErpCore.SharedKernel;

namespace ErpCore.Modules.Reporting.Application;

/// <summary>The reports, composed from the owner modules' query contracts; each returns an expected failure rather than throwing.</summary>
internal interface IReportService
{
    Task<Result<SalesReportView>> SalesAsync(SalesReportQuery query, CancellationToken cancellationToken);

    Task<Result<StockReportView>> StockAsync(StockReportQuery query, CancellationToken cancellationToken);

    /// <summary>The comparison <see cref="StockAsync"/> gives with the report, on its own and with the same figures.</summary>
    Task<Result<StockReconciliationView>> StockReconciliationAsync(DateOnly asOf, bool withCost, CancellationToken cancellationToken);

    Task<Result<ReceivablesReportView>> ReceivablesAsync(ReceivablesReportQuery query, CancellationToken cancellationToken);

    /// <summary>Stock value, receivables, sales and their VAT of one month, by documents and by the journal.</summary>
    Task<Result<MonthEndView>> MonthEndAsync(MonthEndQuery query, CancellationToken cancellationToken);

    Task<Result<DashboardView>> DashboardAsync(DashboardQuery query, CancellationToken cancellationToken);

    /// <summary>Today by shop as <see cref="DashboardAsync"/> gives it, on its own: it reads one day and none of the other figures.</summary>
    Task<Result<ShopsDayView>> ShopsDayAsync(DateOnly today, CancellationToken cancellationToken);
}
