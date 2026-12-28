using System.Globalization;
using System.IO.Compression;
using ClosedXML.Excel;
using ErpCore.Infrastructure.Export;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace ErpCore.Modules.Reporting.Tests;

/// <summary>
/// Rule (ERPCO-741): a list written row by row is the file the in-memory writers make: the same CSV bytes, and an XLSX whose cells
/// read the same, with the same types and formats. A refused download reads no row and writes no audit row.
/// </summary>
public sealed class ExportRowsTests
{
    private static readonly ExportColumn[] Columns =
    [
        new("Comment", ExportCellKind.Text),
        new("Amount", ExportCellKind.Money),
        new("Quantity", ExportCellKind.Quantity),
        new("Date", ExportCellKind.Date),
        .. Enumerable.Range(5, 24).Select(number => new ExportColumn($"Column {number}", ExportCellKind.Text)),
    ];

    private static readonly string[] Texts =
    [
        "Bakı, Şəfəq \"MMC\"", "=cmd", "'already quoted", "a;=b", "  spaced  ", "two\r\nlines", "tab\there",
        "<tag> & </tag>", "smile 😀", string.Empty, new string('x', 40_000),
    ];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData(null, null)]
    [InlineData("csv", "excel-eu")]
    public async Task The_csv_is_byte_for_byte_the_in_memory_writers(string? format, string? csv)
    {
        var rows = Rows();
        var (status, body, audit) = await DownloadAsync(rows.Chunk(5), rows.Length, format, csv);

        Assert.Equal(StatusCodes.Status200OK, status);
        Assert.Equal(ExportWriter.Write(Table(rows), rows.Length, format, csv).Value.Content, body);
        Assert.Contains($"\"rowCount\":{rows.Length}", audit, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_xlsx_reads_as_the_in_memory_writers_does()
    {
        var rows = Rows();
        var (status, body, _) = await DownloadAsync(rows.Chunk(5), rows.Length, "xlsx", null);
        Assert.Equal(StatusCodes.Status200OK, status);

        using var stream = new MemoryStream(body);
        using var written = new XLWorkbook(stream);
        using var memory = new MemoryStream(ExportWriter.Write(Table(rows), rows.Length, "xlsx", null).Value.Content);
        using var expected = new XLWorkbook(memory);
        var sheet = written.Worksheet("Report");
        var model = expected.Worksheet("Report");

        Assert.Equal(1, sheet.SheetView.SplitRow);
        Assert.Equal(model.LastRowUsed()!.RowNumber(), sheet.LastRowUsed()!.RowNumber());
        for (var row = 1; row <= rows.Length + 1; row++)
        {
            for (var column = 1; column <= Columns.Length; column++)
            {
                var cell = sheet.Cell(row, column);
                var other = model.Cell(row, column);
                var where = string.Create(CultureInfo.InvariantCulture, $"row {row}, column {column}");
                Assert.True(other.GetString() == cell.GetString(), $"{where}: '{other.GetString()}' became '{cell.GetString()}'");
                if (other.DataType == XLDataType.Number)
                {
                    Assert.True(cell.DataType == XLDataType.Number, where);
                    Assert.Equal(other.Style.NumberFormat.Format, cell.GetFormattedString().Length > 0 ? cell.Style.NumberFormat.Format : null);
                }

                Assert.True(other.Style.IncludeQuotePrefix == cell.Style.IncludeQuotePrefix, where);
                Assert.True(other.Style.Font.Bold == cell.Style.Font.Bold, where);
                Assert.False(cell.HasFormula, where);
            }
        }
    }

    [Fact]
    public async Task A_large_amount_after_the_first_batch_still_fits_its_column()
    {
        IReadOnlyList<ExportCell> Row(decimal amount) =>
        [
            ExportCell.Of(string.Empty), ExportCell.Money(amount), ExportCell.Quantity(1m),
            .. Enumerable.Range(4, Columns.Length - 3).Select(_ => ExportCell.Of(string.Empty)),
        ];
        var (_, body, _) = await DownloadAsync([[Row(1m)], [Row(999_999_999.99m)]], 2, "xlsx", null);

        using var stream = new MemoryStream(body);
        using var workbook = new XLWorkbook(stream);
        var sheet = workbook.Worksheet("Report");
        Assert.True(sheet.Column(2).Width >= 17, $"Amount is {sheet.Column(2).Width} wide");
        Assert.True(sheet.Column(3).Width >= 17, $"Quantity is {sheet.Column(3).Width} wide");
    }

    /// <summary>
    /// A character XML cannot hold, and a text that reads like its escape, are stored as Excel stores them (<c>_xHHHH_</c>). The
    /// stored strings are compared, because ClosedXML decodes them only in the shared strings the in-memory writer uses.
    /// </summary>
    [Fact]
    public async Task A_character_xml_cannot_hold_is_stored_as_the_in_memory_writer_stores_it()
    {
        IReadOnlyList<ExportCell>[] rows =
        [
            .. ((string[])["bell\u0007here", "reads like _x0041_ one"]).Select(text => (IReadOnlyList<ExportCell>)
            [
                ExportCell.Of(text), .. Enumerable.Range(1, Columns.Length - 1).Select(_ => ExportCell.Of(string.Empty)),
            ]),
        ];
        var (_, body, _) = await DownloadAsync([rows], rows.Length, "xlsx", null);
        var expected = ExportWriter.Write(Table(rows), rows.Length, "xlsx", null).Value.Content;

        foreach (var stored in (string[])["bell_x0007_here", "reads like _x005F_x0041_ one"])
        {
            Assert.Contains(stored, Part(expected, "xl/sharedStrings.xml"), StringComparison.Ordinal);
            Assert.Contains(stored, Part(body, "xl/worksheets/sheet1.xml"), StringComparison.Ordinal);
        }
    }

    [Theory]
    [InlineData("xlsx")]
    [InlineData("csv")]
    public async Task A_list_with_no_rows_is_a_file_with_the_header(string format)
    {
        var (status, body, _) = await DownloadAsync([], 0, format, null);

        Assert.Equal(StatusCodes.Status200OK, status);
        if (format == "csv")
        {
            Assert.Equal(ExportWriter.Write(Table([]), 0, format, null).Value.Content, body);
            return;
        }

        using var stream = new MemoryStream(body);
        using var workbook = new XLWorkbook(stream);
        Assert.Equal("Comment", workbook.Worksheet("Report").Cell(1, 1).GetString());
        Assert.Equal(1, workbook.Worksheet("Report").LastRowUsed()!.RowNumber());
    }

    [Theory]
    [InlineData("pdf", 1, StatusCodes.Status400BadRequest)]
    [InlineData("xlsx", ExportLimits.Rows, StatusCodes.Status413PayloadTooLarge)]
    public async Task A_refused_download_reads_no_row_and_writes_no_audit_row(string format, int found, int expected)
    {
        var read = false;
        var (status, _, audit) = await DownloadAsync(Batches(), found, format, null);

        Assert.Equal(expected, status);
        Assert.False(read);
        Assert.Empty(audit);

        IEnumerable<IReadOnlyList<ExportCell>[]> Batches()
        {
            read = true;
            yield return Rows();
        }
    }

    [Theory]
    [InlineData(ExportLimits.Rows - 1, StatusCodes.Status200OK)]
    [InlineData(ExportLimits.Rows, StatusCodes.Status413PayloadTooLarge)]
    public async Task A_list_that_was_not_counted_is_refused_when_it_reaches_the_row_cap(int count, int expected)
    {
        IReadOnlyList<ExportCell> row = [.. Enumerable.Range(1, Columns.Length).Select(_ => ExportCell.Of(string.Empty))];
        var batches = Enumerable.Range(0, count).Select(_ => row).Chunk(1_000);

        var (status, _, audit) = await DownloadAsync(batches, null, "csv", null);

        Assert.Equal(expected, status);
        Assert.Equal(expected == StatusCodes.Status200OK, audit.Contains($"\"rowCount\":{count}", StringComparison.Ordinal));
    }

    private static string Part(byte[] file, string name)
    {
        using var zip = new ZipArchive(new MemoryStream(file), ZipArchiveMode.Read);
        using var reader = new StreamReader(zip.GetEntry(name)!.Open());
        return reader.ReadToEnd();
    }

    private static IReadOnlyList<ExportCell>[] Rows() =>
    [
        .. Texts.Select((text, index) => (IReadOnlyList<ExportCell>)
        [
            ExportCell.Of(text),
            ExportCell.Money(999_999_999_999.99m - index),
            ExportCell.Quantity(index / 3m, index % 2 == 0 ? null : 0),
            ExportCell.Date(new DateOnly(2026, 1, 1).AddDays(index)),
            .. Enumerable.Range(5, 24).Select(number => ExportCell.Of(number.ToString(CultureInfo.InvariantCulture))),
        ]),
    ];

    private static ExportTable Table(IReadOnlyList<IReadOnlyList<ExportCell>> rows) => new("Report", "documents", Columns, rows, null);

    private static async Task<(int Status, byte[] Body, string Audit)> DownloadAsync(
        IEnumerable<IReadOnlyList<ExportCell>[]> batches, int? found, string? format, string? csv)
    {
        var audit = string.Empty;
        var result = await ListExport.RowsAsync(
            "test.documents",
            "documents",
            Columns,
            found,
            Read(),
            format,
            csv,
            new { },
            (_, _, details, _) =>
            {
                audit = details;
                return Task.CompletedTask;
            },
            Ct);

        await using var services = new ServiceCollection().AddLogging().BuildServiceProvider();
        var context = new DefaultHttpContext { RequestServices = services };
        using var body = new MemoryStream();
        context.Response.Body = body;
        await result.ExecuteAsync(context);
        return (context.Response.StatusCode, body.ToArray(), audit);

        async IAsyncEnumerable<IReadOnlyList<IReadOnlyList<ExportCell>>> Read()
        {
            foreach (var batch in batches)
            {
                await Task.Yield();
                yield return batch;
            }
        }
    }
}
