using System.Globalization;
using System.Text;

namespace ErpCore.Infrastructure.Export;

/// <summary>
/// The CSV a reader opens anywhere: UTF-8 with a BOM so Excel recognises the encoding, invariant <c>.</c> and <c>,</c> by default, or the
/// German/Polish Excel dialect (<c>;</c> and a comma decimal) when the caller asks for it. Text cells pass the injection guard; numbers
/// are never quoted, so a spreadsheet reads them as numbers.
/// </summary>
public static class CsvWriter
{
    internal const string ContentType = "text/csv; charset=utf-8";

    internal static readonly byte[] Bom = [0xEF, 0xBB, 0xBF];

    public static ExportFile Write(ExportTable table, bool excelEu)
    {
        var separator = Separator(excelEu);
        var builder = new StringBuilder();
        Header(builder, table.Columns, separator);
        foreach (var row in table.Rows)
        {
            Row(builder, row, separator, excelEu);
        }

        if (table.Totals is { } totals)
        {
            Row(builder, totals, separator, excelEu);
        }

        var content = new byte[Bom.Length + Encoding.UTF8.GetByteCount(builder.ToString())];
        Bom.CopyTo(content, 0);
        Encoding.UTF8.GetBytes(builder.ToString(), content.AsSpan(Bom.Length));
        return new ExportFile(content, ContentType, table.FileName + ".csv", ExportFormats.Csv);
    }

    internal static char Separator(bool excelEu) => excelEu ? ';' : ',';

    // A header can be a company-edited field label, so it passes the same guard as a text cell.
    internal static void Header(StringBuilder builder, IReadOnlyList<ExportColumn> columns, char separator) =>
        Line(builder, columns.Select(column => Quote(CellSanitizer.Text(column.Header), separator)), separator);

    internal static void Row(StringBuilder builder, IReadOnlyList<ExportCell> row, char separator, bool excelEu) =>
        Line(builder, row.Select(cell => Cell(cell, separator, excelEu)), separator);

    private static string Cell(ExportCell cell, char separator, bool excelEu) => cell.Kind switch
    {
        ExportCellKind.Money or ExportCellKind.Quantity => Number(cell.Number ?? 0m, Format(cell.Decimals), excelEu),
        _ => Quote(CellSanitizer.Text(cell.Text ?? string.Empty), separator),
    };

    private static string Format(int decimals) => decimals <= 0 ? "0" : "0." + new string('0', decimals);

    private static string Number(decimal value, string format, bool excelEu)
    {
        var text = value.ToString(format, CultureInfo.InvariantCulture);
        return excelEu ? text.Replace('.', ',') : text;
    }

    private static void Line(StringBuilder builder, IEnumerable<string> cells, char separator) =>
        builder.AppendJoin(separator, cells).Append("\r\n");

    // Either dialect's separator and a tab are quoted, not only the one this file uses: a reader set to another separator then keeps the
    // cell whole.
    private static string Quote(string text, char separator) =>
        text.IndexOfAny([separator, ',', ';', '\t', '"', '\r', '\n']) >= 0
            ? '"' + text.Replace("\"", "\"\"", StringComparison.Ordinal) + '"'
            : text;
}
