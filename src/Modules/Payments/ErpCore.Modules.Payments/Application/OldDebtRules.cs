using System.Globalization;
using System.Text;

namespace ErpCore.Modules.Payments.Application;

/// <summary>What an old debt may hold, the same for a person who types and for a file.</summary>
internal static class OldDebtRules
{
    /// <summary>What one file may save.</summary>
    public const int MaxFileLines = 2_000;

    public const int MaxNumberLength = 64;

    /// <summary>The first day an old document may have.</summary>
    public static readonly DateOnly Earliest = new(2000, 1, 1);

    public static bool IsNumber(string number) =>
        number.Length is >= 1 and <= MaxNumberLength && !number.EnumerateRunes().Any(Unprintable);

    // The number goes into journal texts and files, so it carries nothing that breaks a line or turns the reading order around.
    // Read by whole characters: the invisible tag characters are two code units each.
    private static bool Unprintable(Rune character) =>
        Rune.IsControl(character)
        || Rune.GetUnicodeCategory(character) is UnicodeCategory.Format or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator;
}
