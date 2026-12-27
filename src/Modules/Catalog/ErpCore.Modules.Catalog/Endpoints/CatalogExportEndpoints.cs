using System.Globalization;
using ErpCore.Infrastructure.Authorization;
using ErpCore.Infrastructure.Export;
using ErpCore.Infrastructure.HeavyReads;
using ErpCore.Modules.Audit.Contracts;
using ErpCore.Modules.Catalog.Application;
using ErpCore.Modules.Catalog.Contracts;
using ErpCore.Modules.Identity.Contracts;
using ErpCore.Modules.Reporting.Contracts;
using ErpCore.SharedKernel;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace ErpCore.Modules.Catalog.Endpoints;

/// <summary>
/// The catalog lists as CSV or XLSX: price lists, and the VAT rates valid today as the rate list shows them. Each needs
/// <see cref="CatalogPermissions.Read"/> and <see cref="ReportingPermissions.Export"/>, and writes one audit row. Products are records:
/// their export is the record list's, <c>/api/metadata/records/product/export</c>.
/// </summary>
internal static class CatalogExportEndpoints
{
    public static RouteGroupBuilder MapCatalogExports(this RouteGroupBuilder group)
    {
        group.MapGet("/price-lists/export", async (
                string? format,
                string? csv,
                ICatalogService catalog,
                IAuditTrail audit,
                CancellationToken cancellationToken) =>
            {
                var result = await catalog.ListPriceListsAsync(cancellationToken);
                if (result.IsFailure)
                {
                    return CatalogProblems.Failure(result.Error!);
                }

                var table = new ExportTable(
                    "Price lists",
                    "price-lists",
                    [
                        new ExportColumn("Id", ExportCellKind.Text),
                        new ExportColumn("Name", ExportCellKind.Text),
                        new ExportColumn("Default", ExportCellKind.Text),
                        new ExportColumn("Currency", ExportCellKind.Text),
                    ],
                    [
                        .. result.Value.Select(list => (IReadOnlyList<ExportCell>)
                        [
                            ExportCell.Of(list.Id),
                            ExportCell.Of(list.Name),
                            ExportCell.Of(list.IsDefault ? "true" : "false"),
                            ExportCell.Of(list.Currency),
                        ]),
                    ],
                    null);
                return await ListExport.FileAsync(
                    "catalog.price_lists", table, result.Value.Count, format, csv, new { }, audit.RecordAsync, cancellationToken);
            })
            .HeavyRead()
            .RequirePermission(CatalogPermissions.Read)
            .RequirePermission(ReportingPermissions.Export)
            .WithSummary("Downloads the price lists as CSV or XLSX");

        group.MapGet("/vat-rates/export", async (
                string? format,
                string? csv,
                IVatPolicyQuery vat,
                ITenantProfileQuery profiles,
                IClock clock,
                IAuditTrail audit,
                CancellationToken cancellationToken) =>
            {
                var today = await profiles.TodayAsync(clock, cancellationToken);
                var rates = (await vat.GetAsync(today, cancellationToken))?.Rates ?? [];
                var table = new ExportTable(
                    "VAT rates",
                    $"vat-rates-{today:yyyy-MM-dd}",
                    [
                        new ExportColumn("Code", ExportCellKind.Text),
                        new ExportColumn("Percent", ExportCellKind.Text),
                        new ExportColumn("Category", ExportCellKind.Text),
                        new ExportColumn("Label", ExportCellKind.Text),
                        new ExportColumn("Valid from", ExportCellKind.Date),
                        new ExportColumn("Valid to", ExportCellKind.Date),
                        new ExportColumn("Offered", ExportCellKind.Text),
                        new ExportColumn("Default", ExportCellKind.Text),
                    ],
                    [
                        .. rates.Select(rate => (IReadOnlyList<ExportCell>)
                        [
                            ExportCell.Of(rate.Code),
                            ExportCell.Of(rate.Percent.ToString(CultureInfo.InvariantCulture)),
                            ExportCell.Of(rate.Category.ToString()),
                            ExportCell.Of(rate.Label ?? string.Empty),
                            ExportCell.Date(rate.ValidFrom),
                            rate.ValidTo is { } validTo ? ExportCell.Date(validTo) : ExportCell.Of(string.Empty),
                            ExportCell.Of(rate.IsEnabled ? "true" : "false"),
                            ExportCell.Of(rate.IsDefault ? "true" : "false"),
                        ]),
                    ],
                    null);
                return await ListExport.FileAsync(
                    "catalog.vat_rates", table, rates.Count, format, csv, new { asOf = today }, audit.RecordAsync, cancellationToken);
            })
            .HeavyRead()
            .RequirePermission(CatalogPermissions.Read)
            .RequirePermission(ReportingPermissions.Export)
            .WithSummary("Downloads the VAT rates valid today, with whether the company offers each, as CSV or XLSX");

        return group;
    }
}
