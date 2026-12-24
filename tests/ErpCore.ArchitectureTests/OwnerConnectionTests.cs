namespace ErpCore.ArchitectureTests;

/// <summary>
/// The owner (migrations) connection string is used by the migrator alone, so a running host can do its work without it and a
/// deployment can keep it out of the app container (docs/self-hosting.md). A constant is copied into the caller's IL, so the rule
/// reads the source, not the assemblies.
/// </summary>
public sealed class OwnerConnectionTests
{
    // Paths relative to src/. Adding one is an edit of this test, so it reaches review.
    private static readonly HashSet<string> Allowed =
    [
        "Kernel/ErpCore.Infrastructure/Persistence/ConnectionStringNames.cs",
        "Kernel/ErpCore.Infrastructure/Persistence/DatabaseMigrator.cs",
        // Reads only whether it is set, to refuse to start when it is.
        "Kernel/ErpCore.Infrastructure/Persistence/RuntimeRoleCheck.cs",
    ];

    [Fact]
    public void Only_the_migrator_reads_the_owner_connection_string()
    {
        var source = Path.Combine(Repo.Root, "src");
        var files = Directory.EnumerateFiles(source, "*.cs", SearchOption.AllDirectories)
            .Where(file => !file.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                && !file.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            .ToList();
        Assert.True(files.Count > 100, $"Expected the source tree under {source}, found {files.Count} files.");

        var readers = files
            .Where(file => File.ReadAllText(file) is var text
                && (text.Contains("ConnectionStringNames.Migrations", StringComparison.Ordinal)
                    || text.Contains("\"erpcore_migrations\"", StringComparison.Ordinal)))
            .Select(file => Path.GetRelativePath(source, file).Replace(Path.DirectorySeparatorChar, '/'))
            .Where(path => !Allowed.Contains(path))
            .Order(StringComparer.Ordinal)
            .ToList();

        Assert.True(readers.Count == 0, $"Only the migrator may read the owner connection string; also read in: {string.Join(", ", readers)}");
    }

    // The same rule for the shipped deployment: the source rule above is worth nothing if compose hands the app the string anyway.
    // env_file is here because `env_file: .env` would give the app POSTGRES_PASSWORD without naming it.
    [Fact]
    public void The_shipped_compose_gives_the_app_no_owner_credentials_and_starts_it_after_the_migrate_step()
    {
        var compose = File.ReadAllText(Path.Combine(Repo.Root, "deploy", "docker-compose.yml")).ReplaceLineEndings("\n");
        var shared = Under(compose, "x-erpcore-environment: &erpcore-environment");
        var app = Under(compose, "  erpcore-app:");

        foreach (var forbidden in new[] { "erpcore_migrations", "POSTGRES_PASSWORD", "MigrateOnStartup", "env_file" })
        {
            Assert.DoesNotContain(forbidden, shared, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(forbidden, app, StringComparison.OrdinalIgnoreCase);
        }

        Assert.Contains("\n    environment: *erpcore-environment\n", app, StringComparison.Ordinal);
        Assert.Contains("\n      erpcore-migrate:\n        condition: service_completed_successfully\n", app, StringComparison.Ordinal);
    }

    /// <summary>The lines indented deeper than a key, without comments. The test project carries no YAML parser.</summary>
    private static string Under(string compose, string key)
    {
        var lines = compose.Split('\n');
        var start = Array.IndexOf(lines, key);
        Assert.True(start >= 0, $"The compose file has no '{key.Trim()}'.");
        var indent = key.Length - key.TrimStart().Length;
        var body = lines.Skip(start + 1)
            .Where(line => line.Trim().Length > 0 && !line.TrimStart().StartsWith('#'))
            .TakeWhile(line => line.Length - line.TrimStart().Length > indent);
        return "\n" + string.Join('\n', body) + "\n";
    }
}
