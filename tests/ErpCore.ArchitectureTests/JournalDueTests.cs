using System.Text.RegularExpressions;

namespace ErpCore.ArchitectureTests;

/// <summary>
/// The warning about documents without a journal entry (ERPCO-651) knows only what the modules answer in their <c>*JournalDue.cs</c>.
/// A module that starts to publish a message the ledger posts from, without answering for its documents, would lose them silently.
/// </summary>
public sealed partial class JournalDueTests
{
    [Fact]
    public void A_module_answers_for_every_message_it_publishes_to_the_ledger()
    {
        var modules = Path.Combine(Repo.Root, "src", "Modules");
        var handlers = File.ReadAllText(Path.Combine(modules, "Ledger", "ErpCore.Modules.Ledger", "Handlers", "LedgerHandlers.cs"));
        var messages = HandledMessage().Matches(handlers).Select(match => match.Groups[1].Value).Distinct().ToList();
        Assert.True(messages.Count >= 14, $"Expected the ledger's handlers, found {messages.Count} messages.");

        var published = new List<string>();
        var unanswered = new List<string>();
        foreach (var module in Directory.EnumerateDirectories(modules).Where(module => Path.GetFileName(module) != "Ledger"))
        {
            var files = Directory.EnumerateFiles(module, "*.cs", SearchOption.AllDirectories)
                .Where(file => !file.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
                .ToDictionary(file => file, File.ReadAllText);
            var answers = string.Concat(files.Where(file => file.Key.EndsWith("JournalDue.cs", StringComparison.Ordinal)).Select(file => file.Value));
            foreach (var message in messages.Where(message => files.Values.Any(text => Regex.IsMatch(text, $@"\bnew {message}\("))))
            {
                published.Add(message);
                if (!answers.Contains($"typeof({message})", StringComparison.Ordinal))
                {
                    unanswered.Add($"{Path.GetFileName(module)}: {message}");
                }
            }
        }

        Assert.Contains("SalesInvoicePosted", published);
        Assert.Contains("StockMoved", published);
        Assert.Contains("PaymentRecorded", published);
        Assert.Contains("AdvanceReceived", published);
        Assert.Contains("AdvanceApplied", published);
        Assert.Contains("AdvanceApplicationReversed", published);
        Assert.Empty(unanswered);
    }

    /// <summary>
    /// All movements travel in one message, so the test above does not see a new kind. Each one is named in the answer of Inventory, or
    /// here because it never has a value to book: a transfer nets to zero.
    /// </summary>
    [Fact]
    public void Every_kind_of_stock_movement_is_answered_for_or_books_nothing()
    {
        string[] booksNothing = ["Transfer"];
        var inventory = Path.Combine(Repo.Root, "src", "Modules", "Inventory");
        var declaration = Directory.EnumerateFiles(Path.Combine(inventory, "ErpCore.Modules.Inventory.Contracts"), "*.cs", SearchOption.AllDirectories)
            .Select(File.ReadAllText)
            .Single(text => text.Contains("static class StockMovementKinds", StringComparison.Ordinal));
        var body = declaration[declaration.IndexOf("static class StockMovementKinds", StringComparison.Ordinal)..];
        var kinds = KindConstant().Matches(body[..body.IndexOf("\n}", StringComparison.Ordinal)]).Select(match => match.Groups[1].Value).ToList();
        Assert.True(kinds.Count >= 6, $"Expected the kinds of stock movements, found {string.Join(", ", kinds)}.");

        var answer = File.ReadAllText(Path.Combine(inventory, "ErpCore.Modules.Inventory", "Infrastructure", "StockJournalDue.cs"));
        var unanswered = kinds.Where(kind => !booksNothing.Contains(kind) && !Regex.IsMatch(answer, $@"\bStockMovementKinds\.{kind}\b")).ToList();
        Assert.Empty(unanswered);
    }

    [GeneratedRegex(@"\bconst string (\w+) =")]
    private static partial Regex KindConstant();

    [GeneratedRegex(@"\bHandle\w*\(\s*(\w+) ")]
    private static partial Regex HandledMessage();
}
