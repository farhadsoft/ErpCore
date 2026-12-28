using System.Runtime.CompilerServices;
using ErpCore.Infrastructure.Authorization;
using ErpCore.Infrastructure.Export;
using ErpCore.Infrastructure.HeavyReads;
using ErpCore.Modules.Audit.Contracts;
using ErpCore.Modules.Reporting.Contracts;
using ErpCore.Modules.Sales.Application;
using ErpCore.Modules.Sales.Contracts;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace ErpCore.Modules.Sales.Endpoints;

/// <summary>
/// The order and invoice journals as CSV or XLSX, with the lists' filters, newest first, one row per document. Each needs
/// <see cref="SalesPermissions.Read"/> and <see cref="ReportingPermissions.Export"/>, and writes one audit row. The amounts are the
/// stored document totals; nothing is recomputed here. The last two columns are the document's comment and the id of the user who
/// created it (the journal's Responsible column); the export names no user, since member emails need their own permission.
/// </summary>
internal static class SalesExportEndpoints
{
    public static RouteGroupBuilder MapSalesExports(this RouteGroupBuilder group)
    {
        group.MapGet("/orders/export", async (
                DateOnly? from,
                DateOnly? to,
                string? q,
                Guid? customerId,
                string? status,
                string? format,
                string? csv,
                ISalesService sales,
                IAuditTrail audit,
                CancellationToken cancellationToken) =>
            {
                var result = await sales.ListOrdersAsync(
                    new OrderFilter(ExportLimits.Rows, null, from, to, q, customerId, status, ExportLimits.Rows),
                    cancellationToken);
                if (result.IsFailure)
                {
                    return SalesProblems.Failure(result.Error!);
                }

                var table = new ExportTable(
                    "Sales orders",
                    "sales-orders",
                    [
                        new ExportColumn("Id", ExportCellKind.Text),
                        new ExportColumn("Order date", ExportCellKind.Date),
                        new ExportColumn("Number", ExportCellKind.Text),
                        new ExportColumn("Customer id", ExportCellKind.Text),
                        new ExportColumn("Customer", ExportCellKind.Text),
                        new ExportColumn("Status", ExportCellKind.Text),
                        new ExportColumn("Invoice id", ExportCellKind.Text),
                        new ExportColumn("Lines", ExportCellKind.Quantity),
                        new ExportColumn("Marked for deletion", ExportCellKind.Text),
                        new ExportColumn("Comment", ExportCellKind.Text),
                        new ExportColumn("Responsible id", ExportCellKind.Text),
                    ],
                    [
                        .. result.Value.Select(order => (IReadOnlyList<ExportCell>)
                        [
                            ExportCell.Of(order.Id),
                            ExportCell.Date(order.OrderDate),
                            ExportCell.Of(order.Number ?? string.Empty),
                            ExportCell.Of(order.CustomerId),
                            ExportCell.Of(order.CustomerName ?? string.Empty),
                            ExportCell.Of(order.Status),
                            ExportCell.Of(order.InvoiceId),
                            ExportCell.Quantity(order.Lines.Count),
                            ExportCell.Of(order.MarkedForDeletion ? "true" : "false"),
                            ExportCell.Of(order.Comment ?? string.Empty),
                            ExportCell.Of(order.CreatedBy),
                        ]),
                    ],
                    null);
                return await ListExport.FileAsync(
                    "sales.orders", table, result.Value.Count, format, csv, new { from, to, searched = !string.IsNullOrWhiteSpace(q), customerId, status }, audit.RecordAsync, cancellationToken);
            })
            .HeavyRead()
            .RequirePermission(SalesPermissions.Read)
            .RequirePermission(ReportingPermissions.Export)
            .ScopeFiltered()
            .WithSummary("Downloads the sales orders as CSV or XLSX, with the list's filters");

        group.MapGet("/invoices/export", async (
                string? kind,
                string? status,
                Guid? customerId,
                DateOnly? from,
                DateOnly? to,
                string? q,
                Guid? warehouseId,
                string? format,
                string? csv,
                ISalesService sales,
                IAuditTrail audit,
                CancellationToken cancellationToken) =>
            {
                var filter = new InvoiceFilter(kind, status, customerId, BatchRows, null, from, to, q, warehouseId, BatchRows);
                // Counted first: a wrong filter or too many rows is refused before a single document is read.
                var count = await sales.CountInvoicesAsync(filter, cancellationToken);
                if (count.IsFailure)
                {
                    return SalesProblems.Failure(count.Error!);
                }

                return await ListExport.RowsAsync(
                    "sales.invoices",
                    "sales-invoices",
                    InvoiceColumns,
                    count.Value,
                    InvoiceRowsAsync(sales, filter, cancellationToken),
                    format,
                    csv,
                    new { kind, status, customerId, from, to, searched = !string.IsNullOrWhiteSpace(q), warehouseId },
                    audit.RecordAsync,
                    cancellationToken);
            })
            .HeavyRead()
            .RequirePermission(SalesPermissions.Read)
            .RequirePermission(ReportingPermissions.Export)
            .ScopeFiltered()
            .WithSummary("Downloads the invoices and credit notes as CSV or XLSX, with the list's filters");

        return group;
    }

