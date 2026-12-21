using System.Globalization;
using System.Text;
using ClosedXML.Excel;
using ErpCore.Modules.Reporting.Application;
using ErpCore.Infrastructure.Export;

namespace ErpCore.Modules.Reporting.Tests;

/// <summary>
/// The two writers as a reader sees them: the CSV starts with a BOM, its text cells are injection-safe, the European dialect uses the
/// separators a local Excel expects, and the XLSX holds typed numbers and string cells whose value is exactly what the report said.
/// </summary>
public sealed class ExportWriterTests
{
    [Fact]
    public void The_csv_starts_with_a_utf8_bom_and_sanitizes_a_formula_like_text_cell()
    {
        var file = CsvWriter.Write(Table(), excelEu: false);
        var text = Encoding.UTF8.GetString(file.Content[3..]);

        Assert.Equal([0xEF, 0xBB, 0xBF], file.Content[..3]);
        Assert.Equal(
            $"Name{','}Amount{','}Quantity\r\n'=cmd{','}1234.56{','}7.0000\r\nTotal{','}1234.56{','}7.0000\r\n",
            text);
    }

    [Fact]
    public void The_european_csv_uses_semicolons_and_a_comma_decimal()
    {
        var file = CsvWriter.Write(Table(), excelEu: true);
        var text = Encoding.UTF8.GetString(file.Content[3..]);

        Assert.Equal(
            "Name;Amount;Quantity\r\n'=cmd;1234,56;7,0000\r\nTotal;1234,56;7,0000\r\n",
            text);
    }

    [Fact]
    public void A_text_with_a_quote_or_a_separator_is_quoted()
    {
        var table = Table(ExportCell.Of("Widget, 5\" wide"));
        var file = CsvWriter.Write(table, excelEu: false);
        var text = Encoding.UTF8.GetString(file.Content[3..]);
        Assert.Contains("\"Widget, 5\"\" wide\"", text, StringComparison.Ordinal);
    }

    [Fact]
    public void The_xlsx_keeps_a_formula_like_text_as_text_and_a_money_cell_as_an_exact_number()
    {
        var cents = 999_999_999_999.99m;
        var table = Table(money: ExportCell.Money(cents));

        var file = XlsxWriter.Write(table);
        using var stream = new MemoryStream(file.Content);
        using var workbook = new XLWorkbook(stream);
        var sheet = workbook.Worksheet(1);

        var text = sheet.Cell(2, 1);
        Assert.Equal(XLDataType.Text, text.DataType);
        Assert.Equal("'=cmd", text.GetString());

        var money = sheet.Cell(2, 2);
        Assert.Equal(XLDataType.Number, money.DataType);
        Assert.Equal((double) cents, money.GetDouble(), 10);
        Assert.Equal("#,##0.00", money.Style.NumberFormat.Format);

        var quantity = sheet.Cell(2, 3);
        Assert.Equal(XLDataType.Number, quantity.DataType);
        Assert.Equal(7.0, quantity.GetDouble(), 10);
        Assert.Equal("#,##0.0000", quantity.Style.NumberFormat.Format);

        Assert.Equal("Amount", sheet.Cell(1, 2).GetString());
    }

    [Theory]
    [InlineData("=1+1", "'=1+1")]
    [InlineData("+1", "'+1")]
    [InlineData("-1", "'-1")]
    [InlineData("@SUM(A1)", "'@SUM(A1)")]
    [InlineData("\t=1+1", "'\t'=1+1")]
    [InlineData("\r=1+1", "'\r'=1+1")]
    [InlineData("\n=1+1", "'\n'=1+1")]
    [InlineData(" =1+1", "' =1+1")]
    [InlineData("\uFF1D1+1", "'\uFF1D1+1")]
    [InlineData("\uFF0B1", "'\uFF0B1")]
    [InlineData("\uFF0D1", "'\uFF0D1")]
    [InlineData("\uFF20x", "'\uFF20x")]
    [InlineData("x;=1+1", "x;'=1+1")]
    [InlineData("x,=1+1", "x,'=1+1")]
    [InlineData("x\t=1+1", "x\t'=1+1")]
    [InlineData("x\n=1+1", "x\n'=1+1")]
    [InlineData("x; \"=1+1", "x; \"'=1+1")]
    [InlineData("x;\uFF1D1+1", "x;'\uFF1D1+1")]
    [InlineData("x\n\n=1", "x\n\n'=1")]
    [InlineData("x;\r\n \"=1", "x;\r\n \"'=1")]
    [InlineData("x\t\t-1;\t@a", "x\t\t'-1;\t'@a")]
    [InlineData("Acme LLC", "Acme LLC")]
    [InlineData("a=b, c-d", "a=b, c-d")]
    [InlineData("", "")]
    public void The_guard_puts_an_apostrophe_before_every_formula_start(string text, string expected) =>
        Assert.Equal(expected, CellSanitizer.Text(text));

    /// <summary>
    /// A cell-sized run of line breaks is scanned once, not once per break (which took seconds for one cell). The slow case is a run
    /// with no formula start after it, so every break would scan to its end and fail.
    /// </summary>
    [Fact]
    public void A_long_run_of_line_breaks_is_guarded_quickly()
    {
        var text = "x" + new string('\n', 32_000) + "a";
        var watch = System.Diagnostics.Stopwatch.StartNew();

        var guarded = CellSanitizer.Text(text);

        watch.Stop();
        Assert.Equal(text, guarded);
        Assert.True(watch.Elapsed < TimeSpan.FromMilliseconds(500), $"took {watch.Elapsed.TotalMilliseconds:F0} ms");
    }

