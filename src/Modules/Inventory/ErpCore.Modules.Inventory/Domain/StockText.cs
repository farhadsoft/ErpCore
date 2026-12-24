using System.Globalization;
using System.Text;

namespace ErpCore.Modules.Inventory.Domain;

/// <summary>What a typed text that people read later, on screen or on paper, cannot hold.</summary>
internal static class StockText
{
    /// <summary>True when the text has a control, line-breaking or invisible formatting character: a NUL, a right-to-left override, a zero-width space.</summary>
    public static bool HasHidden(string text) => text.EnumerateRunes().Any(Hidden);

    private static bool Hidden(Rune rune) => Rune.GetUnicodeCategory(rune) is UnicodeCategory.Control
        or UnicodeCategory.Format or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator

        // A noncharacter such as U+FFFE would make Normalize throw.
        or UnicodeCategory.OtherNotAssigned;
}
