using System.Globalization;
using ErpCore.Modules.Catalog.Contracts;
using ErpCore.SharedKernel;

namespace ErpCore.Modules.Sales.Domain;

/// <summary>
/// The difference method (Q15-A): a credit note is worth what the corrected invoice printed before the credit minus what it prints
/// after it — line by line, and therefore per rate. The same calculator and rounding the invoice used are applied to both sides of
/// the subtraction, so a series of credits adds up to the invoice's own totals instead of drifting by a grosz per credit. The return
/// cost stays the corrected line's unit cost and is not part of this calculation.
/// <para>
/// A credit is one of two kinds. A return takes quantity off a line; a price change (art. 163) keeps the quantity still on
/// the line and lowers its unit price. The "before" state is the line as it stands today: the quantity not yet returned, at the price
/// the latest posted price change left it at, which the caller supplies as the source line's <see cref="CreditSourceLine.UnitPrice"/>.
/// </para>
/// </summary>
internal static class CreditNoteAmounts
{
    /// <summary>
    /// What is wrong with one requested line: the rules <see cref="Calculate"/> refuses with, apart from the sum, so that a caller
    /// can name every wrong line at once (decision 174). <paramref name="source"/> carries the quantity still uncredited and today's
    /// price; <paramref name="again"/> is whether an earlier line of the request named it. Null: nothing is wrong.
    /// </summary>
    public static CreditFault? FaultOf(CreditSourceLine? source, CreditRequest request, bool again)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (source is null)
        {
            return new("sales.line_invalid", "invoiceLineId", "the invoice line cannot be credited any more.");
        }

        // A credit note corrects invoice lines, not products: a line named twice is a wrong request (GH #679). The same product on
        // two lines is two ids, each returned at its own line's price.
        if (again)
        {
            return new("sales.lines_invalid", "invoiceLineId", "the invoice line is corrected twice in one credit note.");
        }

        if (source.Quantity <= 0m || (request.NewUnitPrice is null && (request.Quantity <= 0m || request.Quantity > source.Quantity)))
        {
            var reason = source.Quantity <= 0m
                ? "nothing is left on the invoice line to credit."
                : $"{Text(request.Quantity)} is typed, the quantity is above 0 and at most {Text(source.Quantity)}.";
            return new("sales.credit_exceeds_invoiced", "quantity", reason, request.Quantity, Math.Max(source.Quantity, 0m));
        }

        // The column holds 4 decimals: a finer return would be refunded as typed and stored rounded (ERPCO-971).
        if (request.NewUnitPrice is null && decimal.Round(request.Quantity, 4) != request.Quantity)
        {
            return new("sales.lines_invalid", "quantity", $"{Text(request.Quantity)} is typed, a quantity has at most 4 decimals.", request.Quantity);
        }

        if (request.NewUnitPrice is not { } price)
        {
            return null;
        }

        // A price change applies to everything still on the line and only lowers the price: a rise needs a debit note, which does
        // not exist. The column holds 4 decimals: a finer price would draft, round on save and never post.
        if (request.Quantity != source.Quantity)
        {
            return new("sales.credit_stale", "quantity", "the invoice line no longer has the quantity the credit note names.");
        }

