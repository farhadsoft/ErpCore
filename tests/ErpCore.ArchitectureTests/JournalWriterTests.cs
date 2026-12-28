using System.Text.RegularExpressions;

namespace ErpCore.ArchitectureTests;

/// <summary>
/// One way into the journal: <c>JournalWriter</c> adds an entry, its lines and the day totals together. A second way would leave the
/// totals wrong, and nothing would say so before the nightly comparison.
/// </summary>
public sealed partial class JournalWriterTests
{
    [Fact]
    public void Only_the_journal_writer_adds_journal_rows()
    {
        var folder = Path.Combine(Repo.Root, "src", "Modules", "Ledger", "ErpCore.Modules.Ledger");
        var writers = Directory.EnumerateFiles(folder, "*.cs", SearchOption.AllDirectories)
            .Where(file => !file.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            .Where(file => JournalWrite().IsMatch(File.ReadAllText(file)))
            .Select(Path.GetFileName);

        Assert.Equal(["JournalWriter.cs"], writers);
    }

    [Theory]
    [InlineData("db.JournalEntries.Add(entry);")]
    [InlineData("db.JournalLines\n    .AddRange(lines);")]
    [InlineData("await db.AddAsync(JournalLineRow.From(tenant, id, 1, line));")]
    [InlineData("INSERT INTO ledger.journal_entries (id)")]
    public void Each_way_to_add_a_journal_row_is_seen(string code) => Assert.Matches(JournalWrite(), code);

    [GeneratedRegex(@"Journal(Entries|Lines)\s*\.\s*Add|JournalLineRow\.From\(|INSERT\s+INTO\s+ledger\.journal_|COPY\s+ledger\.journal_", RegexOptions.IgnoreCase)]
    private static partial Regex JournalWrite();
}
