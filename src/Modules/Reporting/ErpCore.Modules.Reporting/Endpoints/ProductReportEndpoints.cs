using ErpCore.Infrastructure.Authorization;
using ErpCore.Infrastructure.HeavyReads;
using ErpCore.Modules.Audit.Contracts;
using ErpCore.Modules.Identity.Contracts;
using ErpCore.Modules.Inventory.Contracts;
using ErpCore.Modules.Reporting.Application;
using ErpCore.Modules.Reporting.Contracts;
using ErpCore.SharedKernel;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace ErpCore.Modules.Reporting.Endpoints;

/// <summary>
/// Sales by product and Income by product, each with its download. Income needs the right to read costs besides the sales report's,
/// whatever it compares with; a download needs <see cref="ReportingPermissions.Export"/> on top.
/// </summary>
internal static class ProductReportEndpoints
{
    public static RouteGroupBuilder MapProductReports(this RouteGroupBuilder group)
    {
        group.MapGet("/sales-by-product", async (
                [AsParameters] Filters filters,
                int? limit,
                string? cursor,
                IProductReports reports,
                CancellationToken cancellationToken) =>
            {
                var query = await filters.PageAsync(limit, cursor, cancellationToken);
                if (query.IsFailure)
                {
                    return ReportingProblems.Failure(query.Error!);
                }

                var result = await reports.SalesAsync(query.Value, cancellationToken);
                return result.IsSuccess ? Results.Ok(ReportingWire.ProductSales(result.Value)) : ReportingProblems.Failure(result.Error!);
            })
            .HeavyRead()
            .RequirePermission(ReportingPermissions.SalesReport)
            .WithSummary("Sales by product in one shop or all, returns and credit notes taken off");

        group.MapGet("/sales-by-product/export", async (
                [AsParameters] Filters filters,
                string? format,
                string? csv,
                IProductReports reports,
                IAuditTrail audit,
                CancellationToken cancellationToken) =>
            {
                var query = await filters.WholeAsync(cancellationToken);
                if (query.IsFailure)
                {
                    return ReportingProblems.Failure(query.Error!);
                }

                var result = await reports.SalesAsync(query.Value, cancellationToken);
                return result.IsFailure
                    ? ReportingProblems.Failure(result.Error!)
                    : await ReportingEndpoints.FileAsync(
                        ReportTables.ProductSales(result.Value),
                        result.Value.RowCount,
                        format,
                        csv,
                        new
                        {
                            report = "sales-by-product",
                            from = ReportingWire.Date(query.Value.From),
                            to = ReportingWire.Date(query.Value.To),
                            warehouseId = query.Value.WarehouseId,
                            searched = query.Value.Search is not null,
                        },
                        audit,
                        cancellationToken);
            })
            .HeavyRead()
            .RequirePermission(ReportingPermissions.SalesReport)
            .RequirePermission(ReportingPermissions.Export)
            .WithSummary("Downloads Sales by product as CSV or XLSX");

        group.MapGet("/income-by-product", async (
                [AsParameters] Filters filters,
                Guid? priceListId,
                int? limit,
                string? cursor,
                IProductReports reports,
                CancellationToken cancellationToken) =>
            {
                var query = await filters.PageAsync(limit, cursor, cancellationToken);
                if (query.IsFailure)
                {
                    return ReportingProblems.Failure(query.Error!);
                }

                var result = await reports.IncomeAsync(query.Value, priceListId, cancellationToken);
                return result.IsSuccess ? Results.Ok(ReportingWire.ProductIncome(result.Value)) : ReportingProblems.Failure(result.Error!);
            })
            .HeavyRead()
            .RequirePermission(ReportingPermissions.SalesReport)
            .RequirePermission(InventoryPermissions.CostRead)
            .WithSummary("Income by product: sales less their booked cost, or less a price list's prices on the day of sale");

        group.MapGet("/income-by-product/export", async (
                [AsParameters] Filters filters,
                Guid? priceListId,
                string? format,
                string? csv,
                IProductReports reports,
                IAuditTrail audit,
                CancellationToken cancellationToken) =>
            {
                var query = await filters.WholeAsync(cancellationToken);
                if (query.IsFailure)
                {
                    return ReportingProblems.Failure(query.Error!);
                }

                var result = await reports.IncomeAsync(query.Value, priceListId, cancellationToken);
                return result.IsFailure
                    ? ReportingProblems.Failure(result.Error!)
                    : await ReportingEndpoints.FileAsync(
                        ReportTables.ProductIncome(result.Value),
                        result.Value.RowCount,
                        format,
                        csv,
                        new
                        {
                            report = "income-by-product",
                            from = ReportingWire.Date(query.Value.From),
                            to = ReportingWire.Date(query.Value.To),
                            warehouseId = query.Value.WarehouseId,
                            priceListId,
                            searched = query.Value.Search is not null,
                        },
                        audit,
                        cancellationToken);
            })
            .HeavyRead()
            .RequirePermission(ReportingPermissions.SalesReport)
            .RequirePermission(InventoryPermissions.CostRead)
            .RequirePermission(ReportingPermissions.Export)
            .WithSummary("Downloads Income by product as CSV or XLSX");

        return group;
    }

    /// <summary>The filters all four routes share, and the two ways to ask: one page for the screen, everything for a file.</summary>
    internal sealed record Filters(
        string? From,
        string? To,
        Guid? WarehouseId,
        string? Search,
        ITenantProfileQuery Profiles,
        IClock Clock)
    {
        public async Task<Result<ProductReportQuery>> PageAsync(int? limit, string? cursor, CancellationToken cancellationToken)
        {
            var after = ProductPosition.FromCursor(cursor);
            return after.IsFailure
                ? Result.Failure<ProductReportQuery>(after.Error!)
                : await QueryAsync(
                    Math.Clamp(limit ?? ReportingLimits.ProductPageSize, 1, ReportingLimits.PageSize), after.Value, true, cancellationToken);
        }

        public Task<Result<ProductReportQuery>> WholeAsync(CancellationToken cancellationToken) =>
            QueryAsync(ReportingLimits.ExportRows, null, withLedgerCheck: false, cancellationToken);

        private async Task<Result<ProductReportQuery>> QueryAsync(
            int limit,
            ProductPosition? after,
            bool withLedgerCheck,
            CancellationToken cancellationToken)
        {
            // The company's own date, not UTC's: just after midnight in Baku the period already ends today.
            var range = ReportingWire.Range(From, To, await Profiles.TodayAsync(Clock, cancellationToken));
            return range.IsFailure
                ? Result.Failure<ProductReportQuery>(range.Error!)
                : Result.Success(new ProductReportQuery(
                    range.Value.From,
                    range.Value.To,
                    WarehouseId,
                    string.IsNullOrWhiteSpace(Search) ? null : Search.Trim(),
                    limit,
                    after,
                    withLedgerCheck));
        }
    }
}
