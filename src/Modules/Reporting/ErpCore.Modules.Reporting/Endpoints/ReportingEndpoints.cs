using System.Text.Json;
using ErpCore.Infrastructure.Authorization;
using ErpCore.Infrastructure.Export;
using ErpCore.Infrastructure.HeavyReads;
using ErpCore.Infrastructure.Tenancy;
using ErpCore.Modules.Audit.Contracts;
using ErpCore.Modules.Identity.Contracts;
using ErpCore.Modules.Inventory.Contracts;
using ErpCore.Modules.Ledger.Contracts;
using ErpCore.Modules.Payments.Contracts;
using ErpCore.Modules.Reporting.Application;
using ErpCore.Modules.Reporting.Contracts;
using ErpCore.SharedKernel;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace ErpCore.Modules.Reporting.Endpoints;

/// <summary>
/// The report routes: sales, stock on hand and receivables, the home dashboard, and a CSV/XLSX export of each report. Every route is
/// permission-checked; an export needs the report's permission and <see cref="ReportingPermissions.Export"/>, never the export alone.
/// </summary>
internal static class ReportingEndpoints
{
    public static RouteGroupBuilder MapReporting(this RouteGroupBuilder group)
    {
        group.MapGet("/sales", async (
                string? from,
                string? to,
                string? groupBy,
                Guid? customerId,
                Guid? productId,
                int? limit,
                string? cursor,
                bool? all,
                ITenantProfileQuery profiles,
                IClock clock,
                IReportService reports,
                CancellationToken cancellationToken) =>
            {
                var query = SalesQuery(from, to, groupBy, customerId, productId, ReportingWire.Limit(limit, all), cursor, await profiles.TodayAsync(clock, cancellationToken));
                if (query.IsFailure)
                {
                    return ReportingProblems.Failure(query.Error!);
                }

                var result = await reports.SalesAsync(query.Value, cancellationToken);
                return result.IsSuccess ? Results.Ok(ReportingWire.Sales(result.Value)) : ReportingProblems.Failure(result.Error!);
            })
            .HeavyRead()
            .RequirePermission(ReportingPermissions.SalesReport)
            .WithSummary("Sales by period, customer or product, with its reconciliation to the ledger")
            .WithDescription("The rows come in pages of at most 500: pass `nextCursor` back as `cursor`. With `all=true` one answer holds every row, up to the row cap of an export, and `limit` is ignored.");

        group.MapGet("/sales/export", async (
                string? from,
                string? to,
                string? groupBy,
                Guid? customerId,
                Guid? productId,
                string? format,
                string? csv,
                ITenantProfileQuery profiles,
                IClock clock,
                IReportService reports,
                IAuditTrail audit,
                CancellationToken cancellationToken) =>
            {
                var query = SalesQuery(from, to, groupBy, customerId, productId, ReportingLimits.ExportRows, null, await profiles.TodayAsync(clock, cancellationToken));
                if (query.IsFailure)
                {
                    return ReportingProblems.Failure(query.Error!);
                }

                var result = await reports.SalesAsync(query.Value, cancellationToken);
                return result.IsFailure
                    ? ReportingProblems.Failure(result.Error!)
                    : await FileAsync(
                        ReportTables.Sales(result.Value),
                        result.Value.Rows.Count,
                        format,
                        csv,
                        new { report = "sales", from = ReportingWire.Date(query.Value.From), to = ReportingWire.Date(query.Value.To), groupBy = result.Value.Grouping, customerId, productId },
                        audit,
                        cancellationToken);
            })
            .HeavyRead()
            .RequirePermission(ReportingPermissions.SalesReport)
            .RequirePermission(ReportingPermissions.Export)
            .WithSummary("Downloads the sales report as CSV or XLSX");

        group.MapGet("/stock", async (
                string? asOf,
                string? groupBy,
                Guid? warehouseId,
                string? product,
                bool? split,
                bool? reconciliation,
                HttpContext context,
                IAuthorizationService authorization,
                int? limit,
                string? cursor,
                bool? all,
                ITenantProfileQuery profiles,
                IClock clock,
                IReportService reports,
                ICostAccess costs,
                CancellationToken cancellationToken) =>
            {
                var query = StockQuery(asOf, groupBy, warehouseId, product, ReportingWire.Limit(limit, all), cursor, await profiles.TodayAsync(clock, cancellationToken), await costs.CanReadAsync(cancellationToken),
                    await SplitAsync(split, context, authorization));
                if (query.IsFailure)
                {
                    return ReportingProblems.Failure(query.Error!);
                }

                var result = await reports.StockAsync(query.Value with { WithReconciliation = reconciliation ?? true }, cancellationToken);
                return result.IsSuccess ? Results.Ok(ReportingWire.Stock(result.Value)) : ReportingProblems.Failure(result.Error!);
            })
            .HeavyRead()
            .RequirePermission(ReportingPermissions.StockReport)
            .WithSummary("Stock on hand at a date, with its reconciliation to the ledger")
            .WithDescription("With `split=true` and inventory.read, a row of which some is of a series or not New also has `parts` (characteristic, state, canBeSold and quantity, adding up to the row) and `sellableQuantity`, the quantity in states that may be sold, reservations not taken off. Totals are unchanged. With `reconciliation=false` the comparison with the ledger is left out (null) and the rows come sooner; ask `/stock/reconciliation` for it. With `all=true` one answer holds every row, up to the row cap of an export, and `limit` is ignored.");

        group.MapGet("/stock/reconciliation", async (
                string? asOf,
                ITenantProfileQuery profiles,
                IClock clock,
                IReportService reports,
                ICostAccess costs,
                CancellationToken cancellationToken) =>
            {
                var date = ReportingWire.AsOf(asOf, await profiles.TodayAsync(clock, cancellationToken));
                if (date.IsFailure)
                {
                    return ReportingProblems.Failure(date.Error!);
                }

                var result = await reports.StockReconciliationAsync(date.Value, await costs.CanReadAsync(cancellationToken), cancellationToken);
                return result.IsSuccess ? Results.Ok(ReportingWire.StockReconciliation(result.Value)) : ReportingProblems.Failure(result.Error!);
            })
            .HeavyRead()
            .RequirePermission(ReportingPermissions.StockReport)
            .WithSummary("The comparison of the stock value with the ledger at a date, as the stock report gives it")
            .WithDescription("The whole company's, whatever the report is filtered by. `reconciliation` is null without inventory.cost.read.");

        group.MapGet("/stock/export", async (
                string? asOf,
                string? groupBy,
                Guid? warehouseId,
                string? product,
                bool? split,
                HttpContext context,
                IAuthorizationService authorization,
                string? format,
                string? csv,
                ITenantProfileQuery profiles,
                IClock clock,
                IReportService reports,
                ICostAccess costs,
                IAuditTrail audit,
                CancellationToken cancellationToken) =>
            {
                var query = StockQuery(asOf, groupBy, warehouseId, product, ReportingLimits.ExportRows, null, await profiles.TodayAsync(clock, cancellationToken), await costs.CanReadAsync(cancellationToken),
                    await SplitAsync(split, context, authorization));
                if (query.IsFailure)
                {
                    return ReportingProblems.Failure(query.Error!);
                }

                // The file has no line for the comparison with the ledger, so it is not worked out.
                var result = await reports.StockAsync(query.Value with { WithReconciliation = false }, cancellationToken);
                return result.IsFailure
                    ? ReportingProblems.Failure(result.Error!)
                    : await FileAsync(
                        ReportTables.Stock(result.Value),
                        result.Value.Rows.Count,
                        format,
                        csv,
                        new
                        {
                            report = "stock",
                            asOf = ReportingWire.Date(query.Value.AsOf),
                            groupBy,
                            warehouseId = query.Value.WarehouseId,
                            product = query.Value.ProductContains,
                            split = query.Value.WithParts,
                        },
                        audit,
                        cancellationToken);
            })
            .HeavyRead()
            .RequirePermission(ReportingPermissions.StockReport)
            .RequirePermission(ReportingPermissions.Export)
            .WithSummary("Downloads the stock report as CSV or XLSX")
            .WithDescription("With `split=true` and inventory.read, each row that has a split by series or state is followed by one line per part, its quantity under `Of which`.");

        group.MapGet("/receivables", async (
                string? asOf,
                Guid? customerId,
                int? limit,
                string? cursor,
                ITenantProfileQuery profiles,
                IClock clock,
                IReportService reports,
                CancellationToken cancellationToken) =>
            {
                var query = ReceivablesQuery(asOf, customerId, ReportingWire.Limit(limit), cursor, await profiles.TodayAsync(clock, cancellationToken));
                if (query.IsFailure)
                {
                    return ReportingProblems.Failure(query.Error!);
                }

                var result = await reports.ReceivablesAsync(query.Value, cancellationToken);
                return result.IsSuccess ? Results.Ok(ReportingWire.Receivables(result.Value)) : ReportingProblems.Failure(result.Error!);
            })
            .HeavyRead()
            .RequirePermission(ReportingPermissions.ReceivablesReport)
            .WithSummary("Open receivables aged by due date, with their reconciliation to the ledger");

        group.MapGet("/receivables/export", async (
                string? asOf,
                Guid? customerId,
                string? format,
                string? csv,
                ITenantProfileQuery profiles,
                IClock clock,
                IReportService reports,
                IAuditTrail audit,
                CancellationToken cancellationToken) =>
            {
                var query = ReceivablesQuery(asOf, customerId, ReportingLimits.ExportRows, null, await profiles.TodayAsync(clock, cancellationToken));
                if (query.IsFailure)
                {
                    return ReportingProblems.Failure(query.Error!);
                }

                var result = await reports.ReceivablesAsync(query.Value, cancellationToken);
                return result.IsFailure
                    ? ReportingProblems.Failure(result.Error!)
                    : await FileAsync(
                        ReportTables.Receivables(result.Value),
                        result.Value.Rows.Count,
                        format,
                        csv,
                        new { report = "receivables", asOf = ReportingWire.Date(query.Value.AsOf), customerId },
                        audit,
                        cancellationToken);
            })
            .HeavyRead()
            .RequirePermission(ReportingPermissions.ReceivablesReport)
            .RequirePermission(ReportingPermissions.Export)
            .WithSummary("Downloads the receivables report as CSV or XLSX");

        group.MapGet("/month-end", async (
                string? month,
                HttpContext context,
                IAuthorizationService authorization,
                ICostAccess costs,
                ITenantProfileQuery profiles,
                IClock clock,
                IReportService reports,
                CancellationToken cancellationToken) =>
            {
                if (CalendarMonth.Read(month, await profiles.TodayAsync(clock, cancellationToken)) is not { } asked)
                {
                    return ReportingProblems.Failure(new Error("reporting.request_invalid", CalendarMonth.Expected));
                }

                var query = new MonthEndQuery(
                    asked,
                    IncludeStockValue: await authorization.HasPermissionAsync(context.User, ReportingPermissions.StockReport)
                        && await costs.CanReadAsync(cancellationToken),
                    IncludeReceivables: await authorization.HasPermissionAsync(context.User, ReportingPermissions.ReceivablesReport),
                    IncludeSales: await authorization.HasPermissionAsync(context.User, ReportingPermissions.SalesReport));
                var result = await reports.MonthEndAsync(query, cancellationToken);
                return result.IsSuccess ? Results.Ok(ReportingWire.MonthEnd(result.Value)) : ReportingProblems.Failure(result.Error!);
            })
            .HeavyRead()
            .RequirePermission(LedgerPermissions.Read)
            .WithSummary("Compares the month's stock value, receivables, sales and VAT with the journal")
            .WithDescription("`month` is yyyy-MM; without it the company's current month. `checks` holds numbers 1 (`stockValue`), 2 (`receivables`), both at the end of the last day, 3 (`salesNet`) and 4 (`salesVat`), both of the month; `GET /api/payments/month-end` has 5 to 7. `documents` counts every posted document, `journal` is the account, `difference` is `documents` - `journal`; a document that is not in the journal yet shows there. The four fields are null where the caller lacks the report's permission: `reporting.stock` with `inventory.cost.read` for 1, `reporting.receivables` for 2, `reporting.sales` for 3 and 4.");

        group.MapGet("/dashboard", async (
                string? asOf,
                HttpContext context,
                IAuthorizationService authorization,
                ITenantProfileQuery profiles,
                IClock clock,
                ISharedDashboard dashboard,
                ITenantContext tenant,
                ICostAccess costs,
                CancellationToken cancellationToken) =>
            {
                var company = tenant.Current ?? throw new InvalidOperationException("The dashboard is read inside a company.");
                var today = await profiles.TodayAsync(clock, cancellationToken);
                var date = ReportingWire.AsOf(asOf, today);
                if (date.IsFailure)
                {
                    return ReportingProblems.Failure(date.Error!);
                }

                // A tile the caller may not read is absent, not empty: the dashboard never shows a figure its reader could not open
                // the report for. Readers with an equal query share one answer, so nothing else of the caller may change a figure.
                var query = new DashboardQuery(
                    date.Value,
                    await authorization.HasPermissionAsync(context.User, ReportingPermissions.SalesReport),
                    await authorization.HasPermissionAsync(context.User, ReportingPermissions.ReceivablesReport),
                    await authorization.HasPermissionAsync(context.User, ReportingPermissions.StockReport),
                    await costs.CanReadAsync(cancellationToken),
                    await authorization.HasPermissionAsync(context.User, PaymentsPermissions.Read),
                    IncludeDay: date.Value == today);
                try
                {
                    var result = await dashboard.GetAsync(company, query, cancellationToken);
                    if (result.Error?.Code == HeavyReadMiddleware.Busy)
                    {
                        return HeavyReadMiddleware.RefusedAsBusy(context);
                    }

                    return result.IsSuccess ? Results.Ok(ReportingWire.Dashboard(result.Value)) : ReportingProblems.Failure(result.Error!);
                }
                catch (Exception exception) when (HeavyReadMiddleware.OutOfMemory(exception))
                {
                    return HeavyReadMiddleware.RefusedAsTooLarge(context, exception);
                }
            })
            .RequirePermission(ReportingPermissions.Dashboard)
            .WithSummary("The home dashboard: sales, receivables and stock, as far as the caller may read them");

        // The start page asks for this each time it is shown: one day, read outside the line the whole dashboard waits in.
        group.MapGet("/dashboard/day", async (
                ITenantProfileQuery profiles,
                IClock clock,
                IReportService reports,
                CancellationToken cancellationToken) =>
            {
                var result = await reports.ShopsDayAsync(await profiles.TodayAsync(clock, cancellationToken), cancellationToken);
                return result.IsSuccess ? Results.Ok(ReportingWire.ShopsDay(result.Value)) : ReportingProblems.Failure(result.Error!);
            })
            .RequirePermission(ReportingPermissions.SalesReport)
            .RequirePermission(PaymentsPermissions.Read)
            .WithSummary("Today by shop: the sales with VAT and the money received, as on the home dashboard");

        return group;
    }

