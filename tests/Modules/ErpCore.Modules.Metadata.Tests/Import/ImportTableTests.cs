using System.Text;
using System.Text.Json.Nodes;
using ClosedXML.Excel;
using ErpCore.Infrastructure.Import;
using ErpCore.Modules.Metadata.Application;
using ErpCore.Modules.Metadata.Application.Import;
using ErpCore.SharedKernel;

namespace ErpCore.Modules.Metadata.Tests.Import;

/// <summary>A file with a title above its column names and a total under its rows (ERPCO-995).</summary>
public sealed class ImportTableTests
{
    private static readonly ImportLimits Limits = new(Rows: 3, Columns: 5, CellLength: 50, ZipEntries: 50, UnpackedBytes: 200_000);

    private static readonly string[] Names = ["Kod", "Ad", "Vahid"];

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void The_column_names_are_found_below_a_title_and_an_empty_row(bool isCsv)
    {
        byte[] content = isCsv
            ? Encoding.UTF8.GetBytes("Malların siyahısı\n\nKod;Ad;Vahid\nA-1;Kabel, 3 m;ədəd\nA-2;Lampa;ədəd\n")
            : Xlsx(["Malların siyahısı"], [], ["Kod", "Ad", "Vahid"], ["A-1", "Kabel, 3 m", "ədəd"], ["A-2", "Lampa", "ədəd"]);

        var sheet = Read(content, isCsv).Value;

        Assert.Equal(3, sheet.HeaderRow);
        Assert.Equal(Names, Texts(sheet.Header));
        Assert.Equal([4, 5], sheet.Rows.Select(row => row.Number));
        Assert.Equal(["A-1", "Kabel, 3 m", "ədəd"], Texts(sheet.Rows[0].Cells));
        Assert.Equal([1, 2, 3, 4, 5], sheet.FirstRows.Select(row => row.Number));
        Assert.Empty(sheet.FirstRows[1].Cells);
    }

    /// <summary>The comma of the title and those of the prices are on as many lines as the separator.</summary>
    [Fact]
    public void A_title_with_a_comma_does_not_decide_the_separator()
    {
        var sheet = Csv("Qiymət siyahısı, 2026\n\nKod;Ad;Satış\nA;Kabel;1,5\nB;Lampa;2,5\n").Value;

        Assert.Equal(["Kod", "Ad", "Satış"], Texts(sheet.Header));
        Assert.Equal(["A", "Kabel", "1,5"], Texts(sheet.Rows[0].Cells));
    }

    [Theory]
    [InlineData("Kod,Ad\n1,2", 1)]
    // A title may hold one name by chance; the row with the most names is the one.
    [InlineData("Ad,31.12\nKod,Ad,Vahid\n1,2,3", 2)]
    [InlineData("Kod,Ad\nKod,Ad,Vahid\n1,2,3", 2)]
    // Nobody knows the names: the first row of words with a row under it, not a title of one cell and not figures.
    [InlineData("Hesabat\n1,2\nFoo,Bar\nx,y", 3)]
    [InlineData("Hesabat\nKod,1\n2,3", 2)]
    [InlineData("1,2\n3,4", 1)]
    [InlineData("\n\nFoo\nx", 3)]
    public void The_row_of_the_column_names_is_the_one_that_reads_most_like_it(string csv, int row) =>
        Assert.Equal(row, Csv(csv).Value.HeaderRow);

    [Fact]
    public void The_row_a_person_picks_is_taken_and_an_empty_one_is_refused()
    {
        const string Text = "Foo,Bar\n\nKod,Ad\n1,2";

        Assert.Equal((1, 2), (Csv(Text, "1").Value.HeaderRow, Csv(Text, "1").Value.Rows.Count));
        var refused = Csv(Text, "2").Error!;
        Assert.Equal("metadata.import_choice_invalid", refused.Code);
        Assert.Contains("Row 2", refused.Message, StringComparison.Ordinal);
        Assert.Equal("metadata.import_choice_invalid", Csv(Text, "5").Error!.Code);
    }

    [Fact]
    public void Column_names_are_looked_for_in_the_first_ten_rows_only()
    {
        Assert.Equal(10, Csv(new string('\n', 9) + "Kod,Ad\n1,2").Value.HeaderRow);
        Assert.Equal("metadata.import_file_empty", Csv(new string('\n', 10) + "Kod,Ad\n1,2").Error!.Code);
    }

    [Fact]
    public void Only_the_rows_below_the_column_names_count_against_the_limit()
    {
        Assert.Equal(3, Csv("Title\nDate\nKod,Ad\n1,1\n2,2\n3,3").Value.Rows.Count);

        var refused = Csv("Title\nDate\nKod,Ad\n1,1\n2,2\n3,3\n4,4").Error!;
        Assert.Equal(("metadata.import_limit_exceeded", "rows"), (refused.Code, refused.Extensions!["limit"]));
    }

