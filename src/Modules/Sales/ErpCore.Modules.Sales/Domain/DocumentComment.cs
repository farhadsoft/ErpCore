namespace ErpCore.Modules.Sales.Domain;

/// <summary>
/// The free-text comment of an order or invoice: at most <see cref="MaxLength"/> characters, blank means none. It may name
/// people, so it is personal data, and it never reaches the PDF or the email.
/// </summary>
internal static class DocumentComment
{
    public const int MaxLength = 1000;

    public static string? Normalize(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();

    public static bool IsValid(string? text) => Normalize(text) is not { } trimmed || trimmed.Length <= MaxLength;

    /// <summary>
    /// A control character other than the line break and the tab of a comment box. PostgreSQL text cannot hold U+0000, and none
    /// of the others belongs in what a person writes.
    /// </summary>
    public static bool HasControlCharacters(string? text) =>
        Normalize(text) is { } trimmed && trimmed.Any(character => char.IsControl(character) && character is not ('\r' or '\n' or '\t'));
}
