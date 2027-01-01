using ErpCore.Modules.Catalog.Contracts;
using ErpCore.Modules.Sales.Domain;
using ErpCore.SharedKernel;
using FsCheck;
using FsCheck.Fluent;
using FsCheck.Xunit;

namespace ErpCore.Modules.Sales.Tests;

/// <summary>One generated invoice: a handful of lines, each with a quantity, a price, a discount and one of the policy's rates.</summary>
internal sealed record GeneratedInvoice(IReadOnlyList<LineInput> Lines, VatPolicy Policy);

public static class VatGenerators
{
    private static readonly Currency Pln = new("PLN");

    private static readonly VatPolicy Polish = new(
        "PL",
        VatRoundingMode.PerRateTotals,
        2,
        MidpointRounding.AwayFromZero,
        [new VatRateDto("23", 23m, VatCategory.Taxable, null, new DateOnly(2020, 1, 1), null), new VatRateDto("8", 8m, VatCategory.Taxable, null, new DateOnly(2020, 1, 1), null)]);

    private static readonly VatPolicy German = new(
        "DE",
        VatRoundingMode.PerLine,
        2,
        MidpointRounding.AwayFromZero,
        [new VatRateDto("19", 19m, VatCategory.Taxable, null, new DateOnly(2020, 1, 1), null), new VatRateDto("7", 7m, VatCategory.Taxable, null, new DateOnly(2020, 1, 1), null)]);

    private static Gen<decimal> Quantity() =>
        from units in Gen.Choose(0, 10_000)
        from fraction in Gen.Choose(1, 9_999)
        select units + (fraction / 10_000m);

    private static Gen<decimal> Price() =>
        from cents in Gen.Choose(0, 10_000_000)
        select cents / 100m;

    private static Gen<decimal> Discount() =>
        from percent in Gen.Choose(0, 100)
        select (decimal)percent;

    private static Gen<LineInput> Line(VatPolicy policy) =>
        from quantity in Quantity()
        from price in Price()
        from discount in Discount()
        from rate in Gen.Elements(policy.Rates.Select(r => r.Code).ToArray())
        select new LineInput(quantity, price, discount, rate);

    internal static Arbitrary<GeneratedInvoice> Invoices() =>
        (from policy in Gen.Elements(Polish, German)
         from count in Gen.Choose(1, 8)
         from lines in Gen.ListOf(Line(policy), count)
         select new GeneratedInvoice(lines, policy)).ToArbitrary();

    internal static VatPolicy Pl() => Polish;

    internal static VatPolicy De() => German;

    internal static Currency Currency() => Pln;
}

/// <summary>
/// The VAT rules as the one place they are computed: gross is net plus VAT on every line and in the totals, the totals are the sum of
/// the lines, and under the per-rate mode the lines of one rate add up to the VAT of that rate -- which is the Polish rule and the
/// reason the mode exists.
/// </summary>
public sealed class VatCalculatorTests
{
    [Property(Arbitrary = [typeof(VatGenerators)])]
    internal bool Gross_is_net_plus_vat_and_the_totals_are_the_sum_of_the_lines(GeneratedInvoice invoice)
    {
        var totals = VatCalculator.Calculate(invoice.Lines, invoice.Policy, VatGenerators.Currency());

        Assert.True(totals.IsSuccess, totals.Error?.Message);
        foreach (var line in totals.Value.Lines)
        {
            Assert.Equal(line.Net + line.Vat, line.Gross);
        }

        Assert.Equal(totals.Value.Lines.Sum(line => line.Net), totals.Value.Net);
        Assert.Equal(totals.Value.Lines.Sum(line => line.Vat), totals.Value.Vat);
        Assert.Equal(totals.Value.Lines.Sum(line => line.Gross), totals.Value.Gross);
        Assert.Equal(totals.Value.Net + totals.Value.Vat, totals.Value.Gross);
        return true;
    }

    [Property(Arbitrary = [typeof(VatGenerators)])]
    internal bool The_per_rate_mode_rounds_each_rate_once(GeneratedInvoice invoice)
    {
        var totals = VatCalculator.Calculate(invoice.Lines, invoice.Policy, VatGenerators.Currency());
        Assert.True(totals.IsSuccess, totals.Error?.Message);

        if (invoice.Policy.Rounding != VatRoundingMode.PerRateTotals)
        {
            return true;
        }

        var rates = invoice.Policy.Rates.ToDictionary(rate => rate.Code, rate => rate.Percent);
        foreach (var group in Enumerable.Range(0, invoice.Lines.Count).GroupBy(index => invoice.Lines[index].VatRateCode))
        {
            var lines = group.Select(index => totals.Value.Lines[index]).ToList();
            var expected = Math.Round(
                lines.Sum(line => line.Net) * rates[group.Key] / 100m,
                invoice.Policy.Decimals,
                invoice.Policy.Midpoint);
            Assert.Equal(expected, lines.Sum(line => line.Vat));
        }

        return true;
    }

