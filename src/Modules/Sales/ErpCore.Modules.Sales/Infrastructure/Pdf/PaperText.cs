using System.Text;
using PdfSharp.Drawing;

namespace ErpCore.Modules.Sales.Infrastructure.Pdf;

/// <summary>
/// Measures words before the page is laid out: MigraDoc lets a word wider than its cell run over the next one. Called only inside
/// <see cref="InvoicePdfRenderer.Gate"/>, because measuring reads the same process-wide font caches as a render.
/// </summary>
internal static class PaperText
{
    /// <summary>No text is ever printed smaller than this.</summary>
    internal const double SmallestSize = 6;

    private const double PointsPerMm = 72 / 25.4;

    public static double WidthMm(string text, double size, bool bold = false)
    {
        using var graphics = Measure();
        return graphics.MeasureString(text, Font(size, bold)).Width / PointsPerMm;
    }

    /// <summary>The largest size, up to <paramref name="size"/> and in steps of a quarter point, at which every word fits the room.</summary>
    public static double Fit(IEnumerable<string> words, double roomMm, double size, bool bold = false)
    {
        using var graphics = Measure();
        var font = Font(size, bold);
        var widest = words.Select(word => graphics.MeasureString(word, font).Width).DefaultIfEmpty().Max() / PointsPerMm;
        return widest <= roomMm ? size : Math.Max(SmallestSize, Math.Floor(size * roomMm / widest * 4) / 4);
    }

    /// <summary>The text with a break inside each word that is wider than the room; other words are left as they are.</summary>
    public static string BreakLongWords(string text, double roomMm, double size, bool bold = false)
    {
        using var graphics = Measure();
        var font = Font(size, bold);
        var room = roomMm * PointsPerMm;
        var words = text.Split(' ');
        for (var index = 0; index < words.Length; index++)
        {
            if (graphics.MeasureString(words[index], font).Width <= room)
            {
                continue;
            }

            var broken = new StringBuilder();
            var piece = string.Empty;
            foreach (var rune in words[index].EnumerateRunes())
            {
                if (piece.Length > 0 && graphics.MeasureString(piece + rune, font).Width > room)
                {
                    broken.Append(piece).Append(' ');
                    piece = string.Empty;
                }

                piece += rune;
            }

            words[index] = broken.Append(piece).ToString();
        }

        return string.Join(' ', words);
    }

    private static XGraphics Measure() =>
        XGraphics.CreateMeasureContext(new XSize(1000, 1000), XGraphicsUnit.Point, XPageDirection.Downwards);

    private static XFont Font(double size, bool bold) =>
        new(EmbeddedFontResolver.FamilyName, size, bold ? XFontStyleEx.Bold : XFontStyleEx.Regular);
}
