using System.Globalization;
using ErpCore.SharedKernel;

namespace ErpCore.Modules.Parties.Domain;

/// <summary>
/// The tax ID formats the first four markets use. A value is normalized before it is stored (spaces, dots and dashes removed, letters
/// uppercased, a country prefix handled per country), and the checksum is verified where the country defines one: a Polish NIP, a
/// Ukrainian EDRPOU or РНОКПП, an Azerbaijani VÖEN and a German USt-IdNr. Any other country accepts up to 20 characters and no
/// checksum, because guessing a foreign format is worse than storing what the customer wrote.
/// </summary>
internal static class TaxIds
{
    public static Result<string?> Normalize(string country, PartyKind kind, string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return Result.Success<string?>(null);
        }

        var compact = Compact(raw);
        string? stored = country switch
        {
            "PL" => PolishNip(compact),
            "UA" => Ukrainian(compact, kind),
            "AZ" => TenDigits(compact) ? compact : null,
            "DE" => GermanVat(compact),
            _ => compact.Length <= 20 ? compact : null,
        };

        return stored is null
            ? Result.Failure<string?>(new Error(
                "parties.tax_id_invalid",
                $"'{raw}' is not a valid tax ID for {country}.",
                new Dictionary<string, IReadOnlyList<string>>
                {
                    ["/taxId"] = [$"'{raw}' is not a valid tax ID for {country}."],
                }))
            : Result.Success<string?>(stored);
    }

    /// <summary>How many digits a tax ID written with digits only has; null for a country whose format is not known here.</summary>
    public static int? Digits(string country, PartyKind kind) => country switch
    {
        "PL" or "AZ" => 10,
        "UA" => kind == PartyKind.Legal ? 8 : 10,
        "DE" => 9,
        _ => null,
    };

    /// <summary>
    /// The ways <see cref="Normalize"/> can have stored a tax ID whose country is not known: as it is, without the Polish prefix and with
    /// the German one. Empty when there is no tax ID in the text, a dash for one.
    /// </summary>
    public static IReadOnlyList<string> StoredForms(string? raw)
    {
        var compact = Compact(raw ?? string.Empty);
        return compact.Length switch
        {
            0 => [],
            9 when AllDigits(compact) => [compact, "DE" + compact],
            12 when compact.StartsWith("PL", StringComparison.Ordinal) => [compact, compact[2..]],
            _ => [compact],
        };
    }

    private static string Compact(string raw) => new string(raw.Where(character =>
        !char.IsWhiteSpace(character) && character is not '-' and not '.').ToArray()).ToUpperInvariant();

    /// <summary>10 digits, weights 6 5 7 2 3 4 5 6 7; the remainder is the tenth digit and 10 is impossible.</summary>
    private static string? PolishNip(string value)
    {
        var digits = value.StartsWith("PL", StringComparison.Ordinal) ? value[2..] : value;
        if (digits.Length != 10 || !AllDigits(digits))
        {
            return null;
        }

        int[] weights = [6, 5, 7, 2, 3, 4, 5, 6, 7];
        var sum = 0;
        for (var index = 0; index < 9; index++)
        {
            sum += (digits[index] - '0') * weights[index];
        }

        var check = sum % 11;
        return check != 10 && check == digits[9] - '0' ? digits : null;
    }

    /// <summary>Legal entities are 8-digit EDRPOU, individuals are 10-digit РНОКПП; both carry a check digit.</summary>
    private static string? Ukrainian(string value, PartyKind kind)
    {
        if (!AllDigits(value))
        {
            return null;
        }

        return kind == PartyKind.Legal
            ? value.Length == 8 && Edrpou(value) ? value : null
            : value.Length == 10 && Rnokpp(value) ? value : null;
    }

    /// <summary>
    /// EDRPOU: the first seven digits against weights 1..7 (or 7 1 2 3 4 5 6 for codes between 30000000 and 60000000); a remainder of
    /// 10 repeats with every weight raised by 2, and a second 10 means the check digit is 0.
    /// </summary>
    private static bool Edrpou(string digits)
    {
        var value = int.Parse(digits, CultureInfo.InvariantCulture);
        int[] weights = value is >= 30000000 and <= 60000000
            ? [7, 1, 2, 3, 4, 5, 6]
            : [1, 2, 3, 4, 5, 6, 7];

        var check = Check(digits, weights);
        if (check == 10)
        {
            check = Check(digits, [.. weights.Select(weight => weight + 2)]);
            if (check == 10)
            {
                check = 0;
            }
        }

        return check == digits[7] - '0';
    }

    /// <summary>РНОКПП: weights -1 5 7 9 4 6 10 5 7, and the check digit is the remainder taken again modulo 10.</summary>
    private static bool Rnokpp(string digits)
    {
        int[] weights = [-1, 5, 7, 9, 4, 6, 10, 5, 7];
        var sum = 0;
        for (var index = 0; index < 9; index++)
        {
            sum += (digits[index] - '0') * weights[index];
        }

        // C# keeps the sign of the dividend: a negative sum must still give a digit 0..9.
        var check = ((sum % 11) + 11) % 11 % 10;
        return check == digits[9] - '0';
    }

    private static int Check(string digits, int[] weights)
    {
        var sum = 0;
        for (var index = 0; index < weights.Length; index++)
        {
            sum += (digits[index] - '0') * weights[index];
        }

        return sum % 11;
    }

    /// <summary>An optional DE prefix, nine digits, stored with the prefix.</summary>
    private static string? GermanVat(string value)
    {
        var digits = value.StartsWith("DE", StringComparison.Ordinal) ? value[2..] : value;
        return digits.Length == 9 && AllDigits(digits) ? "DE" + digits : null;
    }

    private static bool TenDigits(string value) => value.Length == 10 && AllDigits(value);

    private static bool AllDigits(string value) => value.All(char.IsAsciiDigit);
}
