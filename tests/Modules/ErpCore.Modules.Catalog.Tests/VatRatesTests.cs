using ErpCore.Modules.Catalog.Contracts;
using ErpCore.Modules.Catalog.Domain;

namespace ErpCore.Modules.Catalog.Tests;

/// <summary>The static VAT table: the codes of each country, their validity window and the exempt rate of Poland.</summary>
public sealed partial class VatRatesTests
{
    private static readonly string[] Countries = ["AZ", "PL", "UA", "DE"];

    [Fact]
    public void Poland_has_six_rates_including_the_exempt_and_not_subject_ones()
    {
        var rates = VatRates.For("PL", new DateOnly(2026, 1, 1));

        Assert.Equal(["23", "8", "5", "0", "zw", "np"], rates.Select(rate => rate.Code));
        Assert.Equal(VatCategory.Exempt, rates.Single(rate => rate.Code == "zw").Category);
        Assert.Equal(0m, rates.Single(rate => rate.Code == "zw").Percent);
        Assert.Equal(VatCategory.NotSubject, rates.Single(rate => rate.Code == "np").Category);
        Assert.Equal(0m, rates.Single(rate => rate.Code == "np").Percent);
        Assert.Equal(VatCategory.Taxable, rates.Single(rate => rate.Code == "23").Category);
    }

    [Fact]
    public void Azerbaijan_names_the_four_columns_of_its_form()
    {
        var rates = VatRates.For("AZ", new DateOnly(2026, 1, 1));

        Assert.Equal(["18", "0", "zw", "np"], rates.Select(rate => rate.Code));
        Assert.Equal("ƏDV 18%", rates.Single(rate => rate.Code == "18").Label);
        Assert.Equal("ƏDV-yə «0» (sıfır) dərəcə ilə cəlb olunan", rates.Single(rate => rate.Code == "0").Label);
        Assert.Equal("ƏDV-dən azad olunan", rates.Single(rate => rate.Code == "zw").Label);
        Assert.Equal(VatCategory.Exempt, rates.Single(rate => rate.Code == "zw").Category);
        Assert.Equal("ƏDV-yə cəlb olunmayan", rates.Single(rate => rate.Code == "np").Label);
        Assert.Equal(VatCategory.NotSubject, rates.Single(rate => rate.Code == "np").Category);
    }

    [Fact]
    public void No_vat_label_uses_an_interest_word()
    {
        // Owner rule (2026-12-10): "faiz" and "відсоток" are refused in every sense, so a label writes "%" instead.
        // Only the AZ rows carry labels today; the check covers every country so a future label is held to the same rule.
        var labels = Countries
            .SelectMany(country => VatRates.For(country, new DateOnly(2026, 1, 1)))
            .Select(rate => rate.Label)
            .OfType<string>()
            .ToArray();

        Assert.NotEmpty(labels);
        Assert.DoesNotContain(labels, label => InterestWord().IsMatch(label));
    }

    [System.Text.RegularExpressions.GeneratedRegex(@"(?<!\p{L})(?:faiz|відсот|процент|odsetk|zins|interest)\p{L}*", System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant)]
    private static partial System.Text.RegularExpressions.Regex InterestWord();

    [Theory]
    [InlineData("UA")]
    [InlineData("DE")]
    public void A_country_without_an_exempt_rate_gets_no_not_subject_rate_either(string country)
    {
        var rates = VatRates.For(country, new DateOnly(2026, 1, 1));

        Assert.DoesNotContain(rates, rate => rate.Category is VatCategory.Exempt or VatCategory.NotSubject);
    }

    [Fact]
    public void Germany_has_nineteen_percent_on_2026_01_01() =>
        Assert.Equal(19m, VatRates.Find("DE", "19", new DateOnly(2026, 1, 1))?.Percent);

    [Fact]
    public void Ukraine_has_twenty_percent() =>
        Assert.Equal(20m, VatRates.Find("UA", "20", new DateOnly(2026, 1, 1))?.Percent);

