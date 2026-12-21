using System.Text.RegularExpressions;

namespace ErpCore.IntegrationTests.Logging;

/// <summary>
/// The shipped files that decide what reaches a log: every compose service rotates its log, the database's own log leaves statement
/// text and row values out, and no code switches on Entity Framework's logging of parameter values or detailed errors. The files are read
/// as text from the repository; the test project carries no YAML parser.
/// </summary>
public sealed partial class LoggingConfigurationTests
{
    private static readonly string Root = FindRoot();

    private static string Compose => File.ReadAllText(Path.Combine(Root, "deploy", "docker-compose.yml"));

    [Fact]
    public void Every_compose_service_rotates_its_log()
    {
        var services = Services(Compose);

        Assert.Equal(["postgres", "erpcore-migrate", "erpcore-app"], services.Keys);
        Assert.All(services, service => Assert.True(
            service.Value.Contains("\n    logging: *logging\n", StringComparison.Ordinal),
            $"The {service.Key} service has no 'logging: *logging', so Docker keeps its log without limit."));

        var anchor = Block(Compose, "x-logging: &logging");
        Assert.Contains("driver: json-file", anchor, StringComparison.Ordinal);
        Assert.Contains("max-size: \"10m\"", anchor, StringComparison.Ordinal);
        Assert.Contains("max-file: \"5\"", anchor, StringComparison.Ordinal);
    }

    [Fact]
    public void The_database_log_leaves_statements_and_row_values_out()
    {
        var command = Assert.Single(CommandLine().Matches(Services(Compose)["postgres"])).Value;

        Assert.Contains("\"log_error_verbosity=terse\"", command, StringComparison.Ordinal);
        Assert.Contains("\"log_min_error_statement=panic\"", command, StringComparison.Ordinal);
    }

    [Fact]
    public void No_code_logs_entity_framework_parameter_values_or_detailed_errors()
    {
        var offenders = Directory.EnumerateFiles(Path.Combine(Root, "src"), "*.cs", SearchOption.AllDirectories)
            .Where(path => !path.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                && !path.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            .Where(path => File.ReadAllText(path) is var text
                && (text.Contains("EnableSensitiveDataLogging", StringComparison.Ordinal) || text.Contains("EnableDetailedErrors", StringComparison.Ordinal)))
            .Select(path => Path.GetRelativePath(Root, path))
            .ToList();

        Assert.Empty(offenders);
    }

    /// <summary>Each service under <c>services:</c> with its lines, in file order.</summary>
    private static Dictionary<string, string> Services(string compose)
    {
        var lines = compose.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
        var start = Array.IndexOf(lines, "services:");
        Assert.True(start >= 0, "The compose file has no services section.");

        var services = new Dictionary<string, string>(StringComparer.Ordinal);
        string? current = null;
        var body = new List<string>();
        foreach (var line in lines.Skip(start + 1))
        {
            if (line.Length > 0 && !line.StartsWith(' ') && !line.StartsWith('#'))
            {
                break;   // the next top-level key
            }

            if (ServiceName().Match(line) is { Success: true } name)
            {
                Flush();
                current = name.Groups[1].Value;
                continue;
            }

            body.Add(line);
        }

        Flush();
        return services;

        void Flush()
        {
            if (current is not null)
            {
                services[current] = "\n" + string.Join('\n', body) + "\n";
            }

            body.Clear();
        }
    }

    /// <summary>The lines of a top-level key, up to the next one.</summary>
    private static string Block(string compose, string header)
    {
        var lines = compose.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
        var start = Array.IndexOf(lines, header);
        Assert.True(start >= 0, $"The compose file has no '{header}'.");
        return string.Join('\n', lines.Skip(start + 1).TakeWhile(line => line.Length == 0 || line.StartsWith(' ')));
    }

    private static string FindRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "ErpCore.slnx")))
        {
            directory = directory.Parent;
        }

        return directory?.FullName ?? throw new InvalidOperationException("ErpCore.slnx was not found above the test output directory.");
    }

    [GeneratedRegex(@"^  ([a-z0-9-]+):\s*$")]
    private static partial Regex ServiceName();

    [GeneratedRegex(@"^\s+command: \[.*\]$", RegexOptions.Multiline)]
    private static partial Regex CommandLine();
}
