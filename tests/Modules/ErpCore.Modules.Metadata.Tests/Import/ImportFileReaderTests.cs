using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
using System.Xml.Linq;
using ClosedXML.Excel;
using ErpCore.Infrastructure.Import;
using ErpCore.SharedKernel;

namespace ErpCore.Modules.Metadata.Tests.Import;

/// <summary>
/// What a file from outside may do to the reader: every bound stops it, every damaged or active file is an answer and not an exception,
/// and a value arrives as it was typed.
/// </summary>
public sealed class ImportFileReaderTests
{
    private static readonly ImportLimits Limits = new(Rows: 3, Columns: 4, CellLength: 10, ZipEntries: 50, UnpackedBytes: 200_000);

    [Theory]
    [InlineData("a,b\r\n1,2\r\n")]
    [InlineData("a;b\n1;2")]
    [InlineData("\"a\";\"b\"\r1;2\r")]
    [InlineData("\uFEFFa,b\n1,2")]
    public void Csv_reads_both_separators_every_line_end_and_a_byte_order_mark(string text)
    {
        var sheet = Csv(text).Value;

        Assert.Equal(["a", "b"], Texts(sheet.Header));
        var row = Assert.Single(sheet.Rows);
        Assert.Equal(2, row.Number);
        Assert.Equal(["1", "2"], Texts(row.Cells));
    }

    [Fact]
    public void A_quoted_csv_cell_keeps_separators_quotes_and_line_breaks()
    {
        var sheet = Csv("a,b\n\"x,\"\"y\"\"\nz\",2").Value;

        Assert.Equal(["x,\"y\"\nz", "2"], Texts(Assert.Single(sheet.Rows).Cells));
    }

    [Fact]
    public void The_separator_is_counted_outside_quotes()
    {
        Assert.Equal(["a,b,c", "d"], Texts(Csv("\"a,b,c\";d\n1;2").Value.Header));
    }

    [Theory]
    [InlineData("a,b\n\"1,2")]
    [InlineData("a,b\n\"1\"x,2")]
    public void A_csv_whose_quotes_do_not_pair_up_is_refused(string text) =>
        Assert.Equal("metadata.import_file_unreadable", Csv(text).Error!.Code);

    [Fact]
    public void A_csv_in_another_encoding_is_refused_not_guessed()
    {
        // "ə" in Windows-1254 is not there at all; 0xFD is its dotless i, and is no UTF-8.
        byte[] content = [.. "a\n"u8, 0xFD];

        Assert.Equal("metadata.import_not_utf8", ImportFileReader.ReadCsv(content, Limits).Error!.Code);
    }

    [Fact]
    public void Empty_rows_are_left_out_and_the_others_keep_their_number()
    {
        var sheet = Csv("a,b\n\n1,2\n , \n3,4").Value;

        Assert.Equal([3, 5], sheet.Rows.Select(row => row.Number));
    }

    [Theory]
    [InlineData("")]
    [InlineData("\n1,2")]
    public void A_file_without_a_header_is_refused(string text) =>
        Assert.Equal("metadata.import_file_empty", Csv(text).Error!.Code);

    [Fact]
    public void The_limits_themselves_are_allowed()
    {
        Assert.Equal(3, Csv("a,b,c,d\n1,1,1,1\n0123456789\n3").Value.Rows.Count);
    }

    [Theory]
    [InlineData("a\n1\n2\n3\n4", "rows", 3)]
    [InlineData("a,b,c,d,e\n1", "columns", 4)]
    [InlineData("a\n01234567890", "cell", 10)]
    public void A_csv_over_a_limit_is_refused_and_named(string text, string limit, long max) => AssertLimit(Csv(text), limit, max);

    [Theory]
    [InlineData("rows", 3)]
    [InlineData("columns", 4)]
    [InlineData("cell", 10)]
    public void An_xlsx_over_a_limit_is_refused_and_named(string limit, long max)
    {
        var content = Xlsx(sheet =>
        {
            sheet.Cell(1, 1).Value = "a";
            switch (limit)
            {
                case "rows":
                    for (var row = 2; row <= 5; row++)
                    {
                        sheet.Cell(row, 1).Value = row;
                    }

                    break;
                case "columns":
                    sheet.Cell(2, 5).Value = "x";
                    break;
                default:
                    sheet.Cell(2, 1).Value = "01234567890";
                    break;
            }
        });

        AssertLimit(ImportFileReader.ReadXlsx(content, Limits), limit, max);
    }

