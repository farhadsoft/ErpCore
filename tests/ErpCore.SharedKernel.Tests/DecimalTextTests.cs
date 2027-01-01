namespace ErpCore.SharedKernel.Tests;

public sealed class DecimalTextTests
{
    [Theory]
    [InlineData("-1.5", -1.5)]
    [InlineData("2", 2)]
    [InlineData("0.00", 0)]
    [InlineData("50.00", 50)]
    public void The_parser_accepts_a_sign_and_a_decimal_point(string text, decimal expected)
    {
        Assert.True(DecimalText.TryParse(text, out var value));
        Assert.Equal(expected, value);
    }

    [Theory]
    [InlineData("1e3")]
    [InlineData("1,000")]
    [InlineData(" 1")]
    [InlineData(".")]
    [InlineData("")]
    [InlineData(null)]
    public void The_parser_refuses_everything_else(string? text) =>
        Assert.False(DecimalText.TryParse(text, out _));

    [Theory]
    [InlineData("1.50", 1.50)]
    [InlineData("1.5", 1.5)]
    [InlineData("2", 2)]
    [InlineData("-1.5", -1.5)]
    [InlineData("0.00", 0)]
    [InlineData("1.5000", 1.5)]
    public void The_money_parser_accepts_at_most_two_decimals(string text, decimal expected)
    {
        Assert.True(DecimalText.TryParseAmount(text, out var value));
        Assert.Equal(expected, value);
    }

    [Theory]
    [InlineData("1.505")]
    [InlineData("1.005")]
    [InlineData("-0.001")]
    [InlineData("0.009")]
    public void The_money_parser_refuses_a_fraction_of_a_cent(string text) =>
        Assert.False(DecimalText.TryParseAmount(text, out _));

    /// <summary>One mark and three digits after it is a thousand to one person and a fraction to another (decision 217).</summary>
    [Theory]
    [InlineData("1.250", 2, "1250|1.25")]
    [InlineData("1,250", 2, "1250|1.25")]
    [InlineData("+12.500", 2, "12500|12.5")]
    // A fraction of three decimals is no amount of money, and is written with four where four are taken.
    [InlineData("1,005", 2, "1005")]
    [InlineData("1,005", 4, "1005|1.0050")]
    public void A_text_with_two_readings_names_them(string text, int places, string readings) =>
        Assert.Equal(readings.Split('|'), DecimalText.TwoReadings(text, places));

    [Theory]
    [InlineData("0.125")]
    [InlineData("1.25")]
    [InlineData("1.2500")]
    [InlineData("1250.000")]
    [InlineData("1,250.00")]
    [InlineData("-1.250")]
    [InlineData("1250")]
    [InlineData(null)]
    public void A_text_with_one_reading_or_none_is_left_to_the_parser(string? text) =>
        Assert.Null(DecimalText.TwoReadings(text));

    [Fact]
    public void An_amount_is_written_at_two_decimals_whatever_its_scale()
    {
        Assert.Equal("0.00", DecimalText.Amount(0m));
        Assert.Equal("1.10", DecimalText.Amount(1.1m));
        Assert.Equal("50.00", DecimalText.Amount(50m));
        Assert.Equal("-3.50", DecimalText.Amount(-3.5m));
        Assert.Equal("1.10", DecimalText.Amount(1.100m));
    }

    [Fact]
    public void An_amount_with_more_than_two_decimals_is_a_bug_and_never_rounds()
    {
        var exception = Assert.Throws<ArgumentException>(() => DecimalText.Amount(1.005m));
        Assert.Contains("more than 2 decimal places", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void A_unit_price_or_quantity_keeps_its_own_scale()
    {
        Assert.Equal("3.1400", DecimalText.Format(3.1400m));
        Assert.Equal("1.5", DecimalText.Format(1.5m));
        Assert.Equal("0", DecimalText.Format(0m));
        Assert.Equal("7", DecimalText.Format(7m));
    }
}
