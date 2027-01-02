using System.Globalization;
using System.Text;
using ErpCore.Infrastructure.Import;
using ErpCore.Modules.Catalog.Application;
using ErpCore.Modules.Catalog.Domain;
using ErpCore.SharedKernel;

namespace ErpCore.Modules.Catalog.Tests;

/// <summary>What a price file is read as (ERPCO-642): the columns it may carry and the cells it takes.</summary>
public sealed class PriceFileReaderTests
{
    private static readonly PriceFileList Sales = new(Guid.CreateVersion7(), "Sales");

    private static readonly PriceFileList Wholesale = new(Guid.CreateVersion7(), "Wholesale");

    private static readonly PriceFileList[] Lists = [Sales, Wholesale];

    /// <summary>Who may not see costs settles their own file, not what a purchase price is for everybody after them (ERPCO-996).</summary>
    [Theory]
    [InlineData("Alış qiyməti", false, 0)]
    [InlineData("Alış qiyməti", true, 1)]
    [InlineData("Etiket", false, 1)]
    [InlineData("Tədarük", false, 0)]
    [InlineData("TƏDARÜK ", false, 0)]
    [InlineData("Tədarük", true, 1)]
    public void A_caller_without_the_cost_right_does_not_say_what_a_purchase_price_is(string header, bool seesCost, int kept)
    {
        var sheet = ImportFileReader.ReadCsv(Encoding.UTF8.GetBytes($"Kod,{header}\nP-1,5\n"), PriceFileReader.Limits).Value;

        var choices = PriceFileReader.New(ImportMemory.Empty, sheet, ImportChoice.Parse("2:Ad", null).Value, [], seesCost ? null : ["Tədarük"]);

        Assert.Equal(kept, choices.Count);
    }

    [Fact]
    public void A_cell_with_a_price_is_taken_and_an_empty_one_is_not()
    {
        var file = Read(["Kod", "Ad", "Wholesale", "Sales"], ["00101", "not read", "8,1234", ""], ["B", "", "0", "12.5"]).Value;

        Assert.Equal([Wholesale.Id, Sales.Id], file.Lists);
        Assert.Equal(["00101", "B"], file.Rows.Select(row => row.Code));
        Assert.Equal([(Wholesale.Id, 8.1234m)], file.Rows[0].Prices);
        Assert.Equal([(Wholesale.Id, 0m), (Sales.Id, 12.5m)], file.Rows[1].Prices);
        Assert.All(file.Rows, row => Assert.Empty(row.Errors));
    }

    [Fact]
    public void A_row_without_a_price_is_left_out()
    {
        var file = Read(["Kod", "Ad", "Sales"], ["A", "name", ""], ["", "name only", ""], ["B", "", "1"]).Value;

        Assert.Equal([4], file.Rows.Select(row => row.Number));
    }

    /// <summary>The sum of a price column is no price of a product (ERPCO-995).</summary>
    [Fact]
    public void A_total_row_is_left_out_and_named()
    {
        var file = Read(["Kod", "Ad", "Sales"], ["A", "Cable", "1"], ["", "Cəmi", "1"]).Value;

        Assert.Equal(["A"], file.Rows.Select(row => row.Code));
        Assert.Equal([new ImportTotalRow(3, "Cəmi")], file.Totals);
    }

    [Fact]
    public void A_price_type_and_a_column_of_another_load_are_column_names()
    {
        Assert.True(PriceFileReader.IsColumn(Text("Wholesale"), Lists));
        Assert.True(PriceFileReader.IsColumn(Text("Qalıq"), Lists));
        Assert.False(PriceFileReader.IsColumn(Text("Qiymət siyahısı 2026"), Lists));
    }