    [Fact]
    public void An_xlsx_cell_arrives_as_it_was_typed()
    {
        var content = Xlsx(sheet =>
        {
            sheet.Cell(1, 1).Value = "a";
            sheet.Cell(1, 4).Value = "d";
            sheet.Cell(3, 1).Value = 0.1 + 0.2;
            sheet.Cell(3, 2).Value = true;
            sheet.Cell(3, 4).Value = new DateTime(2026, 12, 22);
            sheet.Cell(4, 1).Value = "007";
            sheet.Cell(4, 2).FormulaA1 = "1+1";
            sheet.Cell(4, 3).Value = XLError.NoValueAvailable;
        });

        var sheet = ImportFileReader.ReadXlsx(content, Limits).Value;

        Assert.Equal(["a", "", "", "d"], Texts(sheet.Header));
        Assert.Equal([3, 4], sheet.Rows.Select(row => row.Number));
        Assert.Equal(
            [
                new ImportCell(ImportCellKind.Number, "0.3"),
                new ImportCell(ImportCellKind.Boolean, "true"),
                ImportCell.Empty,
                new ImportCell(ImportCellKind.Date, "2026-12-22"),
            ],
            sheet.Rows[0].Cells);
        Assert.Equal(
            [
                new ImportCell(ImportCellKind.Text, "007"),
                new ImportCell(ImportCellKind.Formula, string.Empty),
                new ImportCell(ImportCellKind.Error, string.Empty),
            ],
            sheet.Rows[1].Cells);
    }