        return price < 0m || price >= source.UnitPrice || decimal.Round(price, 4) != price
            ? new(
                "sales.credit_price_invalid",
                "newUnitPrice",
                $"{Text(price)} is typed, the new unit price is at least 0, below {Text(source.UnitPrice)} and has at most 4 decimals.",
                price,
                source.UnitPrice)
            : null;
    }

    private static string Text(decimal value) => value.ToString("0.############", CultureInfo.InvariantCulture);

    public static Result<CreditAmounts> Calculate(
        IReadOnlyList<CreditSourceLine> original,
        IReadOnlyDictionary<Guid, decimal> creditedBefore,
        IReadOnlyList<CreditRequest> credit,
        VatPolicy policy,
        Currency currency)
    {
        ArgumentNullException.ThrowIfNull(original);
        ArgumentNullException.ThrowIfNull(creditedBefore);
        ArgumentNullException.ThrowIfNull(credit);
        ArgumentNullException.ThrowIfNull(policy);

        if (credit.Count == 0)
        {
            return Fail("sales.lines_invalid", "A credit note corrects at least one line.");
        }

        // What is still on the invoice before this credit, and after it. A line fully credited before, or fully credited now, is
        // simply absent from that side: the calculator refuses a non-positive quantity, and an absent line prints nothing.
        var before = new List<CreditSourceLine>(original.Count);
        foreach (var line in original)
        {
            var remaining = line.Quantity - creditedBefore.GetValueOrDefault(line.Id);
            if (remaining > 0m)
            {
                before.Add(line with { Quantity = remaining });
            }
        }

        var byId = before.ToDictionary(line => line.Id);
        var after = new List<CreditSourceLine>(before.Count);
        var requested = new Dictionary<Guid, decimal>();
        var repriced = new Dictionary<Guid, decimal>();
        foreach (var request in credit)
        {
            var again = requested.ContainsKey(request.Id) || repriced.ContainsKey(request.Id);
            if (FaultOf(byId.GetValueOrDefault(request.Id), request, again) is { } fault)
            {
                return Fail(fault.Code, $"A line of the credit note is refused: {fault.Reason}");
            }

            if (request.NewUnitPrice is { } newPrice)
            {
                repriced[request.Id] = newPrice;
                continue;
            }

            requested[request.Id] = request.Quantity;
        }

        foreach (var line in before)
        {
            var remaining = line.Quantity - requested.GetValueOrDefault(line.Id);
            if (remaining > 0m)
            {
                after.Add(repriced.TryGetValue(line.Id, out var price)
                    ? line with { Quantity = remaining, UnitPrice = price }
                    : line with { Quantity = remaining });
            }
        }

        var beforeTotals = Total(before, policy, currency);
        var afterTotals = after.Count == 0 ? Zero() : Total(after, policy, currency);

        var beforeById = before.Select((line, index) => (line.Id, Value: beforeTotals.Lines[index])).ToDictionary(row => row.Id, row => row.Value);
        var afterById = after.Select((line, index) => (line.Id, Value: afterTotals.Lines[index])).ToDictionary(row => row.Id, row => row.Value);

        var lines = new List<CreditLineAmounts>(credit.Count);
        foreach (var request in credit)
        {
            var source = byId[request.Id];
            var head = beforeById[request.Id];
            var tail = afterById.TryGetValue(request.Id, out var remaining)
                ? remaining
                : new LineTotals(0m, 0m, 0m, source.Category);
            lines.Add(new CreditLineAmounts(
                request.Id,
                request.Quantity,
                source.UnitPrice,
                source.DiscountPercent,
                source.VatRateCode,
                source.Category,
                head.Net - tail.Net,
                head.Vat - tail.Vat,
                head.Gross - tail.Gross,
                request.NewUnitPrice));
        }

        // The rate is authoritative: per-rate rounding can move a grosz between lines of one rate, so each rate's credit VAT is the
        // difference of that rate's VAT in the two document states, and the delta lands on the credited line with the largest net of
        // the rate (the rule VatCalculator applies to a document).
        //
        // Why the delta never leaves a line below zero. A line's net is Round(quantity * price * (1 - discount)) with quantity > 0,
        // price >= 0 and discount in [0, 100], so it never goes up when the quantity or the price goes down; the second state only
        // lowers quantities or prices and drops lines, so each rate's net sum never goes up. The rate's VAT is Round(sum * percent)
        // (PerRateTotals) or a sum of Round(net * percent) (PerLine), and rounding to a fixed number of decimals is monotone under
        // both midpoint modes, so the target below is never negative. After the delta the rate's credited lines add up to exactly that
        // target. With one credited line its VAT is the target, whatever its own difference was: that difference can be negative when
        // the line held the rate's rounding remainder in one state and not in the other, and the delta lifts it back to the target.
        // With several, a line still below zero has a positive donor of the same rate, because the rate's sum is at least zero; the
        // next loop moves the grosz. The guards below hold this at run time instead of in the argument only.
        var targets = new Dictionary<string, decimal>(StringComparer.Ordinal);
        foreach (var code in lines.Select(line => line.VatRateCode).Distinct(StringComparer.Ordinal).ToList())
        {
            var target = before.Where(line => line.VatRateCode == code).Sum(line => beforeById[line.Id].Vat)
                - after.Where(line => line.VatRateCode == code).Sum(line => afterById[line.Id].Vat);
            if (target < 0m)
            {
                throw new InvalidOperationException($"The VAT of rate '{code}' went up between the two invoice states; a credit only lowers it.");
            }

            targets[code] = target;
            var current = lines.Where(line => line.VatRateCode == code).Sum(line => line.Vat);
            var delta = target - current;
            if (delta == 0m)
            {
                continue;
            }

            var index = lines
                .Select((line, index) => (Line: line, Index: index))
                .Where(row => row.Line.VatRateCode == code)
                .OrderByDescending(row => row.Line.Net)
                .ThenBy(row => row.Line.Id)
                .First().Index;
            var adjusted = lines[index];
            lines[index] = adjusted with { Vat = adjusted.Vat + delta, Gross = adjusted.Net + adjusted.Vat + delta };
        }

        // A rate's credit VAT is never negative (the remaining value only goes down), but under per-rate rounding a grosz can
        // move off one credited line onto another and leave the first below zero. A credit note never prints a negative VAT line, so
        // the excess is taken back from the rate's line with the largest VAT; the rate total stays the target.
        foreach (var code in lines.Select(line => line.VatRateCode).Distinct(StringComparer.Ordinal).ToList())
        {
            while (lines.Select((line, index) => (Line: line, Index: index))
                .Where(row => row.Line.VatRateCode == code && row.Line.Vat < 0m)
                .OrderBy(row => row.Line.Vat)
                .FirstOrDefault() is { Line: not null } negative)
            {
                var donor = lines
                    .Select((line, index) => (Line: line, Index: index))
                    .Where(row => row.Line.VatRateCode == code && row.Index != negative.Index)
                    .OrderByDescending(row => row.Line.Vat)
                    .ThenBy(row => row.Line.Id)
                    .First();
                var excess = -negative.Line.Vat;
                lines[negative.Index] = negative.Line with { Vat = 0m, Gross = negative.Line.Net };
                lines[donor.Index] = donor.Line with { Vat = donor.Line.Vat - excess, Gross = donor.Line.Net + donor.Line.Vat - excess };
            }
        }

        if (targets.Any(rate => lines.Where(line => line.VatRateCode == rate.Key).Sum(line => line.Vat) != rate.Value))
        {
            throw new InvalidOperationException("A rate's credit VAT moved off its target while a negative line was evened out.");
        }

        if (lines.Any(line => line.Net < 0m || line.Vat < 0m))
        {
            throw new InvalidOperationException("A credit note line came out negative; the remaining value of an invoice only goes down.");
        }

        var net = lines.Sum(line => line.Net);
        var vat = lines.Sum(line => line.Vat);

        // A credit note takes a number from a legal series when it is posted; one that credits nothing is refused before that.
        if (net + vat == 0m)
        {
            return Fail("sales.credit_zero", "The credit note would credit nothing: the amounts round to 0.00.");
        }

        return Result.Success(new CreditAmounts(
            lines,
            new InvoiceTotals(
                net,
                vat,
                net + vat,
                [.. lines.Select(line => new LineTotals(line.Net, line.Vat, line.Gross, line.Category))],
                [.. lines
                    .GroupBy(line => (line.Category, line.VatRateCode))
                    .Select(group => new VatRateTotal(
                        group.Key.Category,
                        group.Key.VatRateCode,
                        group.Sum(line => line.Net),
                        group.Sum(line => line.Vat)))])));
    }

    private static InvoiceTotals Total(IReadOnlyList<CreditSourceLine> lines, VatPolicy policy, Currency currency)
    {
        var calculated = VatCalculator.Calculate(
            [.. lines.Select(line => new LineInput(
                line.Quantity,
                line.UnitPrice,
                line.DiscountPercent,
                line.VatRateCode,
                line.Category))],
            policy,
            currency);
        if (calculated.IsFailure)
        {
            throw new InvalidOperationException($"The invoice lines stopped being priceable: {calculated.Error!.Message}");
        }

        return calculated.Value;
    }

    private static InvoiceTotals Zero() => new(0m, 0m, 0m, [], []);

    private static Result<CreditAmounts> Fail(string code, string message) =>
        Result.Failure<CreditAmounts>(new Error(code, message));
}

