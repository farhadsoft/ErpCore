using System.Globalization;
using System.Text.RegularExpressions;

namespace ErpCore.SharedKernel;

/// <summary>
/// The API wire's decimal text: one parser and two formatters shared by every module, so the same value never reaches a
/// client in two shapes. A decimal never crosses the wire as a JSON number, which would lose its last digits on the way
/// through <c>double</c>.
/// </summary>
public static partial class DecimalText
{
    /// <summary>
    /// A string, invariant culture, a leading sign and a decimal point: no thousands separator and no exponent.
    /// </summary>
    public static bool TryParse(string? text, out decimal value) =>
        decimal.TryParse(
            text,
            NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint,
            CultureInfo.InvariantCulture,
            out value);

    /// <summary>
    /// A unit price, a unit cost, a quantity or a rate: the value keeps its own scale, as stored. Never a money amount —
    /// use <see cref="Amount"/> there.
    /// </summary>
    public static string Format(decimal value) => value.ToString(CultureInfo.InvariantCulture);

    /// <summary>
    /// A money amount from the wire: a plain decimal string carrying at most 2 decimal places. A third decimal is refused here
    /// rather than silently rounded by the database — <c>"1.505"</c> compared as 1.505 but stored as 1.51 is a changed amount, and a
    /// credit limit stored with more precision would later make <see cref="Amount"/> throw on read.
    /// </summary>
    public static bool TryParseAmount(string? text, out decimal value)
    {
        if (!TryParse(text, out value))
        {
            return false;
        }

        return decimal.Round(value, 2) == value;
    }

    /// <summary>
    /// The two things "1.250" or "1,250" can mean, for a refusal to offer: 1250 to whoever leaves the decimals out of 1.250,00 or
    /// 1,250.00, and one and a quarter as a plain decimal. Null for every other text. Such a number is money typed by a person and
    /// is refused, not guessed (decision 217). The fraction is offered only where <paramref name="places"/> decimals hold it,
    /// and is written so that it is not refused in its turn.
    /// </summary>
    public static IReadOnlyList<string>? TwoReadings(string? text, int places = 2)
    {
        if (text is null || !OneMarkThreeDigits().IsMatch(text))
        {
            return null;
        }

        var digits = text.TrimStart('+');
        var whole = string.Concat(digits.Where(char.IsAsciiDigit));
        var fraction = decimal.Parse(digits.Replace(',', '.'), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture);
        if (decimal.Round(fraction, 2) == fraction)
        {
            return [whole, fraction.ToString("0.##", CultureInfo.InvariantCulture)];
        }

        // Three decimals would be the same two readings again: four say which one is meant.
        return places >= 4 ? [whole, fraction.ToString("0.0000", CultureInfo.InvariantCulture)] : [whole];
    }

    [GeneratedRegex(@"^\+?[1-9][0-9]{0,2}[.,][0-9]{3}\z", RegexOptions.CultureInvariant)]
    private static partial Regex OneMarkThreeDigits();

    /// <summary>
    /// A money amount with 2 decimal places, so <c>0m</c> reaches the wire as
    /// <c>"0.00"</c> and no client has to compare <c>"0"</c> against <c>"0.00"</c>. Never rounds: a value carrying more
    /// precision is a domain bug, and hiding it here would move the defect to the client.
    /// </summary>
    public static string Amount(decimal value) =>
        decimal.Round(value, 2) == value
            ? value.ToString("0.00", CultureInfo.InvariantCulture)
            : throw new ArgumentException($"Amount {value} has more than 2 decimal places", nameof(value));
}
