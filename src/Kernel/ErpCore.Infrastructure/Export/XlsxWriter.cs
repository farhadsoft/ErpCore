using ClosedXML.Excel;

namespace ErpCore.Infrastructure.Export;

/// <summary>
/// The XLSX export: a money cell is a number with the <c>#,##0.00</c> format, a quantity <c>#,##0.0000</c> (or the cell's own scale), and a text cell is stored as a
/// string, so <c>=cmd</c> stays text and Excel never evaluates it. Text cells and headers also pass <see cref="CellSanitizer"/>, so a
/// sheet saved again as CSV, or a cell pasted elsewhere, does not turn into a formula and both formats show the same text. The decimal-to-double cast happens only through
/// <see cref="XlsxMoney"/>.
/// </summary>
public static class XlsxWriter
{
    /// <summary>The most characters an Excel cell holds; ClosedXML refuses a longer value.</summary>
    public const int CellLimit = 32_767;

    internal const string ContentType = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";

    public static ExportFile Write(ExportTable table)
    {
        using var workbook = new XLWorkbook();
        var sheet = workbook.Worksheets.Add("Report");

        for (var index = 0; index < table.Columns.Count; index++)
        {
            var cell = sheet.Cell(1, index + 1);
            SetText(cell, table.Columns[index].Header);
            cell.Style.Font.Bold = true;
        }

        var rowNumber = 2;
        foreach (var row in table.Rows)
        {
            WriteRow(sheet, rowNumber++, row);
        }

        if (table.Totals is { } totals)
        {
            var row = rowNumber;
            WriteRow(sheet, row, totals);
            sheet.Range(row, 1, row, Math.Max(table.Columns.Count, 1)).Style.Font.Bold = true;
        }

        sheet.SheetView.FreezeRows(1);
        sheet.Columns().AdjustToContents();

        using var stream = new MemoryStream();
        workbook.SaveAs(stream);
        return new ExportFile(
            stream.ToArray(),
            ContentType,
            table.FileName + ".xlsx",
            ExportFormats.Xlsx);
    }

    private static void WriteRow(IXLWorksheet sheet, int rowNumber, IReadOnlyList<ExportCell> cells)
    {
        for (var index = 0; index < cells.Count; index++)
        {
            var cell = sheet.Cell(rowNumber, index + 1);
            var source = cells[index];
            switch (source.Kind)
            {
                case ExportCellKind.Money or ExportCellKind.Quantity:
                    cell.SetValue(XlsxMoney.Number(source.Number ?? 0m, source.Decimals));
                    cell.Style.NumberFormat.Format = source.Decimals <= 0 ? "#,##0" : "#,##0." + new string('0', source.Decimals);
                    break;
                default:
                    SetText(cell, source.Text ?? string.Empty);
                    break;
            }
        }
    }

    /// <summary>
    /// A string-typed cell, so a leading '=' is data, not a formula; the guard keeps it text outside Excel too. ClosedXML reads a leading
    /// apostrophe as Excel's quote-prefix style and drops it from the value, so one more is written: the stored text keeps the
    /// apostrophe the CSV shows, and the cell also gets the quote-prefix style. The apostrophes can push a text a caller already cut to
    /// the cell limit over it, so the value is cut again there instead of failing the download.
    /// </summary>
    private static void SetText(IXLCell cell, string text)
    {
        var guarded = CellSanitizer.Text(text);
        var value = guarded.StartsWith('\'') ? "'" + guarded : guarded;
        cell.Value = value.Length > CellLimit ? value[..CellLimit] : value;
    }
}
