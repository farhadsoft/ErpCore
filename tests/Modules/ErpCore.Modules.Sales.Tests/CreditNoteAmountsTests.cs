using ErpCore.Modules.Catalog.Contracts;
using ErpCore.Modules.Sales.Domain;
using ErpCore.SharedKernel;
using FsCheck;
using FsCheck.Fluent;
using FsCheck.Xunit;

namespace ErpCore.Modules.Sales.Tests;

/// <summary>
/// Two lines at one rate, the first split into the credits a company issues one after another. The second line is never credited: it
/// is what makes a per-rate rounding remainder move between the two document states, the case a single-line scenario cannot see.
/// </summary>
internal sealed record CreditScenario(
    int Quantity,
    int PriceCents,
    int DiscountPercent,
    int SecondQuantity,
    int SecondPriceCents,
    IReadOnlyList<int> Parts)
{
    public decimal Price => PriceCents / 100m;

    public decimal Discount => DiscountPercent;

    public decimal SecondPrice => SecondPriceCents / 100m;
}

public static class CreditGenerators
{
    private static readonly VatPolicy Polish = new(
        "PL",
        VatRoundingMode.PerRateTotals,
        2,
        MidpointRounding.AwayFromZero,
        [new VatRateDto("23", 23m, VatCategory.Taxable, null, new DateOnly(2020, 1, 1), null), new VatRateDto("50", 50m, VatCategory.Taxable, null, new DateOnly(2020, 1, 1), null)]);

    internal static VatPolicy Pl() => Polish;

    internal static Arbitrary<CreditScenario> Scenarios() =>
        (from quantity in Gen.Choose(1, 50)
         from cents in Gen.Choose(1, 100_000)
         from discount in Gen.Choose(0, 50)
         from secondQuantity in Gen.Choose(1, 20)
         from secondCents in Gen.Choose(1, 20_000)
         from count in Gen.Choose(1, Math.Min(7, quantity))
         from weights in Gen.ListOf(Gen.Choose(1, 5), count)
         select new CreditScenario(quantity, cents, discount, secondQuantity, secondCents, Split(quantity, weights))).ToArbitrary();

    /// <summary>Splits a quantity into positive parts in the weights' proportion, then corrects the sum by whole units.</summary>
    private static int[] Split(int quantity, IReadOnlyList<int> weights)
    {
        var total = Math.Max(1, weights.Sum());
        var parts = weights.Select(weight => Math.Max(1, quantity * weight / total)).ToArray();
        var index = 0;
        while (parts.Sum() > quantity)
        {
            if (parts[index] > 1)
            {
                parts[index]--;
            }

            index = (index + 1) % parts.Length;
        }

        index = 0;
        while (parts.Sum() < quantity)
        {
            parts[index]++;
            index = (index + 1) % parts.Length;
        }

        return parts;
    }
}

/// <summary>
/// Q15-A, the difference method: every credit is what the invoice printed before it minus what it printed after it, and a series of
/// credits adds up to the invoice's own totals instead of drifting by a grosz per credit. The plan's example (7 × 1.99 at 23 %,
/// credited one unit at a time) is the pinned fact; the property covers any split of any line.
/// </summary>
public sealed class CreditNoteAmountsTests
{
    private static readonly Currency Pln = new("PLN");

    private static CreditSourceLine Line(decimal quantity, decimal price, decimal discount, string code = "23") =>
        new(Guid.CreateVersion7(), quantity, price, discount, code, VatCategory.Taxable);

    [Fact]
    public void Seven_one_unit_credits_of_the_plan_example_sum_to_the_invoice_vat()
    {
        var line = Line(7m, 1.99m, 0m);
        var credited = new Dictionary<Guid, decimal>();
        var net = 0m;
        var vat = 0m;
        var gross = 0m;

        for (var credit = 1; credit <= 7; credit++)
        {
            var amounts = CreditNoteAmounts.Calculate([line], credited, [new CreditRequest(line.Id, 1m)], CreditGenerators.Pl(), Pln);
            Assert.True(amounts.IsSuccess, amounts.Error?.Message);
            var lineAmount = Assert.Single(amounts.Value.Lines);
            Assert.True(lineAmount.Net >= 0m && lineAmount.Vat >= 0m && lineAmount.Gross >= 0m);
            net += amounts.Value.Totals.Net;
            vat += amounts.Value.Totals.Vat;
            gross += amounts.Value.Totals.Gross;
            credited[line.Id] = credit;
        }

        Assert.Equal(13.93m, net);
        Assert.Equal(3.20m, vat);
        Assert.Equal(17.13m, gross);
    }

    [Fact]
    public void Three_one_unit_credits_at_fifty_percent_sum_to_the_invoices_five()
    {
        var line = Line(3m, 3.33m, 0m, "50");
        var credited = new Dictionary<Guid, decimal>();
        var vat = 0m;

        for (var credit = 1; credit <= 3; credit++)
        {
            var amounts = CreditNoteAmounts.Calculate([line], credited, [new CreditRequest(line.Id, 1m)], CreditGenerators.Pl(), Pln);
            Assert.True(amounts.IsSuccess, amounts.Error?.Message);
            vat += amounts.Value.Totals.Vat;
            credited[line.Id] = credit;
        }

        Assert.Equal(5.00m, vat);
    }

