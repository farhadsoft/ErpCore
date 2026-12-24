using ErpCore.SharedKernel;

namespace ErpCore.Infrastructure.Import;

/// <summary>What a cell can be wrong about by itself, the same for every module that loads a file.</summary>
public static class ImportCellRules
{
    /// <summary>A code written as a number has lost its leading zeros already.</summary>
    public static Error NotText { get; } = new("metadata.import_cell_not_text", "Format this column as text and write the value again.");

    /// <summary>A cell with a value in a column whose first row is empty: nothing says what the value is.</summary>
    public static Error WithoutHeader { get; } = new("metadata.import_cell_without_header", "The cell has a value, but its column has no name in the first row.");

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