    [Fact]
    public void A_file_that_is_no_workbook_is_refused_with_the_exception_type_only()
    {
        var error = ImportFileReader.ReadXlsx("Gizli Ad MMC"u8.ToArray(), Limits).Error!;

        Assert.Equal("metadata.import_file_unreadable", error.Code);
        Assert.Equal(nameof(InvalidDataException), error.Extensions![ImportFileReader.CauseKey]);
        Assert.DoesNotContain("Gizli", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void An_xlsx_that_unpacks_to_more_than_the_limit_is_refused() =>
        AssertLimit(ImportFileReader.ReadXlsx(With("xl/media/a.bin", new byte[300_000]), Limits), "unpacked", 200_000);

    /// <summary>
    /// The size a zip declares is the sender's word. Here the sheet itself unpacks to 60 MB and says 1000 bytes in both headers. The
    /// platform ends the part there, for the counter and for the workbook parser alike, so the parser meets a cut-off sheet: the file is
    /// refused, and the 60 MB are never in memory.
    /// </summary>
    [Fact]
    public void An_xlsx_whose_zip_lies_about_a_size_is_refused_without_unpacking_it()
    {
        const string Part = "xl/worksheets/sheet1.xml";
        var bomb = new byte[60_000_000];
        Array.Fill(bomb, (byte)' ');
        "<worksheet xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\"><sheetData>"u8.CopyTo(bomb);
        var content = Append(Xlsx(sheet => sheet.Cell(1, 1).Value = "a"), Part, bomb, replace: true);
        AssertLimit(ImportFileReader.ReadXlsx(content, Limits), "unpacked", 200_000);
        SetDeclaredSize(content, Part, 1_000);
        using (var archive = new ZipArchive(new MemoryStream(content), ZipArchiveMode.Read))
        {
            Assert.Equal(1_000, archive.GetEntry(Part)!.Length);
        }

        var before = GC.GetAllocatedBytesForCurrentThread();
        var error = ImportFileReader.ReadXlsx(content, Limits).Error!;
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.Equal("metadata.import_file_unreadable", error.Code);
        Assert.InRange(allocated, 0, 30_000_000);
    }

    [Fact]
    public void An_xlsx_with_too_many_parts_is_refused()
    {
        var content = Xlsx(sheet => sheet.Cell(1, 1).Value = "a");
        for (var part = 0; part < 50; part++)
        {
            content = Append(content, $"xl/media/{part}.bin", [1]);
        }

        AssertLimit(ImportFileReader.ReadXlsx(content, Limits), "parts", 50);
    }

    [Theory]
    [InlineData("xl/vbaProject.bin")]
    [InlineData("xl/externalLinks/externalLink1.xml")]
    [InlineData("xl\\externalLinks\\externalLink1.xml")]
    public void Macros_and_links_to_other_files_are_refused(string part) =>
        Assert.Equal("metadata.import_active_content", ImportFileReader.ReadXlsx(With(part, [1]), Limits).Error!.Code);

    /// <summary>
    /// A few bytes can name a whole column of cells. The bound is on memory and not on time, so it holds on any machine: a library that
    /// makes the cells of these ranges needs many times more.
    /// </summary>
    [Theory]
    [InlineData("<row r=\"2\"><c r=\"A2\"><f t=\"array\" ref=\"A2:J100000\">1+1</f><v>2</v></c></row>", "")]
    [InlineData("<row r=\"2\"><c r=\"A2\"><f t=\"dataTable\" ref=\"A2:J100000\" r1=\"L1\"/><v>2</v></c></row>", "")]
    [InlineData("", "<hyperlinks><hyperlink ref=\"A1:J1000\" location=\"Data!A1\"/></hyperlinks>")]
    public void A_range_costs_no_more_than_its_bytes(string row, string afterRows)
    {
        var content = Sheet($"<row r=\"1\"><c r=\"A1\" t=\"inlineStr\"><is><t>a</t></is></c></row>{row}", afterRows);
        ImportFileReader.ReadXlsx(content, Limits);

        var before = GC.GetAllocatedBytesForCurrentThread();
        var result = ImportFileReader.ReadXlsx(content, Limits);
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.Equal(["a"], Texts(result.Value.Header));
        Assert.InRange(allocated, 0, 2_000_000);
    }

    /// <summary>Only the first cell of an array formula holds it; the others look like typed values.</summary>
    [Fact]
    public void Every_cell_an_array_formula_fills_is_a_formula()
    {
        var sheet = ImportFileReader.ReadXlsx(
            Sheet(
                "<row r=\"1\"><c r=\"A1\"><v>1</v></c></row>"
                + "<row r=\"2\"><c r=\"A2\"><f t=\"array\" ref=\"A2:B3\">1+1</f><v>2</v></c><c r=\"B2\"><v>2</v></c><c r=\"C2\"><v>7</v></c></row>"
                + "<row r=\"3\"><c r=\"A3\"><v>2</v></c></row><row r=\"4\"><c r=\"A4\"><v>7</v></c></row>"),
            Limits).Value;

        Assert.Equal(
            [
                [ImportCellKind.Formula, ImportCellKind.Formula, ImportCellKind.Number],
                [ImportCellKind.Formula],
                [ImportCellKind.Number],
            ],
            sheet.Rows.Select(row => row.Cells.Select(cell => cell.Kind).ToArray()));
    }

    /// <summary>Excel makes a link of every e-mail address that is typed.</summary>
    [Fact]
    public void A_cell_with_a_link_is_read_as_its_text()
    {
        var content = Xlsx(sheet =>
        {
            sheet.Cell(1, 1).Value = "a";
            sheet.Cell(2, 1).Value = "a@b.az";
            sheet.Cell(2, 1).SetHyperlink(new XLHyperlink("mailto:a@b.az"));
        });

        Assert.Equal(["a@b.az"], Texts(Assert.Single(ImportFileReader.ReadXlsx(content, Limits).Value.Rows).Cells));
    }

    [Theory]
    [InlineData("<c><v>5</v></c><c><v>6</v></c>", "5|6")]
    [InlineData("<c r=\"B2\" t=\"str\"><v>x</v></c>", "|x")]
    [InlineData("<c t=\"inlineStr\"><is><r><t>ab</t></r><r><t>cd</t></r><rPh sb=\"0\" eb=\"1\"><t>zz</t></rPh></is></c>", "abcd")]
    [InlineData("<c t=\"inlineStr\"><is><t>a_x000D_b</t></is></c>", "a\rb")]
    [InlineData("<c t=\"inlineStr\"><is><t>a<!-- x --><![CDATA[<b>]]></t></is></c>", "a<b>")]
    [InlineData("<c><v>1.5E3</v></c>", "1500")]
    [InlineData("<c t=\"d\"><v>2026-12-22</v></c>", "2026-12-22")]
    [InlineData("<c t=\"b\"><v>0</v></c><c/><c><v/></c><c><v>1</v></c>", "false|||1")]
    public void Cells_other_programs_write_are_read(string cells, string expected) =>
        Assert.Equal(expected, string.Join('|', Texts(Assert.Single(ImportFileReader.ReadXlsx(Sheet(Header + $"<row>{cells}</row>"), Limits).Value.Rows).Cells)));

    [Theory]
    [InlineData("<row r=\"1\"/>")]
    [InlineData("<row r=\"1048577\"/>")]
    [InlineData("<row r=\"x\"/>")]
    [InlineData("<row><c r=\"B2\"/><c r=\"A2\"/></row>")]
    [InlineData("<row><c r=\"2\"/></row>")]
    [InlineData("<row><c r=\"XFE2\"/></row>")]
    [InlineData("<row><c t=\"s\"><v>99</v></c></row>")]
    [InlineData("<row><c><v>five</v></c></row>")]
    public void A_damaged_sheet_is_refused(string rows) =>
        Assert.Equal("metadata.import_file_unreadable", ImportFileReader.ReadXlsx(Sheet(Header + rows), Limits).Error!.Code);

    [Fact]
    public void A_document_type_is_refused()
    {
        var content = Append(
            Xlsx(sheet => sheet.Cell(1, 1).Value = "a"),
            "xl/worksheets/sheet1.xml",
            Encoding.UTF8.GetBytes($"<!DOCTYPE worksheet [<!ENTITY e \"x\">]><worksheet xmlns=\"{Main}\"><sheetData>{Header}</sheetData></worksheet>"),
            replace: true);

        Assert.Equal("metadata.import_file_unreadable", ImportFileReader.ReadXlsx(content, Limits).Error!.Code);
    }

    [Theory]
    [InlineData("dd.mm.yyyy", 46_378, "2026-12-22")]
    [InlineData("[$-42C]d mmmm yyyy", 46_378, "2026-12-22")]
    [InlineData("yyyy-mm-dd hh:mm", 46_378.5, "2026-12-22T12:00:00")]
    [InlineData("[h]:mm", 0.25, "06:00:00")]
    [InlineData("d/m/yyyy", 1, "1900-01-01")]
    [InlineData("0.00 \"dəyər\"", 5, "5")]
    [InlineData("[Red]0.00\\d", 5, "5")]
    [InlineData("#,##0.00 [$USD]", 5, "5")]
    public void A_number_is_a_date_when_its_format_shows_one(string format, double value, string expected)
    {
        var content = Xlsx(sheet =>
        {
            sheet.Cell(1, 1).Value = "a";
            sheet.Cell(2, 1).Value = value;
            sheet.Cell(2, 1).Style.NumberFormat.Format = format;
        });

        Assert.Equal([expected], Texts(Assert.Single(ImportFileReader.ReadXlsx(content, Limits).Value.Rows).Cells));
    }

    [Fact]
    public void Days_are_counted_from_1904_when_the_workbook_says_so()
    {
        var content = Xlsx(sheet =>
        {
            sheet.Cell(1, 1).Value = "a";
            sheet.Cell(2, 1).Value = 44_916;
            sheet.Cell(2, 1).Style.NumberFormat.Format = "dd.mm.yyyy";
        });
        content = Append(content, "xl/workbook.xml", Workbook("<workbookPr date1904=\"1\"/>", SheetId(content)), replace: true);

        Assert.Equal(["2026-12-22"], Texts(Assert.Single(ImportFileReader.ReadXlsx(content, Limits).Value.Rows).Cells));
    }

    [Fact]
    public void The_first_tab_is_read_whatever_its_part_is_called()
    {
        using var workbook = new XLWorkbook();
        workbook.Worksheets.Add("One").Cell(1, 1).Value = "one";
        workbook.Worksheets.Add("Two").Cell(1, 1).Value = "two";
        workbook.Worksheet("Two").Position = 1;
        using var stream = new MemoryStream();
        workbook.SaveAs(stream);

        Assert.Equal(["two"], Texts(ImportFileReader.ReadXlsx(stream.ToArray(), Limits).Value.Header));
    }

    /// <summary>A template's data sheet comes back with the headers it was given, and the sheet beside it is not read.</summary>
    [Fact]
    public void A_template_reads_back_as_its_headers()
    {
        var file = ImportTemplateWriter.Write("t", "Data", ["Kod", "Ad"], "Notes", [["=1+1", "'x"], ["b"]]);

        var sheet = ImportFileReader.ReadXlsx(file.Content, Limits).Value;

        Assert.Equal(["Kod", "Ad"], Texts(sheet.Header));
        Assert.Empty(sheet.Rows);
        using var workbook = new XLWorkbook(new MemoryStream(file.Content));
        Assert.Equal("@", workbook.Worksheet(1).Column(1).Style.NumberFormat.Format);
        Assert.False(workbook.Worksheet(2).Cell(1, 1).HasFormula);
    }

    private const string Main = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";

    private const string Header = "<row r=\"1\"><c r=\"A1\" t=\"inlineStr\"><is><t>a</t></is></c></row>";

    /// <summary>A workbook whose sheet holds exactly this XML.</summary>
    private static byte[] Sheet(string rows, string afterRows = "") => Append(
        Xlsx(sheet => sheet.Cell(1, 1).Value = "a"),
        "xl/worksheets/sheet1.xml",
        Encoding.UTF8.GetBytes($"<worksheet xmlns=\"{Main}\"><sheetData>{rows}</sheetData>{afterRows}</worksheet>"),
        replace: true);

    private static byte[] Workbook(string properties, string sheetId) => Encoding.UTF8.GetBytes(
        $"<workbook xmlns=\"{Main}\" xmlns:r=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships\">{properties}"
        + $"<sheets><sheet name=\"Data\" sheetId=\"1\" r:id=\"{sheetId}\"/></sheets></workbook>");

    private static string SheetId(byte[] content)
    {
        using var archive = new ZipArchive(new MemoryStream(content), ZipArchiveMode.Read);
        using var data = archive.GetEntry("xl/_rels/workbook.xml.rels")!.Open();
        return XDocument.Load(data).Root!.Elements()
            .Single(relationship => relationship.Attribute("Type")!.Value.EndsWith("/worksheet", StringComparison.Ordinal))
            .Attribute("Id")!.Value;
    }

    private static Result<ImportSheet> Csv(string text) => ImportFileReader.ReadCsv(Encoding.UTF8.GetBytes(text), Limits);

    private static IEnumerable<string> Texts(IEnumerable<ImportCell> cells) => cells.Select(cell => cell.Text);

    private static void AssertLimit(Result<ImportSheet> result, string limit, long max)
    {
        Assert.True(result.IsFailure);
        Assert.Equal("metadata.import_limit_exceeded", result.Error!.Code);
        Assert.Equal(limit, result.Error.Extensions!["limit"]);
        Assert.Equal(max, Convert.ToInt64(result.Error.Extensions["max"], System.Globalization.CultureInfo.InvariantCulture));
    }

    private static byte[] Xlsx(Action<IXLWorksheet> fill)
    {
        using var workbook = new XLWorkbook();
        fill(workbook.Worksheets.Add("Data"));
        using var stream = new MemoryStream();
        workbook.SaveAs(stream);
        return stream.ToArray();
    }

    private static byte[] With(string part, byte[] data) => Append(Xlsx(sheet => sheet.Cell(1, 1).Value = "a"), part, data);

    private static byte[] Append(byte[] content, string part, byte[] data, bool replace = false)
    {
        using var stream = new MemoryStream();
        stream.Write(content);
        using (var archive = new ZipArchive(stream, ZipArchiveMode.Update, leaveOpen: true))
        {
            if (replace)
            {
                archive.GetEntry(part)!.Delete();
            }

            using var entry = archive.CreateEntry(part).Open();
            entry.Write(data);
        }

        return stream.ToArray();
    }

    /// <summary>Writes the uncompressed size of one entry into its local header and into the central directory.</summary>
    private static void SetDeclaredSize(byte[] content, string part, uint size)
    {
        var name = Encoding.ASCII.GetBytes(part);
        for (var index = 0; index + name.Length <= content.Length; index++)
        {
            if (!content.AsSpan(index, name.Length).SequenceEqual(name))
            {
                continue;
            }

            foreach (var (header, signature, offset) in new[] { (30, 0x04034b50u, 22), (46, 0x02014b50u, 24) })
            {
                if (index >= header && BinaryPrimitives.ReadUInt32LittleEndian(content.AsSpan(index - header)) == signature)
                {
                    BinaryPrimitives.WriteUInt32LittleEndian(content.AsSpan(index - header + offset), size);
                }
            }
        }
    }
}