    private static Result<SalesReportQuery> SalesQuery(
        string? from,
        string? to,
        string? groupBy,
        Guid? customerId,
        Guid? productId,
        int limit,
        string? cursor,
        DateOnly today)
    {
        var grouping = ReportingWire.Grouping(groupBy);
        if (grouping.IsFailure)
        {
            return Result.Failure<SalesReportQuery>(grouping.Error!);
        }

        var range = ReportingWire.Range(from, to, today);
        return range.IsFailure
            ? Result.Failure<SalesReportQuery>(range.Error!)
            : Result.Success(new SalesReportQuery(range.Value.From, range.Value.To, grouping.Value, customerId, productId, limit, cursor));
    }

    private static Result<StockReportQuery> StockQuery(
        string? asOf,
        string? groupBy,
        Guid? warehouseId,
        string? product,
        int limit,
        string? cursor,
        DateOnly today,
        bool withCost,
        bool withParts)
    {
        var grouping = ReportingWire.StockGrouping(groupBy);
        if (grouping.IsFailure)
        {
            return Result.Failure<StockReportQuery>(grouping.Error!);
        }

        var date = ReportingWire.AsOf(asOf, today);
        return date.IsFailure
            ? Result.Failure<StockReportQuery>(date.Error!)
            : Result.Success(new StockReportQuery(
                date.Value,
                limit,
                cursor,
                grouping.Value,
                warehouseId,
                string.IsNullOrWhiteSpace(product) ? null : product.Trim(),
                // Reservations are today's state only: a past date shows neither Reserved nor Free.
                WithReserved: date.Value >= today,
                WithCost: withCost,
                WithParts: withParts));
    }

