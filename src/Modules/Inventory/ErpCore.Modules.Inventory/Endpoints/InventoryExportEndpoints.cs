using ErpCore.Infrastructure.Authorization;
using ErpCore.Infrastructure.Export;
using ErpCore.Infrastructure.HeavyReads;
using ErpCore.Modules.Audit.Contracts;
using ErpCore.Modules.Catalog.Contracts;
using ErpCore.Modules.Inventory.Application;
using ErpCore.Modules.Inventory.Contracts;
using ErpCore.Modules.Reporting.Contracts;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace ErpCore.Modules.Inventory.Endpoints;

/// <summary>
/// The inventory lists as CSV or XLSX: warehouses, stock movements and stock counts, with the list's own filters. Each needs
/// <see cref="InventoryPermissions.Read"/> and <see cref="ReportingPermissions.Export"/>, and writes one audit row. A balance is one
/// product in one warehouse, so it has no export; the stock report's export lists every balance.
/// </summary>
internal static class InventoryExportEndpoints
{
    public static RouteGroupBuilder MapInventoryExports(this RouteGroupBuilder group)
    {
        group.MapGet("/warehouses/export", async (
                string? format,
                string? csv,
                IInventoryService inventory,
                IAuditTrail audit,
                CancellationToken cancellationToken) =>
            {
                var result = await inventory.ListWarehousesAsync(cancellationToken);
                if (result.IsFailure)
                {
                    return InventoryProblems.Failure(result.Error!);
                }

                var table = new ExportTable(
                    "Warehouses",
                    "warehouses",
                    [
                        new ExportColumn("Id", ExportCellKind.Text),
                        new ExportColumn("Code", ExportCellKind.Text),
                        new ExportColumn("Name", ExportCellKind.Text),
                        new ExportColumn("Active", ExportCellKind.Text),
                        new ExportColumn("Kind", ExportCellKind.Text),
                    ],
                    [
                        .. result.Value.Select(warehouse => (IReadOnlyList<ExportCell>)
                        [
                            ExportCell.Of(warehouse.Id),
                            ExportCell.Of(warehouse.Code),
                            ExportCell.Of(warehouse.Name),
                            ExportCell.Of(warehouse.IsActive ? "true" : "false"),
                            ExportCell.Of(warehouse.Kind),
                        ]),
                    ],
                    null);
                return await ListExport.FileAsync(
                    "inventory.warehouses", table, result.Value.Count, format, csv, new { }, audit.RecordAsync, cancellationToken);
            })
            .HeavyRead()
            .RequirePermission(InventoryPermissions.Read)
            .ScopeOpen("warehouse names are needed as a transfer destination")
            .RequirePermission(ReportingPermissions.Export)
            .WithSummary("Downloads the warehouse list as CSV or XLSX");

        group.MapGet("/movements/export", async (
                Guid? productId,
                Guid? warehouseId,
                DateOnly? from,
                DateOnly? to,
                string? sourceType,
                Guid? sourceId,
                string? format,
                string? csv,
                IInventoryService inventory,
                ICostAccess costs,
                IAuditTrail audit,
                CancellationToken cancellationToken) =>
            {
                var sourceKey = InventoryEndpoints.SourceKey(sourceType, sourceId);
                if (sourceKey.IsFailure)
                {
                    return InventoryProblems.Failure(sourceKey.Error!);
                }

                var result = await inventory.ListMovementsAsync(
                    new MovementFilter(productId, warehouseId, ExportLimits.Rows, null, from, to, sourceKey.Value, ExportLimits.Rows),
                    cancellationToken);
                if (result.IsFailure)
                {
                    return InventoryProblems.Failure(result.Error!);
                }

                var movements = result.Value.Items;
                var seesCost = await costs.CanReadAsync(cancellationToken);
                var table = new ExportTable(
                    "Stock movements",
                    "stock-movements",
                    [
                        new ExportColumn("Occurred at", ExportCellKind.Date),
                        new ExportColumn("Date", ExportCellKind.Date),
                        new ExportColumn("Kind", ExportCellKind.Text),
                        new ExportColumn("Document id", ExportCellKind.Text),
                        new ExportColumn("Line", ExportCellKind.Text),
                        new ExportColumn("Warehouse id", ExportCellKind.Text),
                        new ExportColumn("Warehouse", ExportCellKind.Text),
                        new ExportColumn("Product id", ExportCellKind.Text),
                        new ExportColumn("Quantity", ExportCellKind.Quantity),
                        .. seesCost
                            ? (ExportColumn[])
                            [
                                new("Unit cost", ExportCellKind.Quantity),
                                new("Total cost", ExportCellKind.Money),
                                new("Currency", ExportCellKind.Text),
                            ]
                            : [],
                    ],
                    [
                        .. movements.Select(movement => (IReadOnlyList<ExportCell>)
                        [
                            ExportCell.Instant(movement.OccurredAt),
                            ExportCell.Date(movement.DocumentDate!.Value),
                            ExportCell.Of(movement.Kind),
                            ExportCell.Of(movement.DocumentId),
                            ExportCell.Of(movement.LineNo.ToString(System.Globalization.CultureInfo.InvariantCulture)),
                            ExportCell.Of(movement.WarehouseId),
                            ExportCell.Of(result.Value.WarehouseNames?.GetValueOrDefault(movement.WarehouseId) ?? string.Empty),
                            ExportCell.Of(movement.ProductId),
                            ExportCell.Quantity(movement.Quantity),
                            .. seesCost
                                ? (ExportCell[])
                                [
                                    ExportCell.Quantity(movement.UnitCost),
                                    ExportCell.Money(movement.TotalCost.Amount),
                                    ExportCell.Of(movement.TotalCost.Currency.Code),
                                ]
                                : [],
                        ]),
                    ],
                    null);

                // The list read one row past the cap when there are more: a next page means the file would be cut short.
                var rowCount = movements.Count + (result.Value.NextCursor is null ? 0 : 1);
                return await ListExport.FileAsync(
                    "inventory.movements",
                    table,
                    rowCount,
                    format,
                    csv,
                    new { productId, warehouseId, from, to, sourceType, sourceId },
                    audit.RecordAsync,
                    cancellationToken);
            })
            .HeavyRead()
            .RequirePermission(InventoryPermissions.Read)
            .ScopeFiltered()
            .RequirePermission(ReportingPermissions.Export)
            .WithSummary("Downloads the stock movements, newest first, as CSV or XLSX")
            .WithDescription("The movement list's filters (productId, warehouseId, from, to, sourceType with sourceId), without paging: "
                + "100 000 movements or more is 413 reporting.export_too_large. The cost columns are left out without inventory.cost.read.");

        group.MapGet("/counts/export", async (
                string? status,
                Guid? warehouseId,
                DateOnly? from,
                DateOnly? to,
                string? format,
                string? csv,
                IInventoryService inventory,
                IAuditTrail audit,
                CancellationToken cancellationToken) =>
            {
                var result = await inventory.ListCountsAsync(
                    new CountFilter(status, warehouseId, from, to, ExportLimits.Rows),
                    cancellationToken);
                if (result.IsFailure)
                {
                    return InventoryProblems.Failure(result.Error!);
                }

                var table = new ExportTable(
                    "Stock counts",
                    "stock-counts",
                    [
                        new ExportColumn("Id", ExportCellKind.Text),
                        new ExportColumn("Warehouse id", ExportCellKind.Text),
                        new ExportColumn("Status", ExportCellKind.Text),
                        new ExportColumn("Document id", ExportCellKind.Text),
                        new ExportColumn("Created at", ExportCellKind.Date),
                        new ExportColumn("Posted at", ExportCellKind.Date),
                        new ExportColumn("Lines", ExportCellKind.Text),
                    ],
                    [
                        .. result.Value.Items.Select(count => (IReadOnlyList<ExportCell>)
                        [
                            ExportCell.Of(count.Id),
                            ExportCell.Of(count.WarehouseId),
                            ExportCell.Of(count.Status),
                            ExportCell.Of(count.DocumentId),
                            ExportCell.Instant(count.CreatedAt),
                            count.PostedAt is { } posted ? ExportCell.Instant(posted) : ExportCell.Of(string.Empty),
                            ExportCell.Of(count.LineCount.ToString(System.Globalization.CultureInfo.InvariantCulture)),
                        ]),
                    ],
                    null);
                return await ListExport.FileAsync(
                    "inventory.counts",
                    table,
                    result.Value.Items.Count,
                    format,
                    csv,
                    new { status, warehouseId, from, to },
                    audit.RecordAsync,
                    cancellationToken);
            })
            .HeavyRead()
            .RequirePermission(InventoryPermissions.Read)
            .ScopeFiltered()
            .RequirePermission(ReportingPermissions.Export)
            .WithSummary("Downloads the stock counts, newest first, as CSV or XLSX")
            .WithDescription("The count list's filters: status (draft or posted), warehouseId, and from/to (inclusive): the document date of a posted count, or the company's day the count was started when it has no document date.");

        group.MapGet("/transfer-differences/export", async (
                DateOnly? from,
                DateOnly? to,
                Guid? fromWarehouseId,
                Guid? toWarehouseId,
                Guid? productId,
                string? reason,
                string? format,
                string? csv,
                IStockDocumentService documents,
                IInventoryService inventory,
                IProductQuery products,
                ICostAccess costs,
                IAuditTrail audit,
                CancellationToken cancellationToken) =>
            {
                var result = await documents.ListDifferencesAsync(
                    new TransferDifferenceFilter(from, to, fromWarehouseId, toWarehouseId, productId, reason, All: true),
                    cancellationToken);
                if (result.IsFailure)
                {
                    return InventoryProblems.Failure(result.Error!);
                }

                var warehouses = await inventory.ListWarehousesAsync(cancellationToken);
                if (warehouses.IsFailure)
                {
                    return InventoryProblems.Failure(warehouses.Error!);
                }

                var list = result.Value;
                var table = TransferDifferenceTable.Of(
                    list,
                    warehouses.Value.ToDictionary(warehouse => warehouse.Id, warehouse => warehouse.Name),
                    await products.GetLabelsAsync(
                        [.. list.Items.Select(row => row.Difference.ProductId).Distinct()], cancellationToken),
                    await costs.CanReadAsync(cancellationToken));
                return await ListExport.FileAsync(
                    "inventory.transfer_differences",
                    table,
                    list.Count,
                    format,
                    csv,
                    new { from, to, fromWarehouseId, toWarehouseId, productId, reason },
                    audit.RecordAsync,
                    cancellationToken);
            })
            .HeavyRead()
            .RequirePermission(InventoryPermissions.Read)
            .ScopeFiltered()
            .RequirePermission(ReportingPermissions.Export)
            .WithSummary("Downloads the differences and losses of transfers, newest first, as CSV or XLSX")
            .WithDescription("The report's filters, without paging: more than 100 000 rows is 413 reporting.export_too_large. The "
                + "cost columns are left out without inventory.cost.read.");

        return group;
    }
}
