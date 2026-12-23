using System.Globalization;
using System.Text;
using ErpCore.SharedKernel;

namespace ErpCore.Modules.Numbering.Domain;

/// <summary>What a catalog code format may contain, and how a number is written in it.</summary>
internal static class CodeFormatRules
{
    public const int MaxPrefixLength = 16;

    /// <summary>
    /// The longest text that is normalized. One character of normal form C is written with at most four, so every prefix of
    /// <see cref="MaxPrefixLength"/> characters fits.
    /// </summary>
    public const int MaxRawPrefixLength = 4 * MaxPrefixLength;

    public const int MaxDigits = 9;

    public const long MaxStartValue = 999_999_999;

    /// <summary>The year of the counter row of a format without a year part.</summary>
    public const int NoYear = 0;

    private const string PrefixMessage =
        "A prefix is at most 16 characters: letters, digits and - _ . / only, starting with a letter or a digit.";

    /// <summary>
    /// The prefix in Unicode normal form C, or <c>numbering.prefix_invalid</c>. Only letters and decimal digits of any script and
    /// <c>- _ . /</c> pass, so no space, control or format character (a bidirectional override, a zero-width joiner) can hide in a code.
    /// </summary>
    public static Result<string> NormalizePrefix(string? prefix)
    {
        // The time Normalize takes grows with the square of a run of combining marks, so a long text is refused before it. It throws
        // on a lone surrogate, so malformed text is refused before it too.
        if (prefix is null || prefix.Length > MaxRawPrefixLength || HasLoneSurrogate(prefix))
        {
            return Result.Failure<string>(Invalid("prefix", PrefixMessage));
        }

        var normalized = prefix.Normalize(NormalizationForm.FormC);
        var first = true;
        foreach (var rune in normalized.EnumerateRunes())
        {
            var letterOrDigit = Rune.IsLetter(rune) || Rune.IsDigit(rune);
            if (!letterOrDigit && (first || rune.Value is not ('-' or '_' or '.' or '/')))
            {
                return Result.Failure<string>(Invalid("prefix", PrefixMessage));
            }

            first = false;
        }

        return normalized.Length > MaxPrefixLength
            ? Result.Failure<string>(Invalid("prefix", PrefixMessage))
            : Result.Success(normalized);
    }

    public static Error? ValidateDigits(int digits) =>
        digits is < 1 or > MaxDigits ? Invalid("digits", "The number of digits is between 1 and 9.") : null;

    public static Error? ValidateStart(long startValue) =>
        startValue is < 1 or > MaxStartValue ? Invalid("start", "The start number is between 1 and 999999999.", "startValue") : null;

    /// <summary>What every code of the format starts with: the prefix, and <c>yyyy-</c> after it when the format has a year part.</summary>
    public static string Stem(string prefix, bool yearPart, int year) =>
        yearPart ? string.Create(CultureInfo.InvariantCulture, $"{prefix}{year:D4}-") : prefix;

    public static string Render(string stem, int digits, long value) =>
        stem + value.ToString("D" + digits.ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);

    /// <summary>
    /// The typed number the count may jump to: <paramref name="highest"/>, but never above the largest number of
    /// <paramref name="digits"/> digits. Without the limit one typed code with more digits would make every later code as long.
    /// </summary>
    public static long CapTyped(long highest, int digits)
    {
        var limit = 1L;
        for (var i = 0; i < digits; i++)
        {
            limit *= 10;
        }

        return Math.Clamp(highest, 0, limit - 1);
    }

    private static bool HasLoneSurrogate(string text)
    {
        for (var i = 0; i < text.Length; i++)
        {
            if (char.IsSurrogatePair(text, i))
            {
                i++;
            }
            else if (char.IsSurrogate(text[i]))
            {
                return true;
            }
        }

        return false;
    }

    private static Error Invalid(string name, string message, string? field = null) =>
        new($"numbering.{name}_invalid", message, new Dictionary<string, IReadOnlyList<string>> { ["/" + (field ?? name)] = [message] });
}
