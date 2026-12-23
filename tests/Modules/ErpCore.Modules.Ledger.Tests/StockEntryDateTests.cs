using System.Text.Json;
using ErpCore.Modules.Inventory.Contracts;
using ErpCore.Modules.Ledger.Application;
using ErpCore.SharedKernel;

namespace ErpCore.Modules.Ledger.Tests;

/// <summary>The date of a stock movement's journal entry (GH #53): the company's date the event carries.</summary>
public sealed class StockEntryDateTests
{
    private static readonly Currency Azn = new("AZN");

    private static readonly Chart Chart = new(
        new Dictionary<string, string>(StringComparer.Ordinal) { ["inventory"] = "205", ["grni"] = "531" },
        new HashSet<string>(StringComparer.Ordinal) { "205", "531" });

    // 00:30 on 1 January 2027 in Baku; still 31 December in UTC.
    private static readonly DateTimeOffset NightInBaku = new(2026, 12, 31, 20, 30, 0, TimeSpan.Zero);

    [Fact]
    public void The_entry_takes_the_date_the_event_carries()
    {
        var posting = PostingRules.For(Receipt(new DateOnly(2027, 1, 1)), Chart, Azn);

        Assert.Equal(new DateOnly(2027, 1, 1), posting.Value.Date);
    }

    [Fact]
    public void An_event_stored_without_a_date_keeps_the_utc_date()
    {
        // A failed posting is retried from its stored body, which an older build wrote without the member.
        var stored = JsonSerializer.SerializeToNode(Receipt(null))!.AsObject();
        Assert.True(stored.Remove(nameof(StockMoved.DocumentDate)));
        var read = stored.Deserialize<StockMoved>()!;
        Assert.Null(read.DocumentDate);

        var posting = PostingRules.For(Receipt(read.DocumentDate), Chart, Azn);

        Assert.Equal(new DateOnly(2026, 12, 31), posting.Value.Date);
    }

    private static StockMoved Receipt(DateOnly? documentDate) => new(
        Guid.CreateVersion7(),
        new TenantId(Guid.CreateVersion7()),
        Guid.CreateVersion7(),
        StockMovementKinds.Receipt,
        Guid.CreateVersion7(),
        Guid.CreateVersion7(),
        1m,
        new Money(10m, Azn),
        NightInBaku,
        null,
        Guid.CreateVersion7(),
        documentDate);
}
