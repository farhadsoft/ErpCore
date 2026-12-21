using System.Text.RegularExpressions;

namespace ErpCore.Modules.Ai.Application;

/// <summary>
/// Masks what looks like personal or secret data in the admin's instruction before it leaves the server (Design 5): URLs
/// with credentials, e-mail addresses, IBAN-like account codes, phone numbers (with <c>+994</c> and local Azerbaijani formats) and
/// digit runs of nine or more (tax ids such as a ten-digit VÖEN). Best effort: the panel still says not to paste customer data.
/// Field names, ordinary words and short numbers stay as they are.
/// </summary>
internal static partial class InstructionMasker
{
    public static string Mask(string instruction)
    {
        ArgumentNullException.ThrowIfNull(instruction);

        var masked = CredentialUrl().Replace(instruction, "[url]");
        masked = Email().Replace(masked, "[email]");
        masked = Iban().Replace(masked, "[iban]");
        masked = InternationalPhone().Replace(masked, "[phone]");
        masked = LocalPhone().Replace(masked, "[phone]");
        return LongDigitRun().Replace(masked, "[number]");
    }

    [GeneratedRegex(@"\b[A-Za-z][A-Za-z0-9+.\-]*://[^\s/@:]+:[^\s/@]*@\S+")]
    private static partial Regex CredentialUrl();

    [GeneratedRegex(@"[\p{L}\p{N}._%+\-]+@[\p{L}\p{N}\-]+(?:\.[\p{L}\p{N}\-]+)*\.\p{L}{2,}")]
    private static partial Regex Email();

    // Two letters, two check digits, then 10 to 30 letters or digits, optionally in groups of four (AZ21 NABZ 0000 0000 1370 1000 1944).
    [GeneratedRegex(@"\b[A-Z]{2}\d{2}(?:[ ]?[A-Z0-9]){10,30}\b")]
    private static partial Regex Iban();

    // +994 50 123 45 67, +994501234567, 00994 (50) 123-45-67, +49 30 1234567: a + or 00, then at least eight more digits.
    [GeneratedRegex(@"(?<![\w+])(?:\+|00)\d(?:[\s().\-]*\d){7,}")]
    private static partial Regex InternationalPhone();

    // 050 123 45 67, (050) 123-45-67, 0501234567.
    [GeneratedRegex(@"(?<![\w(])\(?0\d{2}\)?[\s.\-]?\d{3}[\s.\-]?\d{2}[\s.\-]?\d{2}(?!\w)")]
    private static partial Regex LocalPhone();

    [GeneratedRegex(@"(?<!\d)\d{9,}(?!\d)")]
    private static partial Regex LongDigitRun();
}