    /// <summary>The documents read and written at a time: the memory a download needs does not grow with their number (ERPCO-741).</summary>
    private const int BatchRows = 1_000;

    private static readonly ExportColumn[] InvoiceColumns =
    [
        new ExportColumn("Id", ExportCellKind.Text),
        new ExportColumn("Kind", ExportCellKind.Text),
        new ExportColumn("Credit kind", ExportCellKind.Text),
        new ExportColumn("Status", ExportCellKind.Text),
        new ExportColumn("Number", ExportCellKind.Text),
        new ExportColumn("Issue date", ExportCellKind.Date),
        new ExportColumn("Sale date", ExportCellKind.Date),
        new ExportColumn("Due date", ExportCellKind.Date),
        new ExportColumn("Customer id", ExportCellKind.Text),
        new ExportColumn("Customer", ExportCellKind.Text),
        new ExportColumn("Buyer", ExportCellKind.Text),
        new ExportColumn("Buyer tax id", ExportCellKind.Text),
        new ExportColumn("Warehouse id", ExportCellKind.Text),
        new ExportColumn("Currency", ExportCellKind.Text),
        new ExportColumn("Net", ExportCellKind.Money),
        new ExportColumn("VAT", ExportCellKind.Money),
        new ExportColumn("Gross", ExportCellKind.Money),
        new ExportColumn("Corrects invoice id", ExportCellKind.Text),
        new ExportColumn("Order id", ExportCellKind.Text),
        new ExportColumn("Order number", ExportCellKind.Text),
        new ExportColumn("Posted at", ExportCellKind.Date),
        new ExportColumn("Marked for deletion", ExportCellKind.Text),
        new ExportColumn("Comment", ExportCellKind.Text),
        new ExportColumn("Responsible id", ExportCellKind.Text),
    ];

    /// <summary>The list's own pages, newest first, each starting below the last document of the one before.</summary>
    private static async IAsyncEnumerable<IReadOnlyList<IReadOnlyList<ExportCell>>> InvoiceRowsAsync(
        ISalesService sales,
        InvoiceFilter filter,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var page = filter;
        while (true)
        {
            var result = await sales.ListInvoicesAsync(page, cancellationToken);
            if (result.IsFailure)
            {
                // The count took the same filter, so this is not the user's mistake.
                throw new InvalidOperationException($"The invoice list refused its own filter: {result.Error!.Code}.");
            }

            if (result.Value.Count > 0)
            {
                yield return [.. result.Value.Select(InvoiceRow)];
            }

            if (result.Value.Count < page.Limit)
            {
                yield break;
            }

            page = page with { Cursor = result.Value[^1].Id };
        }
    }

    private static IReadOnlyList<ExportCell> InvoiceRow(InvoiceView invoice) =>
    [
        ExportCell.Of(invoice.Id),
        ExportCell.Of(invoice.Kind),
        ExportCell.Of(invoice.CreditKind ?? string.Empty),
        ExportCell.Of(invoice.Status),
        ExportCell.Of(invoice.Number ?? string.Empty),
        ExportCell.Date(invoice.IssueDate),
        ExportCell.Date(invoice.SaleDate),
        invoice.DueDate is { } due ? ExportCell.Date(due) : ExportCell.Of(string.Empty),
        ExportCell.Of(invoice.CustomerId),
        ExportCell.Of(invoice.CustomerName ?? string.Empty),
        ExportCell.Of(invoice.BuyerName ?? string.Empty),
        ExportCell.Of(invoice.BuyerTaxId ?? string.Empty),
        ExportCell.Of(invoice.WarehouseId),
        ExportCell.Of(invoice.Currency),
        ExportCell.Money(invoice.Net),
        ExportCell.Money(invoice.Vat),
        ExportCell.Money(invoice.Gross),
        ExportCell.Of(invoice.CorrectsInvoiceId),
        ExportCell.Of(invoice.OrderId),
        ExportCell.Of(invoice.OrderNumber ?? string.Empty),
        invoice.PostedAt is { } posted ? ExportCell.Instant(posted) : ExportCell.Of(string.Empty),
        ExportCell.Of(invoice.MarkedForDeletion ? "true" : "false"),
        ExportCell.Of(invoice.Comment ?? string.Empty),
        ExportCell.Of(invoice.CreatedBy),
    ];
}
