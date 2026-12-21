namespace ErpCore.ArchitectureTests;

/// <summary>
/// The owner (migrations) connection string is read by the migrator alone, so a running host can do its work without it and a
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
}
