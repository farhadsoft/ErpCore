using System.Text.Json.Serialization;
using ErpCore.Modules.Inventory.Application.OpeningFile;
using ErpCore.SharedKernel;

namespace ErpCore.Modules.Inventory.Endpoints;

/// <summary>
/// An opening stock file on the wire, by the rules of <see cref="InventoryWire"/>: figures are decimal strings, and without
/// <c>seesCost</c> every cost is left out, the ones the file itself holds included.
/// </summary>
internal static class OpeningStockImportWire
{
    public static OpeningPreviewResponse Preview(OpeningFilePreview preview, bool seesCost) =>
        new(
            preview.AsOf,
            preview.Currency.Code,
            preview.Counts,
            [.. preview.Rows
                .Where(row => row.Outcome is OpeningOutcomes.New or OpeningOutcomes.Existing)
                .GroupBy(row => row.Row.Pair.Warehouse)
                .Select(rows => Warehouse([.. rows], seesCost))],
            [.. preview.Rows.Select(row => Row(row, seesCost))]);

    public static OpeningLoadResponse Load(OpeningFileLoad load, bool seesCost) =>
        new(
            load.AsOf,
            load.Currency.Code,
            load.Counts,
            [.. load.Documents.Select(document => new OpeningDocumentResponse(
                document.Id,
                document.Number,
                document.WarehouseId,
                document.WarehouseCode,
                document.LineCount,
                Total(document.TotalCost, seesCost)))],
            Total(load.Documents.Sum(document => document.TotalCost), seesCost));

    private static OpeningWarehouseResponse Warehouse(IReadOnlyList<OpeningCheckedRow> rows, bool seesCost)
    {
        var warehouse = rows[0].Row.Warehouse!;
        var added = rows.Where(row => row.Outcome == OpeningOutcomes.New).ToList();
        var loaded = rows.Where(row => row.Outcome == OpeningOutcomes.Existing).ToList();
        return new(
            warehouse.Id,
            warehouse.Code,
            warehouse.Name,
            added.Count,
            Total(added.Sum(row => row.Row.TotalCost), seesCost),
            loaded.Count,
            Total(loaded.Sum(row => row.Row.TotalCost), seesCost));
    }

    private static OpeningRowResponse Row(OpeningCheckedRow checkedRow, bool seesCost)
    {
        var row = checkedRow.Row;

        // A row with an unreadable or oversized figure has nothing to show for it; the other bad rows show what was read.
        var isReadable = row.Errors.Count == 0;
        return new(
            row.Number,
            checkedRow.Outcome,
            row.WarehouseCode,
            row.ProductCode,
            row.Product?.Name,
            isReadable ? DecimalText.Format(row.Quantity) : null,
            isReadable && seesCost ? DecimalText.Format(row.UnitCost) : null,
            isReadable ? Total(row.TotalCost, seesCost) : null,
            row.IsRounded,
            checkedRow.Existing?.DocumentId,
            checkedRow.Existing?.Number,
            checkedRow.Errors);
    }

    private static string? Total(decimal amount, bool seesCost) => seesCost ? DecimalText.Amount(amount) : null;
}

/// <summary>The check of a file. <c>Warehouses</c> is what the owner compares with the old system.</summary>
internal sealed record OpeningPreviewResponse(
    DateOnly AsOf,
    string Currency,
    OpeningFileCounts Counts,
    IReadOnlyList<OpeningWarehouseResponse> Warehouses,
    IReadOnlyList<OpeningRowResponse> Rows);

/// <summary>One warehouse of the file: the lines a load would add, and the ones that are loaded already.</summary>
internal sealed record OpeningWarehouseResponse(
    Guid Id,
    string Code,
    string Name,
    int LineCount,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? TotalCost,
    int ExistingLineCount,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? ExistingTotalCost);

/// <summary>One row of the file. The document is the one that holds the row already.</summary>
internal sealed record OpeningRowResponse(
    int Row,
    string Outcome,
    string? WarehouseCode,
    string? ProductCode,
    string? ProductName,
    string? Quantity,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? UnitCost,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? TotalCost,
    bool Rounded,
    Guid? DocumentId,
    string? DocumentNumber,
    IReadOnlyList<OpeningRowError> Errors);

internal sealed record OpeningLoadResponse(
    DateOnly AsOf,
    string Currency,
    OpeningFileCounts Counts,
    IReadOnlyList<OpeningDocumentResponse> Documents,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? TotalCost);

internal sealed record OpeningDocumentResponse(
    Guid Id,
    string Number,
    Guid WarehouseId,
    string WarehouseCode,
    int LineCount,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? TotalCost);
