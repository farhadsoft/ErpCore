namespace ErpCore.ArchitectureTests;

/// <summary>
/// GH #53: a date a rule or a document takes from the clock is the company's (<c>CompanyTime</c>), never the UTC or the host's date. This guard
/// reads for <c>DateOnly.FromDateTime(</c> only; a year or date read straight from the instant (<c>UtcNow.Year</c>) passes it.
/// </summary>
public sealed class CompanyDateTests
{
    private const string Forbidden = "DateOnly.FromDateTime(";

    /// <summary>The files that may still build a date from an instant, with how many times each does.</summary>
    private static readonly Dictionary<string, int> Allowed = new(StringComparer.Ordinal)
    {
        // A StockMoved stored before the company's date travelled with it keeps the UTC date its movement had.
        ["src/Modules/Ledger/ErpCore.Modules.Ledger/Application/PostingRules.cs"] = 1,
    };

    [Fact]
    public void No_module_or_host_code_takes_a_date_from_an_instant_itself()
    {
        var found = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var root in new[] { "src/Modules", "src/Host" })
        {
            foreach (var file in Directory.EnumerateFiles(Path.Combine(Repo.Root, root), "*.cs", SearchOption.AllDirectories))
            {
                var path = Path.GetRelativePath(Repo.Root, file).Replace('\\', '/');
                if (path.Contains("/bin/", StringComparison.Ordinal) || path.Contains("/obj/", StringComparison.Ordinal))
                {
                    continue;
                }

                var count = File.ReadAllText(file).Split(Forbidden).Length - 1;
                if (count > 0)
                {
                    found[path] = count;
                }
            }
        }

        Assert.Equal(Allowed.OrderBy(entry => entry.Key), found.OrderBy(entry => entry.Key));
    }
}
