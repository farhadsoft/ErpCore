using System.Text.Json;
using System.Text.RegularExpressions;

namespace ErpCore.IntegrationTests.Auth;

/// <summary>
/// Finds a JWT in a log line by its shape, for the T78-13 guard (GH #718, Security's detector spec of 17 Dec 2026). A bare "eyJ"
/// (base64url of <c>{"</c>) is not enough: it turns up by chance inside the random base64url of the authorize URL's state and
/// code_challenge (6 of 3000 HandleChallenge lines on the runner). A candidate is a hit only if it starts at a token boundary, its
/// first segment base64url-decodes to a JSON object naming <c>alg</c> (signed) or <c>enc</c> (encrypted), and it is either 3 or 5
/// dot-separated segments or, when cut off, a header of at least 20 characters followed by a dot.
/// </summary>
internal static partial class JwtInLog
{
    [GeneratedRegex(@"(?<![A-Za-z0-9_-])eyJ[A-Za-z0-9_-]{6,}(?:\.[A-Za-z0-9_-]*){1,4}")]
    private static partial Regex Candidate();

    /// <summary>The first JWT in <paramref name="text"/>, or null.</summary>
    public static string? Find(string text)
    {
        foreach (Match match in Candidate().Matches(text))
        {
            var segments = match.Value.Split('.');
            var whole = segments.Length is 3 or 5;
            var cutOff = segments[0].Length >= 20;
            if ((whole || cutOff) && IsJoseHeader(segments[0]))
            {
                return match.Value;
            }
        }

        return null;
    }

    private static bool IsJoseHeader(string segment)
    {
        var base64 = segment.Replace('-', '+').Replace('_', '/');
        base64 = base64.PadRight(base64.Length + ((4 - (base64.Length % 4)) % 4), '=');
        try
        {
            using var json = JsonDocument.Parse(Convert.FromBase64String(base64));
            return json.RootElement.ValueKind == JsonValueKind.Object
                && (json.RootElement.TryGetProperty("alg", out _) || json.RootElement.TryGetProperty("enc", out _));
        }
        catch (FormatException)
        {
            return false;
        }
        catch (JsonException)
        {
            return false;
        }
    }
}
