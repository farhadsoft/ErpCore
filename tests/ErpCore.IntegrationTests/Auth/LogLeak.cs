namespace ErpCore.IntegrationTests.Auth;

/// <summary>
/// Where a secret sits in a log line, for the T78-13 guard's failure message (GH #718). The excerpt shows about 20 characters either
/// side, so a failure says where the value is, but of the value itself only its first 8 characters and its length, so a failing run
/// does not print a whole token or address into the CI log.
/// </summary>
internal static class LogLeak
{
    private const int Context = 20;
    private const int Shown = 8;

    /// <summary>The forms in which an address is looked for: as typed and URL-encoded ("%40"), each in any case, since Identity
    /// also stores it upper-cased.</summary>
    public static IReadOnlyList<(string Value, StringComparison Comparison)> EmailForms(string email) =>
    [
        (email, StringComparison.OrdinalIgnoreCase),
        (Uri.EscapeDataString(email), StringComparison.OrdinalIgnoreCase),
    ];

    /// <summary>An excerpt around <paramref name="value"/> in <paramref name="text"/>, or null when it is not there.</summary>
    public static string? Find(string text, string value, StringComparison comparison)
    {
        var at = text.IndexOf(value, comparison);
        return at < 0 ? null : Excerpt(text, at, value.Length);
    }

    /// <summary>An excerpt around the first JWT in <paramref name="text"/>, or null.</summary>
    public static string? FindJwt(string text) =>
        JwtInLog.Find(text) is { } jwt ? Excerpt(text, text.IndexOf(jwt, StringComparison.Ordinal), jwt.Length) : null;

    private static string Excerpt(string text, int at, int length)
    {
        var start = Math.Max(0, at - Context);
        var end = Math.Min(text.Length, at + length + Context);
        var value = length <= Shown ? text.Substring(at, length) : $"{text.Substring(at, Shown)}…({length} chars)";
        return (start > 0 ? "…" : "") + text[start..at] + value + text[(at + length)..end] + (end < text.Length ? "…" : "");
    }
}
