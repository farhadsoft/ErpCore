namespace ErpCore.Infrastructure.Import;

/// <summary>How an import compares names and headers that people typed.</summary>
public static class ImportText
{
    /// <summary>
    /// Text without its case and outer spaces. The four letters i of the Azerbaijani alphabet and of the Latin one are one letter here:
    /// which pair a capital belongs to depends on the language it was typed in, and the file does not say.
    /// </summary>
    public static string Fold(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return text.Trim().Replace('İ', 'i').Replace('I', 'i').Replace('ı', 'i').ToLowerInvariant();
    }
}