    [Theory]
    [InlineData(",Cəmi,3")]
    [InlineData(",YEKUN:,12.50")]
    [InlineData("Итого,,3")]
    [InlineData(",Razem,")]
    public void A_row_that_only_adds_up_the_others_is_left_out(string total)
    {
        var sheet = Goods($"Kod,Ad,Qrup\nA-1,Kabel,\n{total}\n");

        Assert.Equal([2], sheet.Rows.Select(row => row.Number));
        Assert.Equal(3, Assert.Single(sheet.LeftOut).Row);
        Assert.Equal(sheet.LeftOut, sheet.Totals);
    }

    /// <summary>A product cannot be loaded without a code, so a total between the rows is one too.</summary>
    [Fact]
    public void A_total_between_the_goods_is_left_out_and_the_rows_keep_their_numbers()
    {
        var sheet = Goods("Kod,Ad,Qrup\nA-1,Kabel,\n,Cəmi,1\nA-2,Lampa,\n,Yekun,2\n");

        Assert.Equal([2, 4], sheet.Rows.Select(row => row.Number));
        Assert.Equal([new ImportTotalRow(3, "Cəmi"), new ImportTotalRow(5, "Yekun")], sheet.LeftOut);
    }

    [Theory]
    [InlineData("A-9,Cəmi,3")]
    [InlineData(",Cəmi kabel,3")]
    [InlineData(",Cəmi,Elektrik")]
    [InlineData(",,3")]
    // A code may be such a word where goods follow.
    [InlineData("Cəmi,,3\nA-2,Lampa,")]
    public void A_row_that_may_be_a_product_is_never_left_out(string row)
    {
        var sheet = Goods($"Kod,Ad,Qrup\nA-1,Kabel,\n{row}\n");

        Assert.Empty(sheet.Totals);
        Assert.Contains(sheet.Rows, each => each.Number == 3);
    }

    [Fact]
    public void A_total_row_that_is_kept_is_named_and_read()
    {
        var sheet = Goods("Kod,Ad,Qrup\nA-1,Kabel,\n,Cəmi,3\n", keepTotals: "true");

        Assert.Equal([2, 3], sheet.Rows.Select(row => row.Number));
        Assert.Single(sheet.Totals);
        Assert.Empty(sheet.LeftOut);
    }

    /// <summary>A customer needs no tax ID and may have any name, so only the last row of the file may be a total.</summary>
    [Fact]
    public void Of_customers_only_the_last_row_may_be_a_total()
    {
        var fields = new ImportFields((JsonObject)BaseDefinitions.Find("customer")!.Node.DeepClone(), ImportProfile.Find("customer")!);
        var sheet = LeftOut(fields, "Ad,VÖEN\nAlfa,\nCəmi,\nBeta,\nYekun,\n", ImportChoice.None);

        Assert.Equal([2, 3, 4], sheet.Rows.Select(row => row.Number));
        Assert.Equal([new ImportTotalRow(5, "Yekun")], sheet.LeftOut);
    }

    private static ImportSheet Goods(string csv, string? keepTotals = null) => LeftOut(
        new ImportFields((JsonObject)BaseDefinitions.Find("product")!.Node.DeepClone(), ImportProfile.Find("product")!),
        csv,
        ImportChoice.Parse(null, null, null, keepTotals).Value);

    private static ImportSheet LeftOut(ImportFields fields, string csv, ImportChoice choice)
    {
        var sheet = ImportFileReader.ReadTable(
            Encoding.UTF8.GetBytes(csv), isCsv: true, ImportProfile.Limits, choice, fields.IsColumn).Value;
        return fields.WithoutTotals(sheet, fields.Match(sheet.Header, choice, ImportMatch.WidthOf(sheet)), choice);
    }

    private static Result<ImportSheet> Csv(string text, string? headerRow = null) => Read(Encoding.UTF8.GetBytes(text), isCsv: true, headerRow);

    private static Result<ImportSheet> Read(byte[] content, bool isCsv, string? headerRow = null) => ImportFileReader.ReadTable(
        content, isCsv, Limits, ImportChoice.Parse(null, null, headerRow).Value, cell => Names.Contains(cell.Text));

    private static IEnumerable<string> Texts(IEnumerable<ImportCell> cells) => cells.Select(cell => cell.Text);

    private static byte[] Xlsx(params string[][] rows)
    {
        using var workbook = new XLWorkbook();
        var sheet = workbook.Worksheets.Add("Data");
        foreach (var (row, cells) in rows.Index())
        {
            foreach (var (column, text) in cells.Index())
            {
                sheet.Cell(row + 1, column + 1).Value = text;
            }
        }

        using var stream = new MemoryStream();
        workbook.SaveAs(stream);
        return stream.ToArray();
    }
}
