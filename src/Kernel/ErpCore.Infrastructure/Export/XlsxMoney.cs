using System.Text.RegularExpressions;

namespace ErpCore.Infrastructure.Export;

/// <summary>
/// The one place a decimal becomes a double: ClosedXML's cell value is a double, and nothing else in the module casts one. The value is
/// rounded to the decimals money (2) and quantities (4) are stored at, so every amount a report can carry round-trips exactly through
/// the 15 significant digits a double holds at these magnitudes. A test pins the edges (±999 999 999 999.99 and 0.01 steps).
/// </summary>
public static class XlsxMoney
{
    public static double Money(decimal value) => (double) decimal.Round(value, 2, MidpointRounding.AwayFromZero);

    public static double Quantity(decimal value) => (double) decimal.Round(value, 4, MidpointRounding.AwayFromZero);

    /// <summary>A number at its own scale (a record field's precision): the same rounding, at the decimals the field is stored at.</summary>
    public static double Number(decimal value, int decimals) =>
        (double) decimal.Round(value, Math.Clamp(decimals, 0, 28), MidpointRounding.AwayFromZero);
}

/// <summary>
/// The spreadsheet injection guard for text cells in CSV and XLSX. A cell whose first character after any leading whitespace could start a
/// formula (<c>= + - @</c> and their full-width forms), or that starts with a tab, CR or LF, gets a leading apostrophe, so a spreadsheet
/// shows the text instead of evaluating it. Inside the text, a formula character that follows a separator or line break (<c>; , tab CR
/// LF</c>, with optional quotes or whitespace between) gets the apostrophe too: a reader that splits on another separator than the file
/// was written with, or that breaks the line, would otherwise start a new cell with it. Excel and LibreOffice read <c>'=…</c> as text.
/// </summary>
public static partial class CellSanitizer
{
    private const string FormulaStart = "=+-@\uFF1D\uFF0B\uFF0D\uFF20";

    public static string Text(string text)
    {
        if (text.Length == 0)
        {
            return text;
        }

        var guarded = InnerFormulaStart().Replace(text, "$1'");
        return StartsDangerously(guarded) ? "'" + guarded : guarded;
    }

    private static bool StartsDangerously(string text)
    {
        if (text[0] is '\t' or '\r' or '\n')
        {
            return true;
        }

        var first = text.AsSpan().TrimStart();
        return first.Length > 0 && FormulaStart.Contains(first[0], StringComparison.Ordinal);
    }

    // The run after the separator excludes tab, CR and LF, so a long run of them is scanned once (linear), not once per character.
    [GeneratedRegex("([;,\t\r\n][\"\\s-[\t\r\n]]*)(?=[=+\\-@\uFF1D\uFF0B\uFF0D\uFF20])", RegexOptions.CultureInvariant)]
    private static partial Regex InnerFormulaStart();
}
