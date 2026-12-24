namespace ErpCore.Modules.Catalog.Domain;

/// <summary>The barcode kinds a product may carry.</summary>
internal static class BarcodeKinds
{
    public const string Ean13 = "ean13";

    public const string Ean8 = "ean8";

    public const string Code128 = "code128";

    public static IReadOnlyList<string> All { get; } = [Ean13, Ean8, Code128];

    public static bool Contains(string kind) => All.Contains(kind, StringComparer.Ordinal);
}

/// <summary>
/// Barcode syntax: an EAN-13 is 13 digits whose last one is the check digit an EAN-8 computes over 7; anything else is a free
/// Code 128 string. The check digit is what stops a scanner typo from becoming a second product.
/// </summary>
internal static class Barcodes
{
    /// <summary>The longest code a product may carry; the column holds no more.</summary>
    public const int MaxLength = 64;

    /// <summary>
    /// Whether any product could carry this code: no stored code is empty, longer than the column or holds a NUL, which PostgreSQL
    /// refuses as text. A search checks it first, because a screen asks for any typed text.
    /// </summary>
    public static bool CanBeStored(string code) => code.Length is > 0 and <= MaxLength && !code.Contains('\0');

    public static bool IsValid(string kind, string code) => kind switch
    {
        BarcodeKinds.Ean13 => HasCheckDigit(code, 12),
        BarcodeKinds.Ean8 => HasCheckDigit(code, 7),
        BarcodeKinds.Code128 => code.Length is > 0 and <= MaxLength,
        _ => false,
    };

    /// <summary>The weighted sum: the digit next to the check digit weighs 3, the one before it 1, alternating back.</summary>
    private static bool HasCheckDigit(string code, int dataLength)
    {
        if (code.Length != dataLength + 1 || !code.All(char.IsAsciiDigit))
        {
            return false;
        }

        var sum = 0;
        for (var index = 0; index < dataLength; index++)
        {
            sum += ((dataLength - index) % 2 == 1 ? 3 : 1) * (code[index] - '0');
        }

        return (10 - (sum % 10)) % 10 == code[dataLength] - '0';
    }
}