    // The split by series and state is stock detail: asked for, and only for a caller who may read stock, silently left out otherwise.
    private static async Task<bool> SplitAsync(bool? split, HttpContext context, IAuthorizationService authorization) =>
        split == true && await authorization.HasPermissionAsync(context.User, InventoryPermissions.Read);

    private static Result<ReceivablesReportQuery> ReceivablesQuery(string? asOf, Guid? customerId, int limit, string? cursor, DateOnly today)
    {
        var date = ReportingWire.AsOf(asOf, today);
        return date.IsFailure
            ? Result.Failure<ReceivablesReportQuery>(date.Error!)
            : Result.Success(new ReceivablesReportQuery(date.Value, customerId, limit, cursor));
    }

    /// <summary>
    /// Writes the file and the trail row. The report is already materialised, so no database connection is bound while the writer runs or
    /// while a slow client reads the response.
    /// </summary>
    internal static async Task<IResult> FileAsync(
        ExportTable table,
        int rowCount,
        string? format,
        string? csv,
        object filters,
        IAuditTrail audit,
        CancellationToken cancellationToken)
    {
        var written = ExportWriter.Write(table, rowCount, format, csv);
        if (written.IsFailure)
        {
            return ReportingProblems.Failure(written.Error!);
        }

        var file = written.Value;
        await audit.RecordAsync(
            "reporting.export",
            "export",
            JsonSerializer.Serialize(new { format = file.Format, rowCount, filters }),
            cancellationToken);
        return ExportWriter.File(file);
    }
}

/// <summary>Reporting's RFC 7807 mapping: a mixed currency is a conflict, too large an export is 413, a cost without the right 403, an
/// unknown price list 404, the rest is the caller's input.</summary>
internal static class ReportingProblems
{
    public static IResult Failure(Error error)
    {
        var status = error.Code switch
        {
            "reporting.mixed_currency" => StatusCodes.Status409Conflict,
            "reporting.cost_denied" => StatusCodes.Status403Forbidden,
            "reporting.price_list_not_found" => StatusCodes.Status404NotFound,
            "reporting.export_too_large" => StatusCodes.Status413PayloadTooLarge,
            _ => StatusCodes.Status400BadRequest,
        };

        return Results.Problem(
            title: error.Message,
            statusCode: status,
            extensions: new Dictionary<string, object?> { ["code"] = error.Code });
    }
}
