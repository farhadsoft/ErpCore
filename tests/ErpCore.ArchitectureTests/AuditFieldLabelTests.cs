using System.Text.Json;
using System.Text.RegularExpressions;

namespace ErpCore.ArchitectureTests;

/// <summary>
/// The audit log shows a stored field name as it is when the web has no label for it (GH #1803). Every name written as a literal in
/// <c>new AuditFieldChange("…")</c> therefore needs <c>audit.field.&lt;name&gt;</c> in each language; names are case-sensitive
/// (<c>userId</c> is not <c>UserId</c>). A name held in a variable is not read here.
/// </summary>
public sealed partial class AuditFieldLabelTests
{
    private static readonly string[] Languages = ["en", "az", "uk", "pl"];

    [GeneratedRegex("""new\s+AuditFieldChange\(\s*"(?<name>[^"]+)" """, RegexOptions.IgnorePatternWhitespace)]
    private static partial Regex LiteralField();

    [Fact]
    public void Every_literal_audit_field_name_has_a_label_in_every_language()
    {
        var names = Directory.EnumerateFiles(Path.Combine(Repo.Root, "src"), "*.cs", SearchOption.AllDirectories)
            .Where(file => !IsBuildOutput(file))
            .SelectMany(file => LiteralField().Matches(File.ReadAllText(file)))
            .Select(match => match.Groups["name"].Value)
            .Distinct()
            .Order(StringComparer.Ordinal)
            .ToList();
        Assert.Contains("membershipId", names);

        var missing = Languages.SelectMany(language =>
        {
            var path = Path.Combine(Repo.Root, "src", "Web", "erpcore-web", "src", "locales", $"{language}.json");
            using var catalog = JsonDocument.Parse(File.ReadAllText(path));
            return names.Where(name => !catalog.RootElement.TryGetProperty("audit.field." + name, out _))
                .Select(name => $"{language}.json: audit.field.{name}")
                .ToList();
        }).ToList();

        Assert.True(missing.Count == 0, "Audit field names without a label:" + Environment.NewLine + string.Join(Environment.NewLine, missing));
    }

    private static bool IsBuildOutput(string file)
    {
        var parts = Path.GetRelativePath(Repo.Root, file).Split(Path.DirectorySeparatorChar);
        return parts.Contains("bin") || parts.Contains("obj") || parts.Contains("node_modules");
    }
}