    [Fact]
    public void Poland_rounds_the_rate_and_three_times_twenty_at_23_percent_is_60_13_80_73_80()
    {
        var totals = VatCalculator.Calculate(
            [new LineInput(3m, 20.00m, 0m, "23")],
            VatGenerators.Pl(),
            VatGenerators.Currency());

        Assert.True(totals.IsSuccess, totals.Error?.Message);
        Assert.Equal(60.00m, totals.Value.Net);
        Assert.Equal(13.80m, totals.Value.Vat);
        Assert.Equal(73.80m, totals.Value.Gross);
    }

    [Fact]
    public void Poland_rounds_three_lines_of_0_33_once_per_rate_so_the_vat_is_0_23_not_0_24()
    {
        // 3 x 0.33 is 0.99 and 23 % of 0.99 is 0.2277, rounded once to 0.23. Rounding each line would give 3 x 0.08 = 0.24.
        var totals = VatCalculator.Calculate(
            [new LineInput(1m, 0.33m, 0m, "23"), new LineInput(1m, 0.33m, 0m, "23"), new LineInput(1m, 0.33m, 0m, "23")],
            VatGenerators.Pl(),
            VatGenerators.Currency());

        Assert.True(totals.IsSuccess, totals.Error?.Message);
        Assert.Equal(0.99m, totals.Value.Net);
        Assert.Equal(0.23m, totals.Value.Vat);
        Assert.Equal(0.23m, totals.Value.Lines.Sum(line => line.Vat));
    }

    [Fact]
    public void Germany_rounds_every_line_so_the_same_three_lines_give_0_18_not_0_19()
    {
        // 19 % of 0.33 is 0.0627: each line rounds to 0.06 and three of them are 0.18, while one rounding of 0.99 would be 0.19.
        var totals = VatCalculator.Calculate(
            [new LineInput(1m, 0.33m, 0m, "19"), new LineInput(1m, 0.33m, 0m, "19"), new LineInput(1m, 0.33m, 0m, "19")],
            VatGenerators.De(),
            VatGenerators.Currency());

        Assert.True(totals.IsSuccess, totals.Error?.Message);
        Assert.Equal(0.18m, totals.Value.Vat);
    }

    [Fact]
    public void A_company_that_is_not_a_vat_payer_sells_everything_as_not_subject()
    {
        var totals = VatCalculator.Calculate(
            [new LineInput(1m, 100m, 0m, "23"), new LineInput(1m, 50m, 0m, "8")],
            VatGenerators.Pl(),
            VatGenerators.Currency(),
            isVatPayer: false);

        Assert.True(totals.IsSuccess, totals.Error?.Message);
        Assert.All(totals.Value.Lines, line => Assert.Equal(VatCategory.NotSubject, line.Category));
        Assert.Equal(0m, totals.Value.Vat);
        Assert.Equal(150m, totals.Value.Gross);
        Assert.All(totals.Value.RateTotals, rate => Assert.Equal(VatCategory.NotSubject, rate.Category));
    }

    [Fact]
    public void An_exempt_product_stays_exempt_and_a_not_subject_one_is_its_own_category()
    {
        var totals = VatCalculator.Calculate(
            [new LineInput(1m, 100m, 0m, "zw"), new LineInput(1m, 50m, 0m, "np")],
            ZeroRatePolicy(),
            VatGenerators.Currency());

        Assert.True(totals.IsSuccess, totals.Error?.Message);
        Assert.Equal(VatCategory.Exempt, totals.Value.Lines[0].Category);
        Assert.Equal(VatCategory.NotSubject, totals.Value.Lines[1].Category);
        Assert.Equal(0m, totals.Value.Vat);
    }

    [Fact]
    public void A_not_subject_line_totals_in_its_own_bucket_and_leaves_the_taxable_rates_alone()
    {
        var withoutNotSubject = VatCalculator.Calculate(
            [new LineInput(1m, 100m, 0m, "23"), new LineInput(1m, 50m, 0m, "8")],
            ZeroRatePolicy(),
            VatGenerators.Currency());
        var withNotSubject = VatCalculator.Calculate(
            [new LineInput(1m, 100m, 0m, "23"), new LineInput(1m, 50m, 0m, "8"), new LineInput(1m, 30m, 0m, "np")],
            ZeroRatePolicy(),
            VatGenerators.Currency());

        Assert.True(withoutNotSubject.IsSuccess, withoutNotSubject.Error?.Message);
        Assert.True(withNotSubject.IsSuccess, withNotSubject.Error?.Message);

        var bucket = Assert.Single(withNotSubject.Value.RateTotals, rate => rate.Category == VatCategory.NotSubject);
        Assert.Equal(30m, bucket.Net);
        Assert.Equal(0m, bucket.Vat);

        foreach (var code in new[] { "23", "8" })
        {
            var before = Assert.Single(withoutNotSubject.Value.RateTotals, rate => rate.RateCode == code);
            var after = Assert.Single(withNotSubject.Value.RateTotals, rate => rate.RateCode == code);
            Assert.Equal(before.Vat, after.Vat);
            Assert.Equal(before.Net, after.Net);
        }
    }