    /// <summary>
    /// A reader may split on another separator than the file was written with, or on a line break inside a cell. Whichever of comma,
    /// semicolon, tab or line break it splits on, no piece of a text cell may start (after whitespace and quotes) with a formula character.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void No_reading_separator_turns_a_part_of_a_text_cell_into_a_formula(bool excelEu)
    {
        string[] names = ["=1+1", "x;=1+1", "x,=1+1", "x\t=1+1", "\n=1+1", " =1+1", "\uFF1D1+1", "x; =1+1", "x;\"=1+1\"", "x\r\n@A1", "x,\uFF0B1"];
        foreach (var name in names)
        {
            var text = Encoding.UTF8.GetString(CsvWriter.Write(Table(ExportCell.Of(name)), excelEu).Content[3..]);
            foreach (var piece in text.Split([',', ';', '\t', '\r', '\n']))
            {
                var start = piece.TrimStart().TrimStart('"').TrimStart();
                Assert.False(
                    start.Length > 0 && "=+-@\uFF1D\uFF0B\uFF0D\uFF20".Contains(start[0], StringComparison.Ordinal),
                    $"{name}: piece \"{piece}\" starts a formula");
            }
        }
    }

    [Fact]
    public void A_text_with_the_other_dialects_separator_or_a_tab_is_quoted()
    {
        var comma = Encoding.UTF8.GetString(CsvWriter.Write(Table(ExportCell.Of("a;b")), excelEu: false).Content[3..]);
        var eu = Encoding.UTF8.GetString(CsvWriter.Write(Table(ExportCell.Of("a,b")), excelEu: true).Content[3..]);
        var tab = Encoding.UTF8.GetString(CsvWriter.Write(Table(ExportCell.Of("a\tb")), excelEu: false).Content[3..]);

        Assert.Contains("\"a;b\",", comma, StringComparison.Ordinal);
        Assert.Contains("\"a,b\";", eu, StringComparison.Ordinal);
        Assert.Contains("\"a\tb\",", tab, StringComparison.Ordinal);
    }

    [Fact]
    public void The_xlsx_guards_a_formula_like_header_and_a_name_with_an_inner_formula()
    {
        var table = new ExportTable(
            "Test",
            "test",
            [new ExportColumn("=Label", ExportCellKind.Text)],
            [(IReadOnlyList<ExportCell>) [ExportCell.Of("x;=1+1")]],
            null);

        using var stream = new MemoryStream(XlsxWriter.Write(table).Content);
        using var workbook = new XLWorkbook(stream);
        var sheet = workbook.Worksheet(1);

        Assert.Equal("'=Label", sheet.Cell(1, 1).GetString());
        Assert.Equal("x;'=1+1", sheet.Cell(2, 1).GetString());
        Assert.False(sheet.Cell(2, 1).HasFormula);
    }

    [Fact]
    public void A_guarded_text_at_the_cell_limit_is_cut_instead_of_failing_the_xlsx()
    {
        var text = string.Concat(Enumerable.Repeat("x,-1", XlsxWriter.CellLimit / 4)) + "xxx";
        var table = new ExportTable("Test", "test", [new ExportColumn("Name", ExportCellKind.Text)], [(IReadOnlyList<ExportCell>) [ExportCell.Of(text)]], null);

        using var stream = new MemoryStream(XlsxWriter.Write(table).Content);
        using var workbook = new XLWorkbook(stream);

        Assert.Equal(XlsxWriter.CellLimit, workbook.Worksheet(1).Cell(2, 1).GetString().Length);
    }

    /// <summary>The one decimal-to-double boundary of the module: two and four decimals round-trip exactly.</summary>
    [Fact]
    public void The_double_boundary_round_trips_every_amount_the_report_can_carry()
    {
        foreach (var value in new[] { 0m, 0.01m, 0.1m, 999_999_999_999.99m, -999_999_999_999.99m, 1234.56m })
        {
            var text = XlsxMoney.Money(value).ToString("0.00", CultureInfo.InvariantCulture);
            Assert.Equal(value.ToString("0.00", CultureInfo.InvariantCulture), text);
        }

        foreach (var value in new[] { 0m, 0.0001m, 7m, 1_234_567.8901m, -1_234_567.8901m })
        {
            var text = XlsxMoney.Quantity(value).ToString("0.0000", CultureInfo.InvariantCulture);
            Assert.Equal(value.ToString("0.0000", CultureInfo.InvariantCulture), text);
        }
    }

    private static ExportTable Table(ExportCell? first = null, ExportCell? money = null) =>
        new(
            "Test",
            "test",
            [
                new ExportColumn("Name", ExportCellKind.Text),
                new ExportColumn("Amount", ExportCellKind.Money),
                new ExportColumn("Quantity", ExportCellKind.Quantity),
            ],
            [
                (IReadOnlyList<ExportCell>)
                [
                    first ?? ExportCell.Of("=cmd"),
                    money ?? ExportCell.Money(1234.56m),
                    ExportCell.Quantity(7m),
                ],
            ],
            [
                ExportCell.Of("Total"),
                money ?? ExportCell.Money(1234.56m),
                ExportCell.Quantity(7m),
            ]);
}
