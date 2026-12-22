using System.Text.RegularExpressions;

namespace ErpCore.ArchitectureTests;

/// <summary>
/// A mutable tag such as <c>actions/checkout@v7</c> can be moved or hijacked upstream, and the workflows hold a token that can write
/// packages. Every <c>uses:</c> in <c>.github/workflows</c> therefore names a full 40-character commit and says in a trailing comment
/// which release that commit is (<c>uses: owner/repo[/path]@&lt;40 hex&gt; # vX.Y.Z</c>). Local (<c>./</c>) and <c>docker://</c>
/// references are not remote code that can move and are skipped.
/// </summary>
public sealed partial class WorkflowPinningTests
{
    [GeneratedRegex(@"^\s*(?:-\s+)?uses:\s*(?<value>.*)$")]
    private static partial Regex UsesLine();

    [GeneratedRegex(@"^[A-Za-z0-9_.-]+/[A-Za-z0-9_.-]+(?:/[A-Za-z0-9_./-]+)?@[0-9a-f]{40}\s+#\s*v\d+\.\d+\.\d+\S*\s*$")]
    private static partial Regex PinnedWithVersionComment();

    [Fact]
    public void Every_workflow_action_is_pinned_to_a_commit_with_a_version_comment()
    {
        var directory = Path.Combine(Repo.Root, ".github", "workflows");
        var files = Directory.GetFiles(directory, "*.yml");
        Assert.NotEmpty(files);

        var violations = new List<string>();
        var checkedCount = 0;

        foreach (var file in files.Order(StringComparer.Ordinal))
        {
            var lines = File.ReadAllLines(file);
            for (var index = 0; index < lines.Length; index++)
            {
                var match = UsesLine().Match(lines[index]);
                if (!match.Success)
                {
                    continue;
                }

                var value = match.Groups["value"].Value.Trim();
                if (value.StartsWith("./", StringComparison.Ordinal) || value.StartsWith("docker://", StringComparison.Ordinal))
                {
                    continue;
                }

                checkedCount++;
                if (!PinnedWithVersionComment().IsMatch(value))
                {
                    violations.Add($"{Path.GetFileName(file)}:{index + 1}: uses: {value}");
                }
            }
        }

        Assert.True(checkedCount > 0, "No remote uses: line was found; the guard would pass on nothing.");
        Assert.True(
            violations.Count == 0,
            "Every remote action must be 'owner/repo[/path]@<40 hex commit> # vX.Y.Z'. Offending lines:" + Environment.NewLine
            + string.Join(Environment.NewLine, violations));
    }
}
