using System.Globalization;
using ErpCore.Modules.Catalog.Contracts;
using ErpCore.SharedKernel;

namespace ErpCore.Modules.Sales.Domain;

/// <summary>
/// The one place VAT is computed. A line's net is rounded to the policy's decimals; the VAT follows the country's rounding mode:
/// every line's VAT is rounded and summed (<see cref="VatRoundingMode.PerLine"/>), or the net amounts of one rate are summed and the
/// VAT of that sum is rounded once (<see cref="VatRoundingMode.PerRateTotals"/>, Poland). In the second mode the per-line VAT shown
/// is the line's own rounded amount and the remainder lands on the rate's largest line, so the printed lines always add up to the
/// printed rate total.
///
/// Every line also carries its <see cref="VatCategory"/>, taken from the policy's rate. A company that is not a VAT payer
/// (<c>isVatPayer: false</c>) puts every line in <see cref="VatCategory.NotSubject"/> with no VAT, whatever the product's rate is:
/// its supplies are outside the scope of the tax. The categories stay apart in the rate totals, because the forms print them in
/// separate columns (AZ: 18 %, zero, exempt, not subject).
/// </summary>
internal static class VatCalculator
{
    public const int MaxLines = 500;

    /// <summary>The largest amount a line or a document holds: what the money columns, numeric(18,2), keep.</summary>
    public const decimal MaxAmount = 9_999_999_999_999_999.99m;

    /// <summary>The code of the refusal of a line or a total above <see cref="MaxAmount"/>.</summary>
    public const string AmountTooLarge = "sales.amount_too_large";

    public static Result<InvoiceTotals> Calculate(
        IReadOnlyList<LineInput> lines,
        VatPolicy policy,
        Currency currency,
        bool isVatPayer = true)
    {
        ArgumentNullException.ThrowIfNull(lines);
        ArgumentNullException.ThrowIfNull(policy);

        if (Validate(lines) is { } invalid)
        {
            return Result.Failure<InvoiceTotals>(invalid);
        }

        var rates = new VatRate[lines.Count];
        var nets = new decimal[lines.Count];
        for (var index = 0; index < lines.Count; index++)
        {
            var line = lines[index];
            var rate = policy.Rates.FirstOrDefault(candidate => string.Equals(candidate.Code, line.VatRateCode, StringComparison.Ordinal));
            if (rate is null)
            {
                return Result.Failure<InvoiceTotals>(new Error(
                    "sales.vat_rate_unknown",
                    $"No VAT rate '{line.VatRateCode}' is valid on the document's date."));
            }

            var category = line.Category ?? (isVatPayer ? rate.Category : VatCategory.NotSubject);
            rates[index] = new VatRate(rate.Code, category == VatCategory.Taxable ? rate.Percent : 0m, category);
            nets[index] = LineNet(line.Quantity, line.UnitPrice, line.DiscountPercent, policy);
        }

        // Before anything is summed: lines this large overflow their own sum. A net already too large is not multiplied by its rate.
        if (TooLargeLines([.. rates.Select((rate, index) =>
                nets[index] > MaxAmount ? nets[index] : nets[index] + Round(nets[index] * rate.Percent / 100m, policy))]) is { } tooLarge)
        {
            return Result.Failure<InvoiceTotals>(tooLarge);
        }

        var vats = policy.Rounding == VatRoundingMode.PerRateTotals
            ? PerRateTotals(rates, nets, policy)
            : [.. rates.Select((rate, index) => Round(nets[index] * rate.Percent / 100m, policy))];

        var lineTotals = new LineTotals[lines.Count];
        for (var index = 0; index < lines.Count; index++)
        {
            lineTotals[index] = new LineTotals(
                nets[index],
                vats[index],
                nets[index] + vats[index],
                rates[index].Category);
        }

        if (lineTotals.Sum(line => line.Gross) > MaxAmount)
        {
            return Result.Failure<InvoiceTotals>(TotalTooLarge);
        }

        return Result.Success(new InvoiceTotals(
            lineTotals.Sum(line => line.Net),
            lineTotals.Sum(line => line.Vat),
            lineTotals.Sum(line => line.Gross),
            lineTotals,
            [.. Enumerable.Range(0, lines.Count)
                .GroupBy(index => (rates[index].Category, rates[index].Code))
                .Select(group => new VatRateTotal(
                    group.Key.Category,
                    group.Key.Code,
                    group.Sum(index => nets[index]),
                    group.Sum(index => vats[index])))]));
    }

    /// <summary>What a line sells for before VAT, rounded as the policy says; an order's value is counted with it too.</summary>
    public static decimal LineNet(decimal quantity, decimal unitPrice, decimal discountPercent, VatPolicy policy) =>
        Round(quantity * unitPrice * (1m - (discountPercent / 100m)), policy);

