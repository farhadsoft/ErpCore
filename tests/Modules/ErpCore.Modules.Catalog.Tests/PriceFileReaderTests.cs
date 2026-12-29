using System.Globalization;
using ErpCore.Infrastructure.Import;
using ErpCore.Modules.Catalog.Application;
using ErpCore.SharedKernel;

namespace ErpCore.Modules.Catalog.Tests;

/// <summary>What a price file is read as (ERPCO-642): the columns it may carry and the cells it takes.</summary>
public sealed class PriceFileReaderTests
{
    private static readonly PriceFileList Sales = new(Guid.CreateVersion7(), "Sales");

    private static readonly PriceFileList Wholesale = new(Guid.CreateVersion7(), "Wholesale");

    private static readonly PriceFileList[] Lists = [Sales, Wholesale];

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
    [InlineData("1,200")]
    [InlineData("12,345")]
    [InlineData("999,000")]
    public void A_text_price_with_one_comma_before_three_digits_is_refused_as_ambiguous(string cell)
    {
        var row = Assert.Single(Read(["Kod", "Sales"], ["A", cell]).Value.Rows);

        Assert.Empty(row.Prices);
        Assert.Equal("catalog.price_file.price_ambiguous", Assert.Single(row.Errors).Code);
    }

    [Theory]
    [InlineData("0,125", "0.125")]
    [InlineData("1,20", "1.20")]
    [InlineData("1,2000", "1.2000")]
    [InlineData("1000,200", "1000.200")]
    [InlineData("1.200", "1.200")]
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

    [Fact]
    public void A_code_written_as_a_number_or_left_out_is_refused()
    {
        var file = PriceFileReader.Read(
            Sheet(
                ["Kod", "Sales"],
                new ImportRow(2, [new ImportCell(ImportCellKind.Number, "101"), Text("1")]),
                new ImportRow(3, [Text(""), Text("1")])),
            Lists).Value;

        Assert.Equal(
            ["metadata.import_cell_not_text", "catalog.price_file.code_required"],
            file.Rows.Select(row => Assert.Single(row.Errors).Code));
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

    private static ImportCell Text(string text) => new(ImportCellKind.Text, text);

    private static ImportSheet Sheet(string[] header, params ImportRow[] rows) => new([.. header.Select(Text)], rows);

    private static Result<PriceFile> Read(string[] header, params string[][] rows) => Read(header, Lists, rows);

    private static Result<PriceFile> Read(string[] header, PriceFileList[] lists, params string[][] rows) =>
        PriceFileReader.Read(Sheet(header, [.. rows.Select((cells, index) => new ImportRow(index + 2, [.. cells.Select(Text)]))]), lists);
}