    [Theory]
    [InlineData("Retail", "unknown")]
    [InlineData("sales", "unknown")]
    [InlineData("Sales", "repeated")]
    [InlineData("Kod", "repeated")]
    public void A_column_that_is_not_one_price_type_refuses_the_file(string header, string problem)
    {
        var refused = Read(["Kod", "Sales", header], ["A", "1", "2"]);

        Assert.Equal("metadata.import_header_invalid", refused.Error!.Code);
        var column = Assert.Single((IReadOnlyList<ImportHeaderProblem>)refused.Error.Extensions!["columns"]!);
        Assert.Equal((3, header, problem), (column.Column, column.Header, column.Problem));
    }

    /// <summary>What the files of other programs call the two columns (ERPCO-957).</summary>
    [Theory]
    [InlineData("Malın kodu", "Adı")]
    [InlineData("Код товара", "Наименование")]
    [InlineData("KOD TOWARU", "Nazwa towaru")]
    public void The_code_and_the_name_are_read_under_other_names_too(string code, string name)
    {
        var file = Read([code, name, "Sales"], ["00101", "not read", "5"]).Value;

        Assert.Equal(("00101", 5m), (file.Rows[0].Code, Assert.Single(file.Rows[0].Prices).Price));
    }

    [Fact]
    public void A_price_type_that_is_called_like_another_programs_column_stays_a_price_type()
    {
        var list = new PriceFileList(Guid.CreateVersion7(), "Mal");

        Assert.Equal([(list.Id, 7m)], Assert.Single(Read(["Kod", "Mal"], [list], ["A", "7"]).Value.Rows).Prices);
    }

    [Fact]
    public void A_file_without_the_code_column_is_refused()
    {
        var refused = Read(["Ad", "Sales"], ["A", "1"]);

        var column = Assert.Single((IReadOnlyList<ImportHeaderProblem>)refused.Error!.Extensions!["columns"]!);
        Assert.Equal(("Kod", "missing"), (column.Field, column.Problem));
    }

    [Theory]
    [InlineData("Twice", "Twice", "Twice")]
    [InlineData("Ad", "Ad", "Ad")]
    public void A_name_that_means_two_columns_is_refused(string first, string second, string header)
    {
        PriceFileList[] lists = first == "Ad"
            ? [new(Guid.CreateVersion7(), first)]
            : [new(Guid.CreateVersion7(), first), new(Guid.CreateVersion7(), second)];

        var refused = Read(["Kod", header], lists, ["A", "1"]);

        var column = Assert.Single((IReadOnlyList<ImportHeaderProblem>)refused.Error!.Extensions!["columns"]!);
        Assert.Equal("ambiguous", column.Problem);
    }

    [Fact]
    public void A_price_type_whose_name_looks_like_a_formula_is_found_under_the_name_the_download_writes()
    {
        var list = new PriceFileList(Guid.CreateVersion7(), "-10%");

        var file = Read(["Kod", "'-10%"], [list], ["A", "9"]).Value;

        Assert.Equal([list.Id], file.Lists);
    }

    [Theory]
    [InlineData("1.00001")]
    [InlineData("-1")]
    [InlineData("1 200")]
    [InlineData("1,200.50")]
    [InlineData("abc")]
    public void A_price_that_is_not_a_price_is_refused(string cell)
    {
        var row = Assert.Single(Read(["Kod", "Sales"], ["A", cell]).Value.Rows);

        Assert.Empty(row.Prices);
        Assert.Equal((2, "catalog.price_file.price_invalid"), (row.Errors[0].Column, Assert.Single(row.Errors).Code));
    }

    [Theory]
    [InlineData("1,200", "1200|1.2")]
    [InlineData("1.200", "1200|1.2")]
    [InlineData("12,345", "12345|12.3450")]
    [InlineData("999.000", "999000|999")]
    public void A_text_price_with_one_mark_before_three_digits_is_refused_as_ambiguous(string cell, string readings)
    {
        var row = Assert.Single(Read(["Kod", "Sales"], ["A", cell]).Value.Rows);

        Assert.Empty(row.Prices);
        var error = Assert.Single(row.Errors);
        Assert.Equal(("catalog.price_file.price_ambiguous", cell), (error.Code, error.Typed));
        Assert.Equal(readings.Split('|'), error.Meant);
    }

