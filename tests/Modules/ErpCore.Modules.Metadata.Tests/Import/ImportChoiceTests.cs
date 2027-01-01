using ErpCore.Infrastructure.Import;

namespace ErpCore.Modules.Metadata.Tests.Import;

/// <summary>What a person said about a file, as it is sent with it (ERPCO-960).</summary>
public sealed class ImportChoiceTests
{
    [Fact]
    public void Columns_are_counted_from_one_and_a_word_may_hold_a_colon()
    {
        var choice = ImportChoice.Parse("1:code,5:-", ["unit:C62:Ədəd", "unit:SET:1:2"]).Value;

        Assert.Equal(["code", null, null, null, ImportChoice.NotLoaded], Enumerable.Range(0, 5).Select(choice.Column));
        Assert.Equal(("C62", "SET", null), (choice.Word("unit", "ədəd"), choice.Word("unit", "1:2"), choice.Word("kind", "ədəd")));
    }

    [Fact]
    public void Nothing_said_is_no_choice() => Assert.Same(ImportChoice.None, ImportChoice.Parse(null, []).Value);

    [Fact]
    public void The_header_row_and_the_kept_totals_are_read()
    {
        var choice = ImportChoice.Parse(null, null, "10", "true").Value;

        Assert.Equal((10, true), (choice.HeaderRow, choice.KeepsTotals));
        Assert.Same(ImportChoice.None, ImportChoice.Parse(null, null, string.Empty, "false").Value);
    }

    [Theory]
    [InlineData("0", null)]
    [InlineData("11", null)]
    [InlineData("-1", null)]
    [InlineData("x", null)]
    [InlineData(null, "yes")]
    public void A_header_row_or_totals_that_cannot_be_read_are_refused(string? headerRow, string? keepTotals) =>
        Assert.Equal("metadata.import_choice_invalid", ImportChoice.Parse(null, null, headerRow, keepTotals).Error!.Code);

    [Theory]
    [InlineData("code")]
    [InlineData("0:code")]
    [InlineData("-1:code")]
    [InlineData("101:code")]
    [InlineData("x:code")]
    [InlineData("1:")]
    [InlineData("1:code,")]
    [InlineData("1:code,1:name")]
    public void Columns_that_cannot_be_read_are_refused(string columns) =>
        Assert.Equal("metadata.import_choice_invalid", ImportChoice.Parse(columns, null).Error!.Code);

    [Theory]
    [InlineData("unit")]
    [InlineData("unit:C62")]
    [InlineData("unit:C62:")]
    [InlineData("unit::pcs")]
    [InlineData("unit:C62:pcs", "unit:KGM:PCS")]
    public void Words_that_cannot_be_read_are_refused(params string[] words) =>
        Assert.Equal("metadata.import_choice_invalid", ImportChoice.Parse(null, words).Error!.Code);

    [Fact]
    public void Only_so_many_words_can_be_explained()
    {
        string[] words = [.. Enumerable.Range(0, ImportChoice.MaxWords + 1).Select(number => $"unit:C62:w{number}")];

        Assert.True(ImportChoice.Parse(null, words[1..]).IsSuccess);
        Assert.Equal("metadata.import_choice_invalid", ImportChoice.Parse(null, words).Error!.Code);
    }

    [Theory]
    [InlineData("Satış qiyməti", "prices")]
    [InlineData("Цена", "prices")]
    [InlineData("Alış qiyməti", "prices", "openingStock")]
    [InlineData("Qalıq", "openingStock")]
    [InlineData("Ilość", "openingStock")]
    [InlineData("Borc", "debts")]
    [InlineData("Borcumuz", "debts")]
    [InlineData("Barkod")]
    public void A_column_no_goods_file_takes_is_named_by_the_loads_that_do(string header, params string[] loads) =>
        Assert.Equal(loads, ImportWords.Elsewhere(header));

    /// <summary>A balance in a file of customers is what they owe, more likely than a stock.</summary>
    [Theory]
    [InlineData("Qalıq", "openingStock", "debts")]
    [InlineData("Остаток", "openingStock", "debts")]
    [InlineData("Залишок", "openingStock", "debts")]
    [InlineData("Miqdar", "openingStock")]
    public void A_balance_in_a_file_of_customers_may_be_a_debt(string header, params string[] loads) =>
        Assert.Equal(loads, ImportWords.Elsewhere(header, ofParties: true));
}