    private static VatPolicy ZeroRatePolicy() => new(
        "PL",
        VatRoundingMode.PerRateTotals,
        2,
        MidpointRounding.AwayFromZero,
        [
            new VatRateDto("23", 23m, VatCategory.Taxable, null, new DateOnly(2020, 1, 1), null),
            new VatRateDto("8", 8m, VatCategory.Taxable, null, new DateOnly(2020, 1, 1), null),
            new VatRateDto("zw", 0m, VatCategory.Exempt, null, new DateOnly(2020, 1, 1), null),
            new VatRateDto("np", 0m, VatCategory.NotSubject, null, new DateOnly(2020, 1, 1), null),
        ]);

    [Fact]
    public void A_rate_the_company_switched_off_prices_a_line_exactly_like_an_offered_one()
    {
        // ADR-0009: switching a rate off only gates product edits. A draft or a credit note that already carries the rate must price
        // the same, so the calculator never looks at the flag.
        var offered = VatGenerators.Pl();
        var switchedOff = offered with
        {
            Rates = [.. offered.Rates.Select(rate => rate.Code == "8" ? rate with { IsEnabled = false } : rate)],
        };
        LineInput[] lines = [new LineInput(3m, 20.00m, 0m, "8"), new LineInput(1m, 0.33m, 10m, "23")];

        var before = VatCalculator.Calculate(lines, offered, VatGenerators.Currency());
        var after = VatCalculator.Calculate(lines, switchedOff, VatGenerators.Currency());

        Assert.True(after.IsSuccess, after.Error?.Message);
        Assert.Equal(before.Value.Net, after.Value.Net);
        Assert.Equal(before.Value.Vat, after.Value.Vat);
        Assert.Equal(before.Value.Gross, after.Value.Gross);
        Assert.Equal(before.Value.Lines.Select(line => line.Vat), after.Value.Lines.Select(line => line.Vat));
    }

    [Theory]
    [InlineData("4", "25.00", "0", "100.00")]
    [InlineData("3", "0.335", "0", "1.01")]
    [InlineData("1.5", "10.01", "10", "13.51")]
    [InlineData("0", "25.00", "0", "0")]
    public void One_line_is_worth_what_it_adds_to_a_documents_net(string quantity, string unitPrice, string discount, string net)
    {
        var (pieces, price, percent) = (Number(quantity), Number(unitPrice), Number(discount));

        Assert.Equal(Number(net), VatCalculator.LineNet(pieces, price, percent, VatGenerators.Pl()));
        if (pieces > 0m)
        {
            var totals = VatCalculator.Calculate([new LineInput(pieces, price, percent, "23")], VatGenerators.Pl(), VatGenerators.Currency());
            Assert.Equal(Number(net), totals.Value.Net);
        }

        static decimal Number(string text) => decimal.Parse(text, System.Globalization.CultureInfo.InvariantCulture);
    }

    [Fact]
    public void An_unknown_rate_is_refused()
    {
        var totals = VatCalculator.Calculate([new LineInput(1m, 10m, 0m, "99")], VatGenerators.Pl(), VatGenerators.Currency());

        Assert.Equal("sales.vat_rate_unknown", totals.Error?.Code);
    }

    [Fact]
    public void A_quantity_of_zero_is_refused()
    {
        var totals = VatCalculator.Calculate([new LineInput(0m, 10m, 0m, "23")], VatGenerators.Pl(), VatGenerators.Currency());

        Assert.Equal("sales.lines_invalid", totals.Error?.Code);
    }

    [Fact]
    public void Every_line_above_what_the_books_hold_is_refused_at_once()
    {
        var totals = VatCalculator.Calculate(
            [new LineInput(1m, 10m, 0m, "23"), new LineInput(99_999_999m, 100_000_001m, 0m, "23"), new LineInput(100_000_000m, 100_000_000m, 0m, "23")],
            VatGenerators.Pl(),
            VatGenerators.Currency());

        Assert.Equal("sales.amount_too_large", totals.Error?.Code);
        Assert.Equal(["/lines/1/quantity", "/lines/2/quantity"], totals.Error!.Fields!.Keys);
    }

    [Fact]
    public void A_line_that_fits_only_before_its_VAT_is_refused_with_its_row()
    {
        var totals = VatCalculator.Calculate(
            [new LineInput(1m, 10m, 0m, "23"), new LineInput(90_000_000m, 100_000_000m, 0m, "23")],
            VatGenerators.Pl(),
            VatGenerators.Currency());

        Assert.Equal("sales.amount_too_large", totals.Error?.Code);
        Assert.Equal(["/lines/1/quantity"], totals.Error!.Fields!.Keys);
    }

    [Fact]
    public void A_total_above_what_the_books_hold_is_refused_though_every_line_fits()
    {
        var totals = VatCalculator.Calculate(
            [new LineInput(50_000_000m, 100_000_000m, 0m, "23"), new LineInput(50_000_000m, 100_000_000m, 0m, "23")],
            VatGenerators.Pl(),
            VatGenerators.Currency());

        Assert.Equal("sales.amount_too_large", totals.Error?.Code);
        Assert.Equal(["/lines"], totals.Error!.Fields!.Keys);
    }
}
