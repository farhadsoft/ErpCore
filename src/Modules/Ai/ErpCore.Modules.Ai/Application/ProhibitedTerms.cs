using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace ErpCore.Modules.Ai.Application;

/// <summary>
/// The words the assistant never proposes (Design 13; owner rule, ADR-0007: ErpCore contains no riba). The list is
/// data, in the embedded <c>prohibited-terms.json</c>, so the words themselves appear in no code name (the architecture guard reads
/// names, not data). A company can still add such a field by hand in Studio: the rule covers what ErpCore ships and generates.
/// </summary>
internal static class ProhibitedTerms
{
    public const string ResourceName = "ErpCore.Modules.Ai.prohibited-terms.json";

    private static readonly Lazy<Regex> Pattern = new(Load);

    /// <summary>The group names in the data file, in order (for tests).</summary>
    public static IReadOnlyList<string> Groups => GroupNames.Value;

    private static readonly Lazy<IReadOnlyList<string>> GroupNames = new(() =>
        Document()["groups"]!.AsArray().Select(group => group!["name"]!.GetValue<string>()).ToList());

    /// <summary>The first prohibited word in <paramref name="text"/>, or null. Underscores count as word breaks.</summary>
    public static string? Find(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return null;
        }

        var match = Pattern.Value.Match(text);
        return match.Success ? match.Value : null;
    }

    private static Regex Load()
    {
        var patterns = Document()["groups"]!.AsArray()
            .SelectMany(group => group!["patterns"]!.AsArray().Select(pattern => pattern!.GetValue<string>()))
            .ToList();
        if (patterns.Count == 0)
        {
            throw new InvalidOperationException($"{ResourceName} holds no pattern.");
        }

        return new Regex(
            $@"(?<!\p{{L}})(?:{string.Join('|', patterns)})(?!\p{{L}})",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant,
            TimeSpan.FromSeconds(1));
    }

    private static JsonNode Document()
    {
        using var stream = typeof(ProhibitedTerms).Assembly.GetManifestResourceStream(ResourceName)
            ?? throw new InvalidOperationException($"The embedded resource {ResourceName} is missing.");
        return JsonNode.Parse(stream) ?? throw new InvalidOperationException($"{ResourceName} is empty.");
    }
}
