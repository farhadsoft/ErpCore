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
}
