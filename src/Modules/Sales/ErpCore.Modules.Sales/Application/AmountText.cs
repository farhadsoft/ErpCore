using System.Globalization;
using System.Text.RegularExpressions;

namespace ErpCore.Modules.Sales.Application;

/// <summary>
/// A search text that is an amount of money and nothing else. It may be typed as any country writes it: <c>1250,4</c>,
/// <c>1 250,40</c>, <c>1.250,40</c> or <c>1,250.40</c>. Money has two decimals, so <c>1.250</c> is 1250.
/// </summary>
internal static partial class AmountText
{
    public static decimal? Read(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var match = Form().Match(text.Trim());
        if (!match.Success)
        {
            return null;
        }

        var whole = string.Concat(match.Groups["whole"].Value.Where(char.IsAsciiDigit));
        return decimal.Parse($"{whole}.{match.Groups["part"].Value}0", NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture);
    }

    // Digits alone, or groups of three behind one and the same sign; the decimal sign is never the one between the groups.
    [GeneratedRegex(@"\A(?<whole>[0-9]{1,15}|[0-9]{1,3}(?:(?<sign>[.,\s])[0-9]{3})(?:\k<sign>[0-9]{3}){0,3})(?:(?!\k<sign>)[.,](?<part>[0-9]{1,2}))?\z", RegexOptions.CultureInvariant)]
    private static partial Regex Form();
}