    [Theory]
    [InlineData("0,125", "0.125")]
    [InlineData("1,20", "1.20")]
    [InlineData("1,2000", "1.2000")]
    [InlineData("1000,200", "1000.200")]
    [InlineData("1.2000", "1.2000")]
    [InlineData("0.125", "0.125")]
    public void A_text_price_that_reads_one_way_only_is_taken(string cell, string price)
    {
        var row = Assert.Single(Read(["Kod", "Sales"], ["A", cell]).Value.Rows);

        Assert.Equal(decimal.Parse(price, CultureInfo.InvariantCulture), Assert.Single(row.Prices).Price);
        Assert.Empty(row.Errors);
    }

    [Fact]
    public void A_number_cell_with_three_decimals_is_taken()
    {
        var number = new ImportCell(ImportCellKind.Number, "1.200");

        var file = PriceFileReader.Read(Sheet(["Kod", "Sales"], new ImportRow(2, [Text("A"), number])), Lists).Value;

        Assert.Equal(1.2m, Assert.Single(Assert.Single(file.Rows).Prices).Price);
    }

    [Theory]
    [InlineData(ImportCellKind.Formula, "", "metadata.import_cell_formula")]
    [InlineData(ImportCellKind.Error, "", "metadata.import_cell_error")]
    [InlineData(ImportCellKind.Date, "2026-01-02", "catalog.price_file.price_invalid")]
    [InlineData(ImportCellKind.Boolean, "true", "catalog.price_file.price_invalid")]
    public void A_price_cell_that_holds_no_number_is_refused(ImportCellKind kind, string text, string code)
    {
        var file = PriceFileReader.Read(Sheet(["Kod", "Sales"], new ImportRow(2, [Text("A"), new ImportCell(kind, text)])), Lists).Value;

        Assert.Equal(code, Assert.Single(Assert.Single(file.Rows).Errors).Code);
    }

    [Theory]
    [InlineData(ImportCellKind.Number, "101", null)]
    [InlineData(ImportCellKind.Number, "123456789012345", null)]
    [InlineData(ImportCellKind.Number, "1234567890123450", "metadata.import_cell_not_text")]
    [InlineData(ImportCellKind.Number, "10.5", "metadata.import_cell_not_text")]
    [InlineData(ImportCellKind.Number, "-101", "metadata.import_cell_not_text")]
    [InlineData(ImportCellKind.Number, "1E+30", "metadata.import_cell_not_text")]
    [InlineData(ImportCellKind.Date, "2026-01-02", "metadata.import_cell_not_text")]
    [InlineData(ImportCellKind.Formula, "", "metadata.import_cell_formula")]
    [InlineData(ImportCellKind.Text, "", "catalog.price_file.code_required")]
    public void A_code_is_a_text_or_the_digits_of_a_whole_number(ImportCellKind kind, string text, string? refused)
    {
        var row = Assert.Single(PriceFileReader.Read(
            Sheet(["Kod", "Sales"], new ImportRow(2, [new ImportCell(kind, text), Text("1")])), Lists).Value.Rows);

        Assert.Equal(refused, row.Errors.SingleOrDefault()?.Code);
        Assert.Equal(refused is null ? text : null, row.Code);
    }

    [Fact]
    public void A_value_in_a_column_without_a_name_is_refused()
    {
        var row = Assert.Single(Read(["Kod", "Sales"], ["A", "", "7"]).Value.Rows);

        Assert.Equal((3, "metadata.import_cell_without_header"), (row.Errors[0].Column, row.Errors[0].Code));
    }

    [Fact]
    public void A_refused_cell_is_sent_back_and_one_under_no_column_name_only_with_the_cost_right()
    {
        var row = Assert.Single(Read(["Kod", "Sales"], ["A", "abc", "7"]).Value.Rows);

        Assert.Equal(["abc", "7"], row.Errors.Select(error => error.Typed));
        Assert.Equal(["abc", null], row.Errors.Select(error => error.WithoutCost().Typed));
    }

