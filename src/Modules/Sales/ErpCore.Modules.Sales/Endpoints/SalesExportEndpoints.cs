using System.Globalization;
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
                // One document more than a download holds, so that one added after the count is refused and never dropped from the file.
                const int read = InvoiceDownloadLimit + 1;
                var filter = new InvoiceFilter(kind, status, customerId, read, null, from, to, q, warehouseId, read);
                // Counted first: a download over the limit is refused before a single document is read.
                var count = await sales.CountInvoicesAsync(filter, cancellationToken);
                if (count.IsFailure)
                {
                    return SalesProblems.Failure(count.Error!);
                }

                if (count.Value > InvoiceDownloadLimit)
                {
                    return TooManyInvoices(count.Value);
                }

                var result = await sales.ListInvoicesAsync(filter, cancellationToken);
                if (result.IsFailure)
                {
                    return SalesProblems.Failure(result.Error!);
                }

                if (result.Value.Count > InvoiceDownloadLimit)
                {
                    return TooManyInvoices(result.Value.Count);
                }

                var table = new ExportTable(
                    "Sales invoices",
                    "sales-invoices",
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
                    ],
                    [
                        .. result.Value.Select(invoice => (IReadOnlyList<ExportCell>)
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
                        ]),
                    ],
                    null);
                return await ListExport.FileAsync(
                    "sales.invoices",
                    table,
                    result.Value.Count,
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
            .WithSummary("Downloads the invoices and credit notes as CSV or XLSX, with the list's filters")
            .WithDescription("One download holds at most 20 000 documents. More is refused (`413` `sales.invoice_export_too_large`, with `count` and `limit`): choose a shorter period.");

        return group;
    }

    /// <summary>
    /// The most documents one download holds. The file is built in memory, and above this it no longer fits the program's limit
    /// (ERPCO-738); ERPCO-741 writes it row by row and lifts it.
    /// </summary>
    internal const int InvoiceDownloadLimit = 20_000;

    private static IResult TooManyInvoices(int count) =>
        Results.Problem(
            title: string.Create(
                CultureInfo.InvariantCulture,
                $"{count} invoices were found, and one download holds at most {InvoiceDownloadLimit}. Choose a shorter period."),
            statusCode: StatusCodes.Status413PayloadTooLarge,
            extensions: new Dictionary<string, object?>
            {
                ["code"] = "sales.invoice_export_too_large",
                ["count"] = count,
                ["limit"] = InvoiceDownloadLimit,
            });
}
