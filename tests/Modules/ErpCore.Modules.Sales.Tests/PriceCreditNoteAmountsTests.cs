using ErpCore.Modules.Catalog.Contracts;
using ErpCore.Modules.Sales.Domain;
using ErpCore.SharedKernel;
using FsCheck;
using FsCheck.Fluent;
using FsCheck.Xunit;

namespace ErpCore.Modules.Sales.Tests;

/// <summary>One step of a mixed credit sequence: a return of part of what is left, or a price reduction to a share of the price.</summary>
internal sealed record CreditStep(bool IsPrice, int Weight);

/// <summary>A credited line, an untouched line at the same rate, and a sequence of returns and price changes on the first.</summary>
internal sealed record MixedScenario(
    int Quantity,
    int PriceCents,
    int DiscountPercent,
    int SecondQuantity,
    int SecondPriceCents,
    bool PerLine,
    IReadOnlyList<CreditStep> Steps);

public static class MixedCreditGenerators
{
    private static readonly VatPolicy PerLine = new(
        "DE",
        VatRoundingMode.PerLine,
        2,
        MidpointRounding.AwayFromZero,
        [new VatRateDto("23", 23m, VatCategory.Taxable, null, new DateOnly(2020, 1, 1), null)]);

    internal static VatPolicy Policy(bool perLine) => perLine ? PerLine : CreditGenerators.Pl();

    internal static Arbitrary<MixedScenario> Scenarios() =>
        (from quantity in Gen.Choose(1, 40)
         from cents in Gen.Choose(1, 100_000)
         from discount in Gen.Choose(0, 50)
         from secondQuantity in Gen.Choose(1, 20)
         from secondCents in Gen.Choose(1, 20_000)
         from perLine in Gen.Elements(true, false)
         from count in Gen.Choose(1, 8)
         from steps in Gen.ListOf(
             from isPrice in Gen.Elements(true, false)
             from weight in Gen.Choose(0, 99)
             select new CreditStep(isPrice, weight),
             count)
         select new MixedScenario(quantity, cents, discount, secondQuantity, secondCents, perLine, [.. steps])).ToArbitrary();
}

/// <summary>
/// The price-change kind of credit note. A price change keeps the quantity still on the line and lowers its price; the credit
/// is the line's value before minus its value after, VAT on the difference. Mixed with returns in any order, the credits add up to
/// the invoice's value minus the value left at the end, in both rounding modes, and no credit line is ever negative.
/// </summary>
public sealed class PriceCreditNoteAmountsTests
{
    private static readonly Currency Pln = new("PLN");

    private static CreditSourceLine Line(decimal quantity, decimal price, decimal discount, string code = "23") =>
        new(Guid.CreateVersion7(), quantity, price, discount, code, VatCategory.Taxable);

    [Fact]
    public void A_price_change_credits_the_old_value_minus_the_new_value_with_the_discount()
    {
        // 4 × 10.00 less 10 % is 36.00 net and 8.28 VAT; at 7.50 it is 27.00 and 6.21. The note is the difference: 9.00 and 2.07.
        var line = Line(4m, 10.00m, 10m);

        var amounts = CreditNoteAmounts.Calculate(
            [line],
            new Dictionary<Guid, decimal>(),
            [new CreditRequest(line.Id, 4m, 7.50m)],
            CreditGenerators.Pl(),
            Pln);

        Assert.True(amounts.IsSuccess, amounts.Error?.Message);
        var credited = Assert.Single(amounts.Value.Lines);
        Assert.Equal(9.00m, credited.Net);
        Assert.Equal(2.07m, credited.Vat);
        Assert.Equal(11.07m, credited.Gross);
        Assert.Equal(10.00m, credited.UnitPrice);
        Assert.Equal(7.50m, credited.NewUnitPrice);
    }

    [Fact]
    public void A_credit_that_rounds_to_nothing_is_refused()
    {
        var line = Line(1m, 10.004m, 0m);

        var amounts = CreditNoteAmounts.Calculate(
            [line],
            new Dictionary<Guid, decimal>(),
            [new CreditRequest(line.Id, 1m, 10.001m)],
            CreditGenerators.Pl(),
            Pln);

        Assert.True(amounts.IsFailure);
        Assert.Equal("sales.credit_zero", amounts.Error!.Code);
    }

    [Theory]
    [InlineData("10.00")]
    [InlineData("10.01")]
    [InlineData("-0.01")]
    [InlineData("9.99999")]
    public void A_price_that_does_not_go_down_is_refused(string price)
    {
        var line = Line(2m, 10.00m, 0m);

        var amounts = CreditNoteAmounts.Calculate(
            [line],
            new Dictionary<Guid, decimal>(),
            [new CreditRequest(line.Id, 2m, decimal.Parse(price, System.Globalization.CultureInfo.InvariantCulture))],
            CreditGenerators.Pl(),
            Pln);

        Assert.True(amounts.IsFailure);
        Assert.Equal("sales.credit_price_invalid", amounts.Error!.Code);
    }

