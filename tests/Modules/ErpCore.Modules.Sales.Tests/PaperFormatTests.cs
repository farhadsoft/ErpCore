using ErpCore.Modules.Sales.Infrastructure.Pdf;

namespace ErpCore.Modules.Sales.Tests;

/// <summary>A document writes numbers and dates as the company's screens do (ADR-0012), with every stored decimal and the currency's code.</summary>
public sealed class PaperFormatTests
{
    /// <summary>The preset of English, saved: a test that compares words across languages pins the figures with it.</summary>
    internal const string English =
        """{"version":1,"number":{"decimal":".","group":","},"money":{"decimals":"auto","currency":"code","position":"before","gap":"space","negative":"minus"},"percent":{"gap":"none"},"date":{"pattern":"yyyy-MM-dd","hours":24}}""";

    [Theory]
    [InlineData("az", "1_234_567,50", "1_234_567,50_AZN", "18%", "05.12.2026")]
    [InlineData("uk", "1_234_567,50", "1_234_567,50_AZN", "18%", "05.12.2026")]
    [InlineData("pl", "1_234_567,50", "1_234_567,50_AZN", "18%", "05.12.2026")]
    [InlineData("de", "1.234.567,50", "1.234.567,50_AZN", "18%", "05.12.2026")]
    [InlineData("en", "1,234,567.50", "AZN_1,234,567.50", "18%", "2026-12-05")]
    public void Without_a_saved_format_the_documents_language_decides(string language, string amount, string money, string percent, string date)
    {
        var format = PaperFormat.For(null, language);

        Assert.Equal(amount, Seen(format.Amount(1234567.5m)));
        Assert.Equal(money, Seen(format.Money(1234567.5m, "AZN")));
        Assert.Equal(percent, format.Percent(18.00m));
        Assert.Equal(date, format.Date(new DateOnly(2026, 12, 5)));
    }

    [Theory]
    [InlineData("minus", "\u22121'234.50AZN")]
    [InlineData("hyphen", "-1'234.50AZN")]
    [InlineData("parentheses", "(1'234.50AZN)")]
    public void The_companys_saved_format_wins_over_the_language(string negative, string expected)
    {
        // Rounding to whole numbers and the currency's sign are choices for screens: a document prints neither.
        var saved = "{\"version\":1,\"number\":{\"decimal\":\".\",\"group\":\"'\"},\"money\":{\"decimals\":0,\"currency\":\"symbol\",\"position\":\"after\",\"gap\":\"none\",\"negative\":\""
            + negative + "\"},\"percent\":{\"gap\":\"space\"},\"date\":{\"pattern\":\"d/M/yy\",\"hours\":24}}";

        var format = PaperFormat.For(saved, "az");

        Assert.Equal(expected, format.Money(-1234.5m, "AZN"));
        Assert.Equal("18.5_%", Seen(format.Percent(18.5m)));
        Assert.Equal("5/12/26", format.Date(new DateOnly(2026, 12, 5)));
    }

    [Theory]
    [InlineData("")]
    [InlineData("not json")]
    [InlineData("[]")]
    [InlineData("""{"number":{"decimal":1,"group":","}}""")]
    [InlineData("""{"number":{"decimal":".","group":","},"money":null}""")]
    public void A_format_that_cannot_be_read_gives_the_languages_own(string saved) =>
        Assert.Equal(PaperFormat.For(null, "az"), PaperFormat.For(saved, "az"));

    [Fact]
    public void Quantities_lose_idle_zeros_and_unit_prices_keep_four_decimals()
    {
        var format = PaperFormat.For(null, "az");

        Assert.Equal("12,5", format.Quantity(12.5000m));
        Assert.Equal("1_000", Seen(format.Quantity(1000.000m)));
        Assert.Equal("\u22120,001", format.Quantity(-0.001m));
        Assert.Equal("0,003", format.UnitAmount(0.0030m));
        Assert.Equal("20,00", format.UnitAmount(20m));
        Assert.Equal("999", format.Quantity(999m));
    }

    private static string Seen(string text) => text.Replace('\u00a0', '_');
}
