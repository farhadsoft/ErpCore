using ErpCore.SharedKernel;

namespace ErpCore.Modules.Reporting.Application;

/// <summary>The reports, composed from the owner modules' query contracts; each returns an expected failure rather than throwing.</summary>
internal interface IReportService
{
    Task<Result<SalesReportView>> SalesAsync(SalesReportQuery query, CancellationToken cancellationToken);

    Task<Result<StockReportView>> StockAsync(StockReportQuery query, CancellationToken cancellationToken);

    Task<Result<ReceivablesReportView>> ReceivablesAsync(ReceivablesReportQuery query, CancellationToken cancellationToken);

    Task<Result<DashboardView>> DashboardAsync(DashboardQuery query, CancellationToken cancellationToken);
}