/// <summary>Why one requested line cannot be credited, and which of its fields is at fault.</summary>
internal sealed record CreditFault(string Code, string Field, string Reason, decimal? Typed = null, decimal? Allowed = null);

/// <summary>One corrected invoice line as it stands today, with the quantity still uncredited supplied per call.</summary>
internal sealed record CreditSourceLine(
    Guid Id,
    decimal Quantity,
    decimal UnitPrice,
    decimal DiscountPercent,
    string VatRateCode,
    VatCategory Category);

/// <summary>
/// How much of one invoice line a credit note asks for. A return names a quantity; a price change names the quantity still on the line
/// and the new, lower unit price.
/// </summary>
internal sealed record CreditRequest(Guid Id, decimal Quantity, decimal? NewUnitPrice = null);

/// <summary>One credit-note line's money, derived as the difference the two invoice states produced.</summary>
internal sealed record CreditLineAmounts(
    Guid Id,
    decimal Quantity,
    decimal UnitPrice,
    decimal DiscountPercent,
    string VatRateCode,
    VatCategory Category,
    decimal Net,
    decimal Vat,
    decimal Gross,
    decimal? NewUnitPrice = null);

/// <summary>The credit note's lines and the totals that are their sum.</summary>
internal sealed record CreditAmounts(IReadOnlyList<CreditLineAmounts> Lines, InvoiceTotals Totals);
