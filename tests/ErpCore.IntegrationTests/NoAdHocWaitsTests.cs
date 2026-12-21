namespace ErpCore.IntegrationTests;

/// <summary>
/// No test waits with a hand-rolled delay: a fixed wait returns whatever happens to exist at the deadline, which lets the assertions
/// after it pass on a partial state. <see cref="Eventually"/> and Wolverine's tracked sessions are the two ways to wait, and this
/// guard keeps them the only ones.
/// </summary>
public sealed class NoAdHocWaitsTests
{
    // The poll interval itself, and this file, whose literals are the tokens it forbids.
    private static readonly string[] Allowed =
    [
        "tests/ErpCore.IntegrationTests/Eventually.cs",
        "tests/ErpCore.IntegrationTests/NoAdHocWaitsTests.cs",
    ];

    private static readonly string[] Forbidden = ["Task.Delay(", "Thread.Sleep(", "SpinWait"];

    [Fact]
    public void No_test_waits_with_a_hand_rolled_delay()
    {
        var root = RepositoryRoot();
        var offenders = Directory.EnumerateFiles(Path.Combine(root, "tests"), "*.cs", SearchOption.AllDirectories)
            .Select(path => Path.GetRelativePath(root, path).Replace('\\', '/'))
            .Where(path => !path.Contains("/bin/", StringComparison.Ordinal) && !path.Contains("/obj/", StringComparison.Ordinal))
            .Where(path => !Allowed.Contains(path, StringComparer.Ordinal))
            .SelectMany(path => File.ReadLines(Path.Combine(root, path))
                .Select((text, index) => (Line: $"{path}:{index + 1}: {text.Trim()}", text))
                .Where(line => Forbidden.Any(token => line.text.Contains(token, StringComparison.Ordinal)))
                .Select(line => line.Line))
            .ToList();

        Assert.True(
            offenders.Count == 0,
            "Wait through Eventually or a tracked Wolverine session, not a fixed delay:"
            + Environment.NewLine + string.Join(Environment.NewLine, offenders));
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
}
