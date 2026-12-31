using System.Text;
using ErpCore.SharedKernel;

namespace ErpCore.Infrastructure.Import;

/// <summary>What a cell can be wrong about by itself, the same for every module that loads a file.</summary>
public static class ImportCellRules
{
    /// <summary>A date, or a number that is no plain row of digits, where a text belongs.</summary>
    public static Error NotText { get; } = new("metadata.import_cell_not_text", "Format this column as text and write the value again.");

    /// <summary>A code that would be stored as the spreadsheet left it: a number has lost its leading zeros already.</summary>
    public static Error LostZeros { get; } = new(
        "metadata.import_cell_not_text",
        "The cell holds a number, and a number loses the zeros it starts with. Format this column as text and write the value again.");

    /// <summary>A spreadsheet keeps 15 digits of a number and makes the rest zeros.</summary>
    private const int NumberDigits = 15;

    /// <summary>A cell with a value in a column whose first row is empty: nothing says what the value is.</summary>
    public static Error WithoutHeader { get; } = new("metadata.import_cell_without_header", "The cell has a value, but its column has no name in the first row.");

    /// <summary>How much of a cell a refusal sends back: enough to know it in the file.</summary>
    public const int TypedLength = 50;

    /// <summary>
    /// The start of what a cell holds, for a refusal to send back (decision 174), with a space for a control character; null for a
    /// cell with nothing to show. The caller leaves out what its reader may not see, a cost above all.
    /// </summary>
    public static string? Typed(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return null;
        }

        var shown = new StringBuilder();

        // Runes, so a pair is never cut in two and half of one is shown as the replacement character.
        foreach (var rune in text.EnumerateRunes())
        {
            if (shown.Length + rune.Utf16SequenceLength > TypedLength)
            {
                shown.Append('…');
                break;
            }

            shown.Append(Rune.IsControl(rune) ? " " : rune.ToString());
        }

        return shown.ToString();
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

    /// <summary>
    /// What a cell says where a code or a tax ID is only looked up: its text, or the digits of a whole number. Null for anything a
    /// spreadsheet may have changed more than by leading zeros: a fraction, a minus, more digits than it keeps, a date.
    /// </summary>
    public static string? CodeText(ImportCell cell) => cell.Kind switch
    {
        ImportCellKind.Text => cell.Text,
        ImportCellKind.Number when cell.Text.Length <= NumberDigits && cell.Text.All(char.IsAsciiDigit) => cell.Text,
        _ => null,
    };

    /// <summary>One comma is a decimal comma; with a point or a second comma beside it the text stays as it is, and no number field takes it.</summary>
    public static string DecimalPoint(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return text.Count(character => character == ',') == 1 && !text.Contains('.', StringComparison.Ordinal)
            ? text.Replace(',', '.')
            : text;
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
