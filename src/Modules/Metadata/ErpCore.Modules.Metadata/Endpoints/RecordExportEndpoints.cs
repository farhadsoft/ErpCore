using System.Globalization;
using System.Security.Claims;
using System.Text.Json;
using System.Text.Json.Nodes;
using ErpCore.Infrastructure.Authorization;
using ErpCore.Infrastructure.Export;
using ErpCore.Infrastructure.HeavyReads;
using ErpCore.Modules.Audit.Contracts;
using ErpCore.Modules.Metadata.Application;
using ErpCore.Modules.Reporting.Contracts;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace ErpCore.Modules.Metadata.Endpoints;

/// <summary>
/// The records of an entity as CSV or XLSX, with the list's filters: one column per field in force, headed by its English
/// label, after the record id. A money field is two columns, the amount and its currency. The caller needs the entity's read permission
/// (as for the list) and <see cref="ReportingPermissions.Export"/>; each download writes one audit row. <c>hideMarked=true</c> leaves out
/// records marked for deletion, as the list does with its box cleared.
/// </summary>
internal static class RecordExportEndpoints
{
    public static RouteGroupBuilder MapRecordExports(this RouteGroupBuilder group)
    {
        group.MapGet("/records/{entity}/export", async (
                string entity,
                string? where,
                string? sort,
                string? q,
                string? format,
                string? csv,
                bool? hideMarked,
                RecordService records,
                IAuthorizationService authorization,
                ClaimsPrincipal user,
                IAuditTrail audit,
                CancellationToken cancellationToken) =>
            {
                var permission = records.PermissionFor(entity, write: false);
                if (!await authorization.HasPermissionAsync(user, permission))
                {
                    return MetadataProblems.Forbidden(permission);
                }

                var fields = await records.FieldsAsync(entity, cancellationToken);
                if (fields.IsFailure)
                {
                    return MetadataProblems.Failure(fields.Error!);
                }

                var list = await records.ListAsync(
                    entity, where, sort, ExportLimits.Rows, cursor: null, cancellationToken, q, maxLimit: ExportLimits.Rows);
                if (list.IsFailure)
                {
                    return MetadataProblems.Failure(list.Error!);
                }

                // The list hides marked records in the browser, so the file leaves them out when asked to as well.
                var items = hideMarked == true
                    ? list.Value.Items.Where(record => !record.MarkedForDeletion).ToList()
                    : list.Value.Items;
                var rowCount = RowCount(items.Count, more: list.Value.NextCursor is not null);
                var names = await records.DisplayNamesAsync(entity, fields.Value.Select(field => field.Name), cancellationToken);
                var table = Table(entity, fields.Value, items, names);
                return await ListExport.FileAsync(
                    $"metadata.records.{entity}", table, rowCount, format, csv, new { filtered = !string.IsNullOrWhiteSpace(where), sort, searched = !string.IsNullOrWhiteSpace(q), hideMarked = hideMarked == true }, audit.RecordAsync, cancellationToken);
            })
            .HeavyRead()
            .RequireAuthorization()
            .RequirePermission(ReportingPermissions.Export)
            .WithSummary("Downloads the records of an entity as CSV or XLSX")
            .WithDescription("Takes the list's `where`, `sort` and `q`, and `format` (csv, xlsx) and `csv=excel-eu`. One column per field in force; a money field is an amount and a currency column. Needs the entity's read permission and reporting.export; 100 000 records or more is 413 reporting.export_too_large.");

        return group;
    }

    /// <summary>
    /// The row count the size check sees. When the read stopped at the limit, the file would be cut short, so the count is the limit
    /// itself and the export is refused, however many marked records were dropped from the page that was read.
    /// </summary>
    internal static int RowCount(int kept, bool more) => more ? ExportLimits.Rows : kept;

    private static ExportTable Table(
        string entity,
        IReadOnlyList<RecordField> fields,
        IReadOnlyList<RecordView> items,
        IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>> names)
    {
        var columns = new List<ExportColumn> { new("Id", ExportCellKind.Text) };
        foreach (var field in fields)
        {
            switch (field.Type)
            {
                case "money":
                    columns.Add(new ExportColumn(field.Label, ExportCellKind.Money));
                    columns.Add(new ExportColumn($"{field.Label} currency", ExportCellKind.Text));
                    break;
                case "number":
                    columns.Add(new ExportColumn(field.Label, ExportCellKind.Quantity));
                    break;
                case "date":
                    columns.Add(new ExportColumn(field.Label, ExportCellKind.Date));
                    break;
                default:
                    columns.Add(new ExportColumn(field.Label, ExportCellKind.Text));
                    break;
            }
        }

        columns.Add(new ExportColumn("Created at", ExportCellKind.Date));
        columns.Add(new ExportColumn("Updated at", ExportCellKind.Date));

        var rows = items.Select(item =>
        {
            var row = new List<ExportCell> { ExportCell.Of(item.Id) };
            foreach (var field in fields)
            {
                var value = item.Data[field.Name];
                if (field.Type == "money")
                {
                    // A record's money amount is at most 2 decimals (DecimalText.TryParseAmount), the money cell's own scale.
                    row.Add(Amount(value?["amount"], money: true, precision: null));
                    row.Add(ExportCell.Of(Text(value?["currency"])));
                    continue;
                }

                if (names.TryGetValue(field.Name, out var named))
                {
                    // An id the module names (a group) is written as that name; one it does not know is left empty.
                    row.Add(ExportCell.Of(Text(value) is { Length: > 0 } stored ? named.GetValueOrDefault(stored, string.Empty) : string.Empty));
                    continue;
                }

                row.Add(field.Type switch
                {
                    "number" => Amount(value, money: false, field.Precision ?? RecordSchemaBuilder.DefaultNumberPrecision),
                    "date" when Text(value) is { Length: > 0 } date
                        && DateOnly.TryParseExact(date, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day)
                        => ExportCell.Date(day),
                    _ => ExportCell.Of(Text(value)),
                });
            }

            row.Add(ExportCell.Instant(item.CreatedAt));
            row.Add(ExportCell.Instant(item.UpdatedAt));
            return (IReadOnlyList<ExportCell>)row;
        });

        return new ExportTable(entity, $"{entity}-records", columns, [.. rows], null);
    }

    /// <summary>
    /// A decimal carried as a string (the API never sends a float), written at the field's precision so nothing it stores is cut;
    /// anything else, or nothing, is an empty text cell.
    /// </summary>
    private static ExportCell Amount(JsonNode? value, bool money, int? precision) =>
        Text(value) is { Length: > 0 } text
            && decimal.TryParse(text, NumberStyles.Number, CultureInfo.InvariantCulture, out var amount)
                ? (money ? ExportCell.Money(amount, precision) : ExportCell.Quantity(amount, precision))
                : ExportCell.Of(Text(value));

    private static string Text(JsonNode? value) => value switch
    {
        null => string.Empty,
        JsonValue scalar when scalar.GetValueKind() == JsonValueKind.String => scalar.GetValue<string>(),
        JsonValue scalar when scalar.GetValueKind() == JsonValueKind.True => "true",
        JsonValue scalar when scalar.GetValueKind() == JsonValueKind.False => "false",
        _ => value.ToJsonString(),
    };
}