    /// <summary>Every line's VAT rounded, then the lines of one rate summed and rounded once; the difference lands on the biggest line.</summary>
    private static decimal[] PerRateTotals(VatRate[] rates, decimal[] nets, VatPolicy policy)
    {
        var vats = new decimal[nets.Length];
        // The category is part of the key: two zero-percent rates (exempt, not subject) round into separate columns of the form.
        foreach (var group in Enumerable.Range(0, nets.Length).GroupBy(index => (rates[index].Category, rates[index].Code)))
        {
            var members = group.ToArray();
            var rateTotal = Round(members.Sum(index => nets[index]) * rates[members[0]].Percent / 100m, policy);
            foreach (var index in members)
            {
                vats[index] = Round(nets[index] * rates[index].Percent / 100m, policy);
            }

            var remainder = rateTotal - members.Sum(index => vats[index]);
            if (remainder != 0m)
            {
                var largest = members.OrderByDescending(index => nets[index]).ThenBy(index => index).First();
                vats[largest] += remainder;
            }
        }

        return vats;
    }

    private static Error? Validate(IReadOnlyList<LineInput> lines)
    {
        if (lines.Count == 0)
        {
            return Invalid("An invoice has at least one line.", "/lines");
        }

        if (lines.Count > MaxLines)
        {
            return TooManyLines;
        }

        for (var index = 0; index < lines.Count; index++)
        {
            var line = lines[index];
            if (line.Quantity <= 0m)
            {
                return Invalid("A quantity is greater than zero.", $"/lines/{index}/quantity");
            }

            if (line.UnitPrice < 0m)
            {
                return Invalid("A unit price is not negative.", $"/lines/{index}/unitPrice");
            }

            if (line.DiscountPercent is < 0m or > 100m)
            {
                return Invalid("A discount is between 0 and 100 percent.", $"/lines/{index}/discountPercent");
            }
        }

        return null;
    }

    /// <summary>The refusal of every line whose amount is above <see cref="MaxAmount"/>, all at once; null when none is.</summary>
    public static Error? TooLargeLines(IReadOnlyList<decimal> amounts)
    {
        var fields = new Dictionary<string, IReadOnlyList<string>>();
        for (var index = 0; index < amounts.Count; index++)
        {
            if (Math.Round(amounts[index], 2, MidpointRounding.AwayFromZero) > MaxAmount)
            {
                fields[$"/lines/{index}/quantity"] =
                    [string.Create(CultureInfo.InvariantCulture, $"Line {index + 1}: quantity times price, with VAT, is above {MaxAmount}. Reduce the quantity or the price.")];
            }
        }

        return fields.Count == 0
            ? null
            : new Error(AmountTooLarge, string.Join(' ', fields.Values.Select(sentences => sentences[0])), fields);
    }

    /// <summary>The refusal of a document whose total is above <see cref="MaxAmount"/>.</summary>
    public static Error TotalTooLarge
    {
        get
        {
            var message = string.Create(
                CultureInfo.InvariantCulture,
                $"The document's total is above {MaxAmount}. Reduce quantities or prices, or split it into two documents.");
            return new(AmountTooLarge, message, new Dictionary<string, IReadOnlyList<string>> { ["/lines"] = [message] });
        }
    }

    private static decimal Round(decimal value, VatPolicy policy) => Math.Round(value, policy.Decimals, policy.Midpoint);

    /// <summary>The refusal of a document with more than <see cref="MaxLines"/> lines.</summary>
    public static Error TooManyLines
    {
        get
        {
            var message = $"A document has at most {MaxLines} lines: split it into two documents.";
            return new("sales.too_many_lines", message, new Dictionary<string, IReadOnlyList<string>> { ["/lines"] = [message] });
        }
    }

    private static Error Invalid(string message, string field) =>
        new("sales.lines_invalid", message, new Dictionary<string, IReadOnlyList<string>> { [field] = [message] });

    private readonly record struct VatRate(string Code, decimal Percent, VatCategory Category);
}

/// <summary>
/// One line as the calculator sees it: quantities and prices in, and the VAT rate it is sold under. <see cref="Category"/> is set
/// only when the category is already a stored fact (a credit note replaying its invoice's lines); otherwise the policy's rate
/// decides it.
/// </summary>
internal sealed record LineInput(
    decimal Quantity,
    decimal UnitPrice,
    decimal DiscountPercent,
    string VatRateCode,
    VatCategory? Category = null);

/// <summary>A line's money, all three derived: gross is always net plus VAT, and it names the VAT category it was computed under.</summary>
internal sealed record LineTotals(decimal Net, decimal Vat, decimal Gross, VatCategory Category);

/// <summary>One rate's share of the document, with its category: the form's per-column totals.</summary>
internal sealed record VatRateTotal(VatCategory Category, string RateCode, decimal Net, decimal Vat);

/// <summary>The document's money, from the lines up, plus the per-rate totals the form prints.</summary>
internal sealed record InvoiceTotals(
    decimal Net,
    decimal Vat,
    decimal Gross,
    IReadOnlyList<LineTotals> Lines,
    IReadOnlyList<VatRateTotal> RateTotals);
