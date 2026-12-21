using System.Globalization;

namespace ErpCore.SharedKernel;

/// <summary>
/// The API wire's decimal text: one parser and two formatters shared by every module, so the same value never reaches a
/// client in two shapes. A decimal never crosses the wire as a JSON number, which would lose its last digits on the way
/// through <c>double</c>.
/// </summary>
public static class DecimalText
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
    /// A money amount with 2 decimal places, so <c>0m</c> reaches the wire as
    /// <c>"0.00"</c> and no client has to compare <c>"0"</c> against <c>"0.00"</c>. Never rounds: a value carrying more
    /// precision is a domain bug, and hiding it here would move the defect to the client.
    /// </summary>
    public static string Amount(decimal value) =>
        decimal.Round(value, 2) == value
            ? value.ToString("0.00", CultureInfo.InvariantCulture)
            : throw new ArgumentException($"Amount {value} has more than 2 decimal places", nameof(value));
}