    [Fact]
    public void Crediting_one_of_two_lines_at_one_rate_uses_the_rate_difference_not_the_line_difference()
    {
        // Both lines net 0.11 at 23 %: the rate VAT is round(0.22 * 23 %) = 0.05, and the per-line rounding puts -0.01 on the first.
        // Crediting the second line must take the rate difference (0.05 - 0.03 = 0.02), not its own rounded 0.03.
        var first = Line(1m, 0.11m, 0m);
        var second = Line(1m, 0.11m, 0m);
        var credited = new Dictionary<Guid, decimal>();

        var amounts = CreditNoteAmounts.Calculate(
            [first, second],
            credited,
            [new CreditRequest(second.Id, 1m)],
            CreditGenerators.Pl(),
            Pln);

        Assert.True(amounts.IsSuccess, amounts.Error?.Message);
        Assert.Equal(0.02m, amounts.Value.Totals.Vat);
    }

    [Fact]
    public void A_sole_credited_line_that_held_the_rate_remainder_before_gets_the_rate_difference_not_a_negative_vat()
    {
        // At 8 % the three nets 0.10, 0.07 and 0.10 each round to 0.01 VAT, the rate total of 0.27 rounds to 0.02, and the -0.01
        // remainder lands on the first line (largest net, first by order). With one unit of the first line credited it nets 0.08,
        // the rate total of 0.25 still rounds to 0.02, and the remainder moves to the third line. The first line's own difference is
        // 0.00 - 0.01 = -0.01; the rate's difference is 0.02 - 0.02 = 0.00, and that is what the credit line must carry.
        var policy = new VatPolicy(
            "PL",
            VatRoundingMode.PerRateTotals,
            2,
            MidpointRounding.AwayFromZero,
            [new VatRateDto("8", 8m, VatCategory.Taxable, null, new DateOnly(2020, 1, 1), null)]);
        var remainderHolder = Line(5m, 0.02m, 0m, "8");
        var second = Line(1m, 0.07m, 0m, "8");
        var third = Line(1m, 0.10m, 0m, "8");

        var amounts = CreditNoteAmounts.Calculate(
            [remainderHolder, second, third],
            new Dictionary<Guid, decimal>(),
            [new CreditRequest(remainderHolder.Id, 1m)],
            policy,
            Pln);

        Assert.True(amounts.IsSuccess, amounts.Error?.Message);
        var lineAmount = Assert.Single(amounts.Value.Lines);
        Assert.Equal(0.02m, lineAmount.Net);
        Assert.Equal(0.00m, lineAmount.Vat);
        Assert.Equal(0.02m, lineAmount.Gross);
        Assert.Equal(0.00m, amounts.Value.Totals.Vat);
    }

    [Property(Arbitrary = [typeof(CreditGenerators)])]
    internal bool Any_split_of_a_line_matches_the_recomputed_invoice_at_every_step(CreditScenario scenario)
    {
        var line = Line(scenario.Quantity, scenario.Price, scenario.Discount);
        var untouched = Line(scenario.SecondQuantity, scenario.SecondPrice, 0m);
        var original = new List<CreditSourceLine> { line, untouched };
        var invoice = VatCalculator.Calculate(
            [new LineInput(line.Quantity, line.UnitPrice, line.DiscountPercent, line.VatRateCode),
             new LineInput(untouched.Quantity, untouched.UnitPrice, untouched.DiscountPercent, untouched.VatRateCode)],
            CreditGenerators.Pl(),
            Pln);
        Assert.True(invoice.IsSuccess, invoice.Error?.Message);

        var credited = new Dictionary<Guid, decimal>();
        var creditedQuantity = 0m;
        var net = 0m;
        var vat = 0m;
        var gross = 0m;
        foreach (var part in scenario.Parts)
        {
            var amounts = CreditNoteAmounts.Calculate(
                original,
                credited,
                [new CreditRequest(line.Id, part)],
                CreditGenerators.Pl(),
                Pln);
            Assert.True(amounts.IsSuccess, amounts.Error?.Message);
            var lineAmount = Assert.Single(amounts.Value.Lines);
            Assert.True(lineAmount.Net >= 0m, "a credit's net is never negative");
            Assert.True(lineAmount.Vat >= 0m, "a credit's VAT is never negative");
            Assert.True(lineAmount.Gross >= 0m, "a credit's gross is never negative");

            creditedQuantity += part;
            net += amounts.Value.Totals.Net;
            vat += amounts.Value.Totals.Vat;
            gross += amounts.Value.Totals.Gross;
            credited[line.Id] = creditedQuantity;

            // The invoice minus the credits so far must equal the invoice recomputed without them, after every single step: a
            // rounding remainder that moves between lines hides in the final sum but not here.
            var remainingLines = new List<LineInput>
            {
                new(untouched.Quantity, untouched.UnitPrice, untouched.DiscountPercent, untouched.VatRateCode),
            };
            if (line.Quantity > creditedQuantity)
            {
                remainingLines.Add(new(line.Quantity - creditedQuantity, line.UnitPrice, line.DiscountPercent, line.VatRateCode));
            }
            var remaining = VatCalculator.Calculate(remainingLines, CreditGenerators.Pl(), Pln);
            Assert.True(remaining.IsSuccess, remaining.Error?.Message);
            Assert.Equal(invoice.Value.Net - remaining.Value.Net, net);
            Assert.Equal(invoice.Value.Vat - remaining.Value.Vat, vat);
            Assert.Equal(invoice.Value.Gross - remaining.Value.Gross, gross);
        }

        Assert.Equal(scenario.Quantity, creditedQuantity);
        return true;
    }
}
