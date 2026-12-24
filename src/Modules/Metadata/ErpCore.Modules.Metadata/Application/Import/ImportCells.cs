using System.Text.Json.Nodes;
using ErpCore.Infrastructure.Import;
using ErpCore.SharedKernel;

namespace ErpCore.Modules.Metadata.Application.Import;

/// <summary>
/// One cell as the value the record API takes. Only what a cell can be wrong about by itself is refused here; a value that does not fit
/// its field is passed on as written, so it gets the answer the form gets.
/// </summary>
internal static class ImportCells
{
    /// <summary>The value of a cell that is not empty; exactly one of the two is null.</summary>
    public static (JsonNode? Value, Error? Problem) Read(ImportField field, ImportCell cell, Currency currency)
    {
        if (ImportCellRules.Unreadable(cell) is { } unreadable)
        {
            return (null, unreadable);
        }

        var isText = field.Type is "string" or "text";
        if ((field.IsTextOnly && cell.Kind != ImportCellKind.Text)
            || (isText && cell.Kind is ImportCellKind.Date or ImportCellKind.Boolean))
        {
            return (null, ImportCellRules.NotText);
        }

        return field.Type switch
        {
            "number" => (ImportCellRules.DecimalPoint(cell.Text), null),
            "money" => (new JsonObject { ["amount"] = ImportCellRules.DecimalPoint(cell.Text), ["currency"] = currency.Code }, null),
            "boolean" => (Boolean(cell.Text), null),
            "enum" => Option(field, cell.Text),
            _ => (cell.Text, null),
        };
    }

    private static JsonNode Boolean(string text) => text.ToLowerInvariant() switch
    {
        "bəli" or "yes" or "true" or "1" => true,
        "xeyr" or "no" or "false" or "0" => false,
        _ => text,
    };

    private static (JsonNode? Value, Error? Problem) Option(ImportField field, string text)
    {
        var found = ImportName.Find(text, field.Options);
        return found.Count > 1
            ? (null, new Error("metadata.import_option_ambiguous", $"More than one choice is called that; write one of: {string.Join(", ", found)}."))
            : (found.Count == 1 ? found[0] : text, null);
    }
}