    [Fact]
    public void A_price_change_for_another_quantity_than_what_is_left_is_stale()
    {
        var line = Line(5m, 10.00m, 0m);
        var returned = new Dictionary<Guid, decimal> { [line.Id] = 2m };

        var amounts = CreditNoteAmounts.Calculate([line], returned, [new CreditRequest(line.Id, 5m, 8.00m)], CreditGenerators.Pl(), Pln);

        Assert.True(amounts.IsFailure);
        Assert.Equal("sales.credit_stale", amounts.Error!.Code);
    }

    [Fact]
    public void A_price_down_to_zero_credits_everything_left_on_the_line()
    {
        var line = Line(3m, 1.99m, 0m);

        var amounts = CreditNoteAmounts.Calculate(
            [line],
            new Dictionary<Guid, decimal>(),
            [new CreditRequest(line.Id, 3m, 0m)],
            CreditGenerators.Pl(),
            Pln);

        Assert.True(amounts.IsSuccess, amounts.Error?.Message);
        Assert.Equal(5.97m, amounts.Value.Totals.Net);
        Assert.Equal(1.37m, amounts.Value.Totals.Vat);
    }

    [Fact]
    public void Tiny_reductions_on_two_lines_of_one_rate_never_print_a_negative_vat_line()
    {
        // Under per-rate rounding: the rate's VAT falls by at most a grosz, and the per-line rounding of the two states can move
        // that grosz between the lines. Every printed credit line stays at zero or above and the rate total is the difference.
        for (var cents = 1; cents <= 300; cents++)
        {
            var price = cents / 100m + 0.01m;
            var first = Line(1m, price, 0m);
            var second = Line(1m, price, 0m);

            var amounts = CreditNoteAmounts.Calculate(
                [first, second],
                new Dictionary<Guid, decimal>(),
                [new CreditRequest(first.Id, 1m, price - 0.01m), new CreditRequest(second.Id, 1m, price - 0.01m)],
                CreditGenerators.Pl(),
                Pln);

            Assert.True(amounts.IsSuccess, amounts.Error?.Message);
            Assert.All(amounts.Value.Lines, line => Assert.True(line.Vat >= 0m && line.Net >= 0m, $"a negative line at {price}"));
            var before = VatCalculator.Calculate(
                [new LineInput(1m, price, 0m, "23"), new LineInput(1m, price, 0m, "23")], CreditGenerators.Pl(), Pln).Value;
            var after = VatCalculator.Calculate(
                [new LineInput(1m, price - 0.01m, 0m, "23"), new LineInput(1m, price - 0.01m, 0m, "23")], CreditGenerators.Pl(), Pln).Value;
            Assert.Equal(before.Vat - after.Vat, amounts.Value.Totals.Vat);
        }
    }

    [Fact]
    public void A_line_is_returned_or_repriced_once_per_note_not_both()
    {
        var line = Line(4m, 10.00m, 0m);

        var amounts = CreditNoteAmounts.Calculate(
            [line],
            new Dictionary<Guid, decimal>(),
            [new CreditRequest(line.Id, 1m), new CreditRequest(line.Id, 4m, 8.00m)],
            CreditGenerators.Pl(),
            Pln);

        Assert.True(amounts.IsFailure);
        Assert.Equal("sales.lines_invalid", amounts.Error!.Code);
    }

    [Fact]
    public void A_return_naming_one_invoice_line_twice_is_refused() // GH #679: the posting step then threw on the repeated id (500)
    {
        var line = Line(4m, 10.00m, 0m);

        var amounts = CreditNoteAmounts.Calculate(
            [line],
            new Dictionary<Guid, decimal>(),
            [new CreditRequest(line.Id, 1m), new CreditRequest(line.Id, 1m)],
            CreditGenerators.Pl(),
            Pln);

        Assert.True(amounts.IsFailure);
        Assert.Equal("sales.lines_invalid", amounts.Error!.Code);
    }

    [Fact]
    public void A_price_change_naming_one_invoice_line_twice_is_refused()
    {
        var line = Line(4m, 10.00m, 0m);

        var amounts = CreditNoteAmounts.Calculate(
            [line],
            new Dictionary<Guid, decimal>(),
            [new CreditRequest(line.Id, 4m, 8.00m), new CreditRequest(line.Id, 4m, 7.00m)],
            CreditGenerators.Pl(),
            Pln);

        Assert.True(amounts.IsFailure);
        Assert.Equal("sales.lines_invalid", amounts.Error!.Code);
    }

