using System.Text.Json.Serialization;
using ErpCore.Infrastructure.Import;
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
                .Where(row => row.Outcome is not (OpeningOutcomes.Invalid or OpeningOutcomes.Empty))
                .GroupBy(row => row.Row.Pair.Warehouse)
                .Select(rows => Warehouse([.. rows], seesCost))],
            [.. preview.Rows.Select(row => Row(row, seesCost))],
            [.. preview.NotInFile.Select(product => new OpeningNotInFileResponse(
                product.WarehouseCode, product.ProductCode, product.ProductName, DecimalText.Format(product.Quantity),
                product.Characteristic))],
            preview.NotInFileCount,
            preview.HeaderRow,
            preview.Totals,
            preview.Remembered);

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
            Total(added.Sum(row => row.AddedCost), seesCost),
            loaded.Count,
            Total(loaded.Sum(row => row.Row.TotalCost), seesCost),
            DecimalText.Format(rows.Sum(row => row.Row.Quantity)),
            DecimalText.Format(rows.Sum(row => row.Book.Quantity)),
            DecimalText.Format(rows.Sum(row => row.Added)),
            DecimalText.Format(rows.Sum(row => row.Book.MovedSince)));
    }

    private static OpeningRowResponse Row(OpeningCheckedRow checkedRow, bool seesCost)
    {
        var row = checkedRow.Row;

        // A row with an unreadable or oversized figure has nothing to show for it; the other bad rows show what was read.
        var isReadable = row.Errors.Count == 0;
        var isChecked = checkedRow.Outcome != OpeningOutcomes.Invalid;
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
            seesCost ? checkedRow.Errors : [.. checkedRow.Errors.Select(error => error.WithoutCost())],
            isChecked ? DecimalText.Format(checkedRow.Book.Quantity) : null,
            isChecked ? DecimalText.Format(checkedRow.Added) : null,
            isChecked ? DecimalText.Format(checkedRow.Book.MovedSince) : null,
            seesCost && checkedRow.CostDiffers ? true : null,
            checkedRow.PriorOpening is { } prior ? new OpeningPriorResponse(prior.Date, prior.DocumentId, prior.Number) : null,
            row.CharacteristicText,
            checkedRow.CreatesCharacteristic ? true : null);
    }

    private static string? Total(decimal amount, bool seesCost) => seesCost ? DecimalText.Amount(amount) : null;
}

/// <summary>
/// The check of a file. <c>Warehouses</c> is what the owner compares with the old system; <c>NotInFile</c> is what the book holds there
/// and the file does not name. <c>HeaderRow</c> is the row of the column names, and <c>Totals</c> the total rows that are not loaded.
/// <c>Remembered</c> says that a column was read as the company chose it for an earlier file.
/// </summary>
internal sealed record OpeningPreviewResponse(
    DateOnly AsOf,
    string Currency,
    OpeningFileCounts Counts,
    IReadOnlyList<OpeningWarehouseResponse> Warehouses,
    IReadOnlyList<OpeningRowResponse> Rows,
    IReadOnlyList<OpeningNotInFileResponse> NotInFile,
    int NotInFileCount,
    int HeaderRow,
    IReadOnlyList<ImportTotalRow> Totals,
    bool Remembered);

/// <summary>A product to count: the book holds it at the date and the file says nothing of it.</summary>
internal sealed record OpeningNotInFileResponse(
    string WarehouseCode,
    string? ProductCode,
    string? ProductName,
    string Quantity,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Characteristic = null);

/// <summary>
/// One warehouse of the file: the lines a load would add and what they cost, the ones the book holds already, and the pieces of all its
/// listed rows as the file has them, as the book has them, as a load would add them, and as moved on or after the date.
/// </summary>
internal sealed record OpeningWarehouseResponse(
    Guid Id,
    string Code,
    string Name,
    int LineCount,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? TotalCost,
    int ExistingLineCount,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? ExistingTotalCost,
    string FileQuantity,
    string BookQuantity,
    string AddQuantity,
    string MovedSinceQuantity);

/// <summary>
/// One row of the file. The document is the one that holds the row already; <c>CostDiffers</c> says that its cost is another one, and
/// is left out, with the costs, for a caller who may not read them. <c>PriorOpening</c> is only there on a row that will be added to a
/// product that has opening stock in that warehouse already. <c>Characteristic</c> is the value as the file writes it, and
/// <c>NewCharacteristic</c> is only there on a row for which a load would make that value.
/// </summary>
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
    IReadOnlyList<OpeningRowError> Errors,
    string? Book,
    string? ToAdd,
    string? MovedSince,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? CostDiffers,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] OpeningPriorResponse? PriorOpening,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Characteristic = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? NewCharacteristic = null);

/// <summary>The latest live opening document that holds the row's product in its warehouse.</summary>
internal sealed record OpeningPriorResponse(DateOnly Date, Guid DocumentId, string? DocumentNumber);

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
