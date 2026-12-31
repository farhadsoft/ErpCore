using ClosedXML.Excel;
using ErpCore.Infrastructure.Export;

namespace ErpCore.Infrastructure.Import;

/// <summary>
/// The workbook a user fills in: a data sheet with the headers and any rows the program knows already, every column formatted as text so
/// a code or a tax ID keeps its leading zeros, and a second sheet that explains the columns.
/// </summary>
public static class ImportTemplateWriter
{
    private const double WidestColumn = 60;

    /// <summary>
    /// Whether a header comes back from a saved file exactly as given. Text that a spreadsheet could take for a formula, or that starts
    /// with an apostrophe, does not, so the caller heads that column with something else.
    /// </summary>
    public static bool KeepsHeader(string header)
    {
        ArgumentNullException.ThrowIfNull(header);
        return !header.StartsWith('\'') && string.Equals(CellSanitizer.Text(header), header, StringComparison.Ordinal);
    }

    /// <summary>
    /// The workbook. <paramref name="rows"/> are written as text exactly as given, so what is read back is what was written; a text the
    /// file does not load, such as a name, is guarded by the caller (<see cref="CellSanitizer"/>).
    /// </summary>
    public static ExportFile Write(
        string fileName,
        string dataSheet,
        IReadOnlyList<string> headers,
        string notesSheet,
        IReadOnlyList<IReadOnlyList<string>> notes,
        IReadOnlyList<IReadOnlyList<string>>? rows = null)
    {
        ArgumentNullException.ThrowIfNull(headers);
        ArgumentNullException.ThrowIfNull(notes);

        using var workbook = new XLWorkbook();
        var data = workbook.Worksheets.Add(dataSheet);
        for (var index = 0; index < headers.Count; index++)
        {
            data.Column(index + 1).Style.NumberFormat.Format = "@";
            data.Column(index + 1).Width = 22;
            var cell = data.Cell(1, index + 1);
            cell.Value = headers[index];
            cell.Style.Font.Bold = true;
        }

        foreach (var (row, cells) in (rows ?? []).Index())
        {
            foreach (var (column, text) in cells.Index())
            {
                if (text.Length > 0)
                {
                    data.Cell(row + 2, column + 1).Value = Kept(text);
                }
            }
        }

        data.SheetView.FreezeRows(1);

        var explanation = workbook.Worksheets.Add(notesSheet);
        for (var row = 0; row < notes.Count; row++)
        {
            for (var column = 0; column < notes[row].Count; column++)
            {
                // The notes repeat labels a company wrote, so they pass the same guard as an export's text cells.
                explanation.Cell(row + 1, column + 1).Value = Kept(CellSanitizer.Text(notes[row][column]));
            }
        }

        explanation.Row(1).Style.Font.Bold = true;
        explanation.Columns().AdjustToContents(1, WidestColumn);
        explanation.CellsUsed().Style.Alignment.WrapText = true;
        explanation.CellsUsed().Style.Alignment.Vertical = XLAlignmentVerticalValues.Top;

        using var stream = new MemoryStream();
        workbook.SaveAs(stream);
        return new ExportFile(stream.ToArray(), ImportFormats.XlsxContentType, fileName + ".xlsx", ExportFormats.Xlsx);
    }

    /// <summary>The library takes one apostrophe at the start for a mark of its own, so a text that starts with one gets another.</summary>
    private static string Kept(string text) => text.StartsWith('\'') ? "'" + text : text;
}