    [Theory]
    [InlineData("UA", "7", 7)]
    [InlineData("UA", "0", 0)]
    [InlineData("DE", "7", 7)]
    [InlineData("DE", "0", 0)]
    public void Ukraine_and_Germany_have_their_reduced_and_zero_rates(string country, string code, int percent)
    {
        var rate = VatRates.Find(country, code, new DateOnly(2026, 1, 1));

        Assert.NotNull(rate);
        Assert.Equal(percent, rate.Percent);
        Assert.Equal(VatCategory.Taxable, rate.Category);
    }

    [Fact]
    public void A_rate_becomes_valid_on_its_first_day_and_not_before() =>
        Assert.Null(VatRates.Find("DE", "19", new DateOnly(2020, 12, 31)));

    [Fact]
    public void An_unknown_code_is_null() =>
        Assert.Null(VatRates.Find("PL", "19", new DateOnly(2026, 1, 1)));

    [Fact]
    public void An_unknown_country_has_no_rates() =>
        Assert.Empty(VatRates.For("FR", new DateOnly(2026, 1, 1)));
}

/// <summary>The one rounding rule: Poland rounds the totals of a rate, every other country rounds each line.</summary>
public sealed class VatRoundingTests
{
    [Fact]
    public void Poland_rounds_the_totals_of_each_rate() =>
        Assert.Equal(VatRoundingMode.PerRateTotals, VatRounding.For("PL"));

    [Theory]
    [InlineData("DE")]
    [InlineData("UA")]
    [InlineData("AZ")]
    public void Every_other_country_rounds_each_line(string country) =>
        Assert.Equal(VatRoundingMode.PerLine, VatRounding.For(country));

    [Fact]
    public void The_rule_is_two_decimals_away_from_zero()
    {
        Assert.Equal(2, VatRounding.Decimals);
        Assert.Equal(MidpointRounding.AwayFromZero, VatRounding.Midpoint);
    }
}

/// <summary>The EAN check digit: a scanner typo must not become a second product.</summary>
public sealed class BarcodesTests
{
    [Fact]
    public void A_correct_ean13_is_valid() =>
        Assert.True(Barcodes.IsValid(BarcodeKinds.Ean13, "4006381333931"));

    [Fact]
    public void An_ean13_with_a_wrong_check_digit_is_invalid() =>
        Assert.False(Barcodes.IsValid(BarcodeKinds.Ean13, "4006381333932"));

    [Fact]
    public void A_correct_ean8_is_valid()
    {
        // 96385074: weights 3,1,3,1,3,1,3 over 9638507 give 76, so the check digit is 4.
        Assert.True(Barcodes.IsValid(BarcodeKinds.Ean8, "96385074"));
        Assert.False(Barcodes.IsValid(BarcodeKinds.Ean8, "96385073"));
    }

    [Fact]
    public void An_ean13_of_the_wrong_length_is_invalid() =>
        Assert.False(Barcodes.IsValid(BarcodeKinds.Ean13, "400638133393"));

    [Fact]
    public void A_code128_is_any_short_non_empty_string()
    {
        Assert.True(Barcodes.IsValid(BarcodeKinds.Code128, "ABC-123"));
        Assert.False(Barcodes.IsValid(BarcodeKinds.Code128, ""));
        Assert.False(Barcodes.IsValid(BarcodeKinds.Code128, new string('A', 65)));
    }

    [Fact]
    public void An_unknown_kind_is_invalid() =>
        Assert.False(Barcodes.IsValid("qr", "4006381333931"));
}

/// <summary>The units a product may be sold in: the UN/ECE codes, and nothing else.</summary>
public sealed class UnitsOfMeasureTests
{
    [Fact]
    public void The_list_is_every_unit_code_in_the_order_of_the_form() =>
        Assert.Equal(["C62", "KGM", "GRM", "LTR", "MTR", "MTK", "HUR", "DAY", "SET", "KMT", "XBX", "XPK", "XRO"], UnitsOfMeasure.Codes);

    [Fact]
    public void A_code_outside_the_list_is_refused()
    {
        Assert.True(UnitsOfMeasure.Contains("C62"));
        Assert.False(UnitsOfMeasure.Contains("c62"));
    }
}