    [Fact]
    public void Two_invoice_lines_of_one_product_at_different_prices_are_each_returned_at_their_own_price()
    {
        var cheap = Line(2m, 10.00m, 0m);
        var dear = Line(2m, 12.00m, 0m);

        var amounts = CreditNoteAmounts.Calculate(
            [cheap, dear],
            new Dictionary<Guid, decimal>(),
            [new CreditRequest(cheap.Id, 1m), new CreditRequest(dear.Id, 1m)],
            CreditGenerators.Pl(),
            Pln);

        Assert.True(amounts.IsSuccess);
        Assert.Equal(2, amounts.Value.Lines.Count);
        Assert.Equal(10.00m, amounts.Value.Lines.Single(l => l.Id == cheap.Id).Net);
        Assert.Equal(12.00m, amounts.Value.Lines.Single(l => l.Id == dear.Id).Net);
        Assert.Equal(22.00m, amounts.Value.Totals.Net);
    }

    [Property(Arbitrary = [typeof(MixedCreditGenerators)])]
    internal bool Returns_and_price_changes_in_any_order_sum_to_the_original_value_minus_the_final_value(MixedScenario scenario)
    {
        var policy = MixedCreditGenerators.Policy(scenario.PerLine);
        var id = Guid.CreateVersion7();
        var untouched = Line(scenario.SecondQuantity, scenario.SecondPriceCents / 100m, 0m);
        decimal quantity = scenario.Quantity;
        var price = scenario.PriceCents / 100m;
        var discount = (decimal)scenario.DiscountPercent;
        var returned = 0m;

        var invoice = Value(quantity, price);
        var net = 0m;
        var vat = 0m;
        var gross = 0m;

        foreach (var step in scenario.Steps)
        {
            var remaining = quantity - returned;
            if (remaining <= 0m)
            {
                break;
            }

            CreditRequest request;
            if (step.IsPrice)
            {
                var lowered = Math.Floor(price * step.Weight) / 100m;
                if (lowered >= price)
                {
                    continue;
                }

                request = new CreditRequest(id, remaining, lowered);
            }
            else
            {
                request = new CreditRequest(id, Math.Max(1m, Math.Floor(remaining * step.Weight / 100m)));
            }

            // The caller's state: the line at the price the latest price change set, the returns so far on the side.
            var amounts = CreditNoteAmounts.Calculate(
                [new CreditSourceLine(id, quantity, price, discount, "23", VatCategory.Taxable), untouched],
                new Dictionary<Guid, decimal> { [id] = returned },
                [request],
                policy,
                Pln);
            if (amounts.IsFailure)
            {
                // A step too small to show at the currency's precision is refused, and rightly so: the invoice is worth the same
                // with and without it.
                Assert.Equal("sales.credit_zero", amounts.Error!.Code);
                var unchanged = Value(quantity - returned, price);
                var refused = request.NewUnitPrice is { } refusedPrice
                    ? Value(quantity - returned, refusedPrice)
                    : Value(quantity - returned - request.Quantity, price);
                Assert.Equal((unchanged.Net, unchanged.Vat), (refused.Net, refused.Vat));
                continue;
            }

            var line = Assert.Single(amounts.Value.Lines);
            Assert.True(line.Net >= 0m && line.Vat >= 0m && line.Gross >= 0m, "a credit line is never negative");

            net += amounts.Value.Totals.Net;
            vat += amounts.Value.Totals.Vat;
            gross += amounts.Value.Totals.Gross;
            if (request.NewUnitPrice is { } newPrice)
            {
                price = newPrice;
            }
            else
            {
                returned += request.Quantity;
            }

            // After every step: the credits so far are exactly the invoice minus what the invoice is worth now. A price note that
            // counted as returned quantity, or a return priced at the invoice's own price, breaks this on the next step.
            var now = Value(quantity - returned, price);
            Assert.Equal(invoice.Net - now.Net, net);
            Assert.Equal(invoice.Vat - now.Vat, vat);
            Assert.Equal(invoice.Gross - now.Gross, gross);
        }

        return true;

        InvoiceTotals Value(decimal left, decimal unitPrice)
        {
            var lines = new List<LineInput> { new(untouched.Quantity, untouched.UnitPrice, 0m, "23") };
            if (left > 0m)
            {
                lines.Add(new LineInput(left, unitPrice, discount, "23"));
            }

            var totals = VatCalculator.Calculate(lines, policy, Pln);
            Assert.True(totals.IsSuccess, totals.Error?.Message);
            return totals.Value;
        }
    }
}
