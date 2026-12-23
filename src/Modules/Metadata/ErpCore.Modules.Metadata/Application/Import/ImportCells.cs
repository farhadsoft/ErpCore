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
        if (Unreadable(cell) is { } unreadable)
        {
            return (null, unreadable);
        }

        var isText = field.Type is "string" or "text";
        if ((field.IsTextOnly && cell.Kind != ImportCellKind.Text)
            || (isText && cell.Kind is ImportCellKind.Date or ImportCellKind.Boolean))
        {
            return (null, new Error("metadata.import_cell_not_text", "Format this column as text and write the value again."));
        }

        return field.Type switch
        {
            "number" => (Decimal(cell.Text), null),
            "money" => (new JsonObject { ["amount"] = Decimal(cell.Text), ["currency"] = currency.Code }, null),
            "boolean" => (Boolean(cell.Text), null),
            "enum" => Option(field, cell.Text),
            _ => (cell.Text, null),
        };
    }

    /// <summary>Why a cell has no value at all, whatever its column; null when it has one.</summary>
    public static Error? Unreadable(ImportCell cell) => cell.Kind switch
    {
        ImportCellKind.Formula => new Error("metadata.import_cell_formula", "The cell holds a formula; write the value itself."),
        ImportCellKind.Error => new Error("metadata.import_cell_error", "The cell holds an error value."),
        _ when cell.Text.Any(char.IsControl) || HasLoneSurrogate(cell.Text) =>
            new Error("metadata.import_cell_characters", "The cell holds a line break, a tab or another character that cannot be stored."),
        _ => null,
    };

    /// <summary>One comma is a decimal comma; with a point or a second comma beside it the text stays as it is, and no number field takes it.</summary>
    private static string Decimal(string text) =>
        text.Count(character => character == ',') == 1 && !text.Contains('.', StringComparison.Ordinal) ? text.Replace(',', '.') : text;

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

    private static bool HasLoneSurrogate(string text)
    {
        for (var index = 0; index < text.Length; index++)
        {
            if (!char.IsSurrogate(text[index]))
            {
                continue;
            }

            if (!char.IsSurrogatePair(text, index))
            {
                return true;
            }

            index++;
        }

        return false;
    }
}
