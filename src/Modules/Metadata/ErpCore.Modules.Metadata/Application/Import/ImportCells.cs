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
    public static (JsonNode? Value, Error? Problem) Read(ImportField field, ImportCell cell, Currency currency, ImportChoice? choice = null)
    {
        if (ImportCellRules.Unreadable(cell) is { } unreadable)
        {
            return (null, unreadable);
        }

        var isText = field.Type is "string" or "text";
        if ((field.IsTextOnly && cell.Kind != ImportCellKind.Text)
            || (isText && cell.Kind is ImportCellKind.Date or ImportCellKind.Boolean))
        {
            return (null, cell.Kind == ImportCellKind.Number ? ImportCellRules.LostZeros : ImportCellRules.NotText);
        }

        return field.Type switch
        {
            "number" => (ImportCellRules.DecimalPoint(cell.Text), null),
            "money" => Money(cell, currency),
            "boolean" => (Boolean(cell.Text), null),
            "enum" => Option(field, cell.Text, choice ?? ImportChoice.None),
            _ => (cell.Text, null),
        };
    }

    /// <summary>
    /// "1.250" and "1,250" in a text cell are 1250 to one writer and 1.25 to another: refused with what to write in their place, never
    /// guessed (decision 217). Text only: a number cell of a workbook says one value, whatever it looks like.
    /// </summary>
    private static (JsonNode? Value, Error? Problem) Money(ImportCell cell, Currency currency)
    {
        if (cell.Kind != ImportCellKind.Text || DecimalText.TwoReadings(cell.Text) is not { } meant)
        {
            return (new JsonObject { ["amount"] = ImportCellRules.DecimalPoint(cell.Text), ["currency"] = currency.Code }, null);
        }

        // Where the third digit is not 0, the fraction is no amount of money and is not offered.
        var write = meant.Count == 2 ? $"{meant[0]} or {meant[1]}" : $"{meant[0]}, or an amount with at most two decimals";
        return (null, new Error(
            "metadata.import_amount_mark",
            $"\"{cell.Text}\" has one point or comma and three digits after it: a thousand or a fraction, so it is not guessed. Write {write}.",
            Extensions: new Dictionary<string, object?> { ["meant"] = meant }));
    }

    /// <summary>The choices a text means: what was said about the word, then what its name, labels and usual words say.</summary>
    public static IReadOnlyList<string> OptionsOf(ImportField field, string text, ImportChoice choice) =>
        choice.Word(field.Name, text) is { } said ? [said] : ImportName.Find(text, field.Options);

    /// <summary>Yes and no in the languages of the screens, of German, and of a Russian program.</summary>
    private static JsonNode Boolean(string text) => ImportText.Fold(text) switch
    {
        "bəli" or "yes" or "так" or "tak" or "ja" or "да" or "true" or "1" => true,
        "xeyr" or "no" or "ні" or "nie" or "nein" or "нет" or "false" or "0" => false,
        _ => text,
    };

    private static (JsonNode? Value, Error? Problem) Option(ImportField field, string text, ImportChoice choice)
    {
        var found = OptionsOf(field, text, choice);
        return found.Count > 1
            ? (null, new Error("metadata.import_option_ambiguous", $"More than one choice is called that; write one of: {string.Join(", ", found)}."))
            : (found.Count == 1 ? found[0] : text, null);
    }
}