    /// <summary>A person says which column is which price type, by its id: two types may have one name (ERPCO-960).</summary>
    [Fact]
    public void A_column_is_the_price_type_it_was_said_to_be_and_one_left_out_is_not_read()
    {
        var sheet = Sheet(["Kod", "Satış qiyməti", "Qalıq", "Sales"], new ImportRow(2, [Text("A"), Text("5"), Text("many"), Text("6"), Text("7")]));

        var file = PriceFileReader.Read(sheet, Lists, Said($"2:{Sales.Id},3:-,4:-,5:{Wholesale.Id}")).Value;

        var row = Assert.Single(file.Rows);
        Assert.Empty(row.Errors);
        Assert.Equal([(Sales.Id, 5m), (Wholesale.Id, 7m)], row.Prices);
    }

    [Fact]
    public void A_column_said_to_be_no_price_type_of_the_company_is_refused()
    {
        var refused = PriceFileReader.Read(Sheet(["Kod", "Sales", "X"]), Lists, Said($"2:{Sales.Id},3:{Guid.CreateVersion7()}"));

        var column = Assert.Single((IReadOnlyList<ImportHeaderProblem>)refused.Error!.Extensions!["columns"]!);
        Assert.Equal((3, "X", null, "unknown"), (column.Column, column.Header, column.Field, column.Problem));
    }

    /// <summary>A price of another program may hold VAT, so it is proposed for the company's own type and not read as it (ERPCO-996).</summary>
    [Fact]
    public void A_price_of_another_program_is_suggested_for_the_standard_type_and_not_loaded_as_it()
    {
        PriceFileList[] lists =
        [
            new(Guid.CreateVersion7(), "Shop", StandardPriceKinds.Sale),
            new(Guid.CreateVersion7(), "Trade", StandardPriceKinds.Wholesale),
            new(Guid.CreateVersion7(), "Own", StandardKind: null),
        ];
        var sheet = Sheet(["Artikul", "Satış qiyməti", "Topdan qiymət", "Alış qiyməti"], new ImportRow(2, [Text("A"), Text("5"), Text("4"), Text("3")]));

        var matches = PriceFileReader.Suggest(PriceFileReader.Match(sheet, lists, ImportChoice.None), lists, ImportChoice.None);

        // The cost type is not among those this caller may name.
        Assert.Equal(["Kod", lists[0].Id.ToString(), lists[1].Id.ToString(), null], matches.Select(match => match.Field));
        Assert.Equal(["suggested", "suggested", "suggested", "unknown"], matches.Select(match => match.Problem));
        Assert.Equal("metadata.import_header_invalid", PriceFileReader.Read(sheet, lists, ImportChoice.None).Error!.Code);
    }

    [Fact]
    public void Two_columns_that_could_be_one_price_type_are_left_for_the_person()
    {
        PriceFileList[] lists = [new(Guid.CreateVersion7(), "Shop", StandardPriceKinds.Sale)];
        var sheet = Sheet(["Kod", "Qiymət", "Satış qiyməti"]);

        var matches = PriceFileReader.Suggest(PriceFileReader.Match(sheet, lists, ImportChoice.None), lists, ImportChoice.None);

        Assert.Equal([null, "ambiguous", "ambiguous"], matches.Select(match => match.Problem));
    }

    private static ImportChoice Said(string columns) => ImportChoice.Parse(columns, null).Value;

    private static ImportCell Text(string text) => new(ImportCellKind.Text, text);

    private static ImportSheet Sheet(string[] header, params ImportRow[] rows) => new([.. header.Select(Text)], rows);

    private static Result<PriceFile> Read(string[] header, params string[][] rows) => Read(header, Lists, rows);

    private static Result<PriceFile> Read(string[] header, PriceFileList[] lists, params string[][] rows) =>
        PriceFileReader.Read(Sheet(header, [.. rows.Select((cells, index) => new ImportRow(index + 2, [.. cells.Select(Text)]))]), lists);
}
