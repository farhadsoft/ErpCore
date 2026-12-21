using System.Text.RegularExpressions;

namespace ErpCore.Modules.Identity.Infrastructure;

/// <summary>
/// The ISO 13616 IBAN: a two-letter country code, two check digits and up to 30 letters or digits, 15 to 34 characters in all, whose
/// mod-97 remainder is 1. The per-country length table is not checked: a typo is what the checksum catches, and it catches all
/// single-character errors and most transpositions.
/// </summary>
internal static partial class Iban
{
    /// <summary>Removes spaces and upper-cases, the way a printed IBAN is typed back; null for an empty value.</summary>
    public static string? Normalize(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        return string.Concat(value.Where(character => !char.IsWhiteSpace(character))).ToUpperInvariant();
    }

    /// <summary>True when a normalised value has the IBAN shape and its check digits hold.</summary>
    public static bool IsValid(string normalized)
    {
        ArgumentNullException.ThrowIfNull(normalized);

        if (!Shape().IsMatch(normalized))
        {
            return false;
        }

        // Move the first four characters to the end, read each letter as 10 to 35, and take the remainder digit by digit.
        var remainder = 0;
        foreach (var character in normalized[4..] + normalized[..4])
        {
            var value = char.IsAsciiDigit(character) ? character - '0' : character - 'A' + 10;
            remainder = value < 10 ? ((remainder * 10) + value) % 97 : ((remainder * 100) + value) % 97;
        }

        return remainder == 1;
    }

    [GeneratedRegex("^[A-Z]{2}[0-9]{2}[A-Z0-9]{11,30}$", RegexOptions.CultureInvariant)]
    private static partial Regex Shape();
}
