using System.Text.Json;
using ErpCore.Modules.Inventory.Contracts;
using ErpCore.Modules.Ledger.Application;
using ErpCore.SharedKernel;

namespace ErpCore.Modules.Ledger.Tests;

/// <summary>A count difference in the ledger (GH #42): which accounts, which side, which amount and which date.</summary>
public sealed class CountPostingRulesTests
{
    private static readonly Currency Azn = new("AZN");

    private static readonly (string Role, string Code)[] AllRoles =
        [("inventory", "205"), ("stock_count_gain", "611"), ("stock_count_loss", "731")];

    private static readonly string[] ReportedFamilies = ["inventory", "revenue", "receivables"];

    private static readonly Chart Mapped = ChartOf(AllRoles);

    // 00:30 on 1 January 2027 in Baku; still 31 December in UTC.
    private static readonly DateTimeOffset NightInBaku = new(2026, 12, 31, 20, 30, 0, TimeSpan.Zero);

    [Fact]
    public void A_surplus_debits_inventory_against_the_count_gain_on_the_counts_date()
    {
        var posting = PostingRules.For(Count(quantity: 3m, cost: 7.50m), Mapped, Azn).Value;

        Assert.Equal([("205", 7.50m, 0m), ("611", 0m, 7.50m)], Lines(posting));
        Assert.Equal(new DateOnly(2027, 1, 1), posting.Date);
        Assert.Equal("Stock count surplus", posting.Description);
    }

    [Fact]
    public void A_shortage_debits_the_count_loss_against_inventory()
    {
        var posting = PostingRules.For(Count(quantity: -2m, cost: -3.20m), Mapped, Azn).Value;

        Assert.Equal([("731", 3.20m, 0m), ("205", 0m, 3.20m)], Lines(posting));
        Assert.Equal("Stock count shortage", posting.Description);
    }

    // With negative stock allowed a count can lower the quantity and raise the value.
    [Fact]
    public void The_side_follows_the_sign_of_the_cost_and_not_of_the_quantity()
    {
        var posting = PostingRules.For(Count(quantity: -1m, cost: 170m), Mapped, Azn).Value;

        Assert.Equal([("205", 170m, 0m), ("611", 0m, 170m)], Lines(posting));
    }

    [Fact]
    public void A_count_that_cost_nothing_needs_no_role_and_books_nothing()
    {
        var unmapped = PostingRules.For(Count(quantity: 1m, cost: 0m), ChartOf(), Azn);
        Assert.True(unmapped.IsSuccess);
        Assert.True(unmapped.Value.IsEmpty);
        Assert.True(PostingRules.For(Count(quantity: 1m, cost: 0m), Mapped, Azn).Value.IsEmpty);
    }

    [Fact]
    public void A_transfer_and_a_sales_driven_movement_still_book_nothing()
    {
        Assert.True(PostingRules.For(Count(1m, 10m) with { Kind = StockMovementKinds.Transfer }, Mapped, Azn).Value.IsEmpty);
        Assert.True(PostingRules.For(Count(-1m, -10m) with { SourceKey = "sales:invoice:1" }, Mapped, Azn).Value.IsEmpty);
    }

    [Theory]
    [InlineData("inventory", 5)]
    [InlineData("stock_count_gain", 5)]
    [InlineData("inventory", -5)]
    [InlineData("stock_count_loss", -5)]
    public void A_missing_role_is_refused(string missing, int cost)
    {
        var chart = ChartOf([.. AllRoles.Where(role => role.Role != missing)]);

        var posting = PostingRules.For(Count(Math.Sign(cost), cost), chart, Azn);

        Assert.True(posting.IsFailure);
        Assert.Equal("ledger.role_unmapped", posting.Error!.Code);
        Assert.Contains($"'{missing}'", posting.Error.Message, StringComparison.Ordinal);
    }

    // A report reads an account family by role name ("inventory", "inventory_…", "inventory.…") and sums whole accounts, so a count
    // account shared with a goods, sales or receivables role would cancel the entry or spoil that report's reconciliation.
    [Theory]
    [InlineData("az")]
    [InlineData("ua")]
    [InlineData("pl")]
    [InlineData("de-skr03")]
    public void Every_template_gives_the_count_roles_accounts_of_their_own(string template)
    {
        using var stream = typeof(LedgerModule).Assembly.GetManifestResourceStream($"charts/{template}.json")!;
        using var document = JsonDocument.Parse(stream);
        var roles = document.RootElement.GetProperty("roles").EnumerateObject().ToDictionary(r => r.Name, r => r.Value.GetString()!);
        var types = document.RootElement.GetProperty("accounts").EnumerateArray()
            .ToDictionary(a => a.GetProperty("code").GetString()!, a => a.GetProperty("type").GetString()!);
        var reported = roles
            .Where(role => ReportedFamilies.Any(f => role.Key.StartsWith(f, StringComparison.Ordinal)))
            .Select(role => role.Value)
            .ToHashSet();

        Assert.True(roles.TryGetValue("stock_count_gain", out var gain), "stock_count_gain is not mapped");
        Assert.True(roles.TryGetValue("stock_count_loss", out var loss), "stock_count_loss is not mapped");
        Assert.Equal("revenue", types[gain!]);
        Assert.Equal("expense", types[loss!]);
        Assert.DoesNotContain(gain, reported);
        Assert.DoesNotContain(loss, reported);
    }

    private static Chart ChartOf(params (string Role, string Code)[] roles) => new(
        roles.ToDictionary(role => role.Role, role => role.Code, StringComparer.Ordinal),
        roles.Select(role => role.Code).ToHashSet(StringComparer.Ordinal));

    private static List<(string, decimal, decimal)> Lines(JournalPosting posting) =>
        [.. posting.Lines.Select(line => (line.Account.Value, line.Debit, line.Credit))];

    private static StockMoved Count(decimal quantity, decimal cost) => new(
        Guid.CreateVersion7(),
        new TenantId(Guid.CreateVersion7()),
        Guid.CreateVersion7(),
        StockMovementKinds.CountAdjustment,
        Guid.CreateVersion7(),
        Guid.CreateVersion7(),
        quantity,
        new Money(cost, Azn),
        NightInBaku,
        null,
        Guid.CreateVersion7(),
        new DateOnly(2027, 1, 1));
}
