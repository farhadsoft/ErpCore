namespace ErpCore.ArchitectureTests;

/// <summary>
/// EF Core's sensitive data logging writes every parameter value into the log: session row keys, protected tickets, addresses and
/// amounts (Security T78-13). No production source turns it on. The rule reads the source, so a call behind a flag is caught too.
/// </summary>
public sealed class SensitiveDataLoggingTests
{
    [Fact]
    public void No_source_under_src_enables_sensitive_data_logging()
    {
        var source = Path.Combine(Repo.Root, "src");
        var files = Directory.EnumerateFiles(source, "*.cs", SearchOption.AllDirectories)
            .Where(file => !file.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                && !file.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            .ToList();
        Assert.True(files.Count > 100, $"Expected the source tree under {source}, found {files.Count} files.");

        var offenders = files
            .Where(file => File.ReadAllText(file).Contains("EnableSensitiveDataLogging", StringComparison.Ordinal))
            .Select(file => Path.GetRelativePath(source, file).Replace(Path.DirectorySeparatorChar, '/'))
            .Order(StringComparer.Ordinal)
            .ToList();

        Assert.True(offenders.Count == 0, $"Sensitive data logging is enabled in: {string.Join(", ", offenders)}");
    }
}
