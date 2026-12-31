using ErpCore.SharedKernel;

namespace ErpCore.Infrastructure.Import;

/// <summary>
/// A spreadsheet that opens a CSV reads the code 00001 as the number 1 and saves it so. A code of digits only that the company does not
/// have may be one that lost its zeros (ERPCO-957). It is named in the refusal and never loaded: 1 and 00001 can be two products. So a
/// number that fits a code of the company as it is, and another with zeros before it, is refused too (<see cref="TwoWays"/>).
/// </summary>
public static class ImportLostZeros
{
    /// <summary>The longest code looked for: that of a GTIN barcode.</summary>
    public const int LongestCode = 14;

    /// <summary>How many codes a refusal names.</summary>
    private const int Named = 3;

    /// <summary>The code with one zero before it, with two and so on; nothing for a code that cannot have lost any.</summary>
    public static IEnumerable<string> Candidates(string code)
    {
        ArgumentNullException.ThrowIfNull(code);
        return code.Length == 0 || code[0] == '0' || !code.All(char.IsAsciiDigit)
            ? []
            : Enumerable.Range(code.Length + 1, Math.Max(0, LongestCode - code.Length)).Select(length => code.PadLeft(length, '0'));
    }

    /// <summary>The codes of the company the cell may have held, shortest first; null when there is none.</summary>
    public static IReadOnlyList<string>? Meant(string code, Func<string, bool> exists)
    {
        string[] found = [.. Candidates(code).Where(exists).Take(Named)];
        return found.Length > 0 ? found : null;
    }

    /// <summary>The refusal of a number that is a code of the company as it is and may be one of <paramref name="meant"/> as well.</summary>
    public static Error TwoWays(string code, IReadOnlyList<string> meant)
    {
        ArgumentNullException.ThrowIfNull(meant);
        return new Error(
            "metadata.import_code_two_ways",
            $"The cell holds the number {code}, and a number loses the zeros it starts with: it may be the code {code} or {string.Join(" or ", meant)}. "
            + "Format this column as text and write the code again.");
    }
}
