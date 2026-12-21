using System.Text.Json;
using System.Text.RegularExpressions;

namespace ErpCore.IntegrationTests.Audit;

/// <summary>
/// The network data retention runs from one cron line that the owner copies out of <c>docs/self-hosting.md</c>. These tests keep that
/// line and the retention numbers from drifting: the line stays daily, applied, explained and fleet-wide, and the script's default period
/// stays the one <c>appsettings.json</c> documents. They read files only; no database is involved.
/// </summary>
public sealed partial class NetworkRetentionScheduleTests
{
    private const string Subsection = "#### Scheduling the erasure";

    [Fact]
    public void The_script_default_period_is_the_documented_retention_setting()
    {
        var root = RepositoryRoot();
        var script = File.ReadAllText(Path.Combine(root, "scripts", "audit-maintenance.sh"));
        var scriptDefault = ScriptDefaultDays().Match(script);
        Assert.True(scriptDefault.Success, "scripts/audit-maintenance.sh no longer sets a default for AUDIT_NETWORK_RETENTION_DAYS");

        using var settings = JsonDocument.Parse(
            File.ReadAllText(Path.Combine(root, "src", "Host", "ErpCore.Api", "appsettings.json")),
            new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
        var documented = settings.RootElement.GetProperty("Audit").GetProperty("NetworkDataRetentionDays").GetInt32();

        Assert.Equal(documented, int.Parse(scriptDefault.Groups["days"].Value, System.Globalization.CultureInfo.InvariantCulture));
    }

    [Fact]
    public void The_documented_cron_line_erases_daily_for_every_company_with_the_default_period()
    {
        var cron = CronBlock(SchedulingSubsection());
        var schedules = cron
            .Where(line => line.Length > 0 && !line.StartsWith('#') && !EnvironmentAssignment().IsMatch(line))
            .ToList();
        var line = Assert.Single(schedules);

        Assert.Matches(DailySchedule(), line);
        Assert.Matches(EraseNetworkApplied(), line);
        Assert.Matches(NonEmptyReason(), line);
        Assert.Contains("--env-file /", line, StringComparison.Ordinal);
        Assert.DoesNotContain("--tenant", line, StringComparison.Ordinal);
        Assert.DoesNotContain("--identifiers-file", line, StringComparison.Ordinal);

        // Not on the line and not as a crontab variable either: the script's default is the policy.
        Assert.DoesNotContain(cron, entry => entry.Contains("AUDIT_NETWORK_RETENTION_DAYS=", StringComparison.Ordinal));
    }

    [Fact]
    public void The_scheduling_docs_name_the_liveness_row_and_the_period_variable()
    {
        var subsection = SchedulingSubsection();

        Assert.Contains("NetworkErased", subsection, StringComparison.Ordinal);
        Assert.Contains("AUDIT_NETWORK_RETENTION_DAYS", subsection, StringComparison.Ordinal);
    }

    /// <summary>The text of the subsection, up to the next heading outside a code block.</summary>
    private static string SchedulingSubsection()
    {
        var lines = File.ReadAllLines(Path.Combine(RepositoryRoot(), "docs", "self-hosting.md"));
        var start = Array.FindIndex(lines, line => line.TrimEnd() == Subsection);
        Assert.True(start >= 0, $"docs/self-hosting.md has no \"{Subsection}\" subsection");

        var body = new List<string>();
        var inCode = false;
        foreach (var line in lines.Skip(start + 1))
        {
            if (line.TrimStart().StartsWith("```", StringComparison.Ordinal))
            {
                inCode = !inCode;
            }
            else if (!inCode && line.StartsWith('#'))
            {
                break;
            }

            body.Add(line);
        }

        return string.Join('\n', body);
    }

    /// <summary>The lines of the one <c>```cron</c> block in the subsection.</summary>
    private static List<string> CronBlock(string subsection)
    {
        var blocks = CronFence().Matches(subsection);
        var block = Assert.Single(blocks);
        return block.Groups["body"].Value.Split('\n').Select(line => line.Trim()).ToList();
    }

    /// <summary>The repository root: the first directory above the test binaries that owns the solution's <c>global.json</c>.</summary>
    private static string RepositoryRoot()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "global.json")))
            {
                return directory.FullName;
            }
        }

        throw new InvalidOperationException($"global.json not found above {AppContext.BaseDirectory}");
    }

    [GeneratedRegex(@"AUDIT_NETWORK_RETENTION_DAYS:-(?<days>[0-9]+)")]
    private static partial Regex ScriptDefaultDays();

    [GeneratedRegex(@"^[ \t]*```cron\n(?<body>.*?)^[ \t]*```", RegexOptions.Multiline | RegexOptions.Singleline)]
    private static partial Regex CronFence();

    [GeneratedRegex(@"^[A-Z_][A-Z0-9_]*=")]
    private static partial Regex EnvironmentAssignment();

    [GeneratedRegex(@"^[0-9]{1,2} [0-9]{1,2} \* \* \* ")]
    private static partial Regex DailySchedule();

    [GeneratedRegex(@"/scripts/audit-maintenance\.sh erase-network (.* )?--apply( |$)")]
    private static partial Regex EraseNetworkApplied();

    [GeneratedRegex(@"--reason ""[^""\s][^""]*""")]
    private static partial Regex NonEmptyReason();
}
