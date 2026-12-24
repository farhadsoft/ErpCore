using ErpCore.Modules.Inventory.Contracts;
using ErpCore.Modules.Ledger.Application;
using ErpCore.Modules.Ledger.Domain;
using ErpCore.SharedKernel;

namespace ErpCore.Modules.Ledger.Tests;

/// <summary>A cancelled opening leaves the accounts it was booked to, whatever the roles point at by then.</summary>
public sealed class OpeningCancelPostingTests
{
    private static readonly Currency Azn = new("AZN");

    // Both roles were re-pointed after the opening was booked to 205 and 341.
    private static readonly Chart Remapped = new(
        new Dictionary<string, string>(StringComparer.Ordinal) { ["inventory"] = "3993", ["opening_balance"] = "3994" },
        new HashSet<string>(StringComparer.Ordinal) { "205", "341", "3993", "3994" });

    private static readonly JournalLine[] Booked =
    [
        JournalLine.DebitOf(new AccountCode("205"), 10m, Azn),
        JournalLine.CreditOf(new AccountCode("341"), 10m, Azn),
    ];

    [Fact]
    public void The_cancel_mirrors_the_stored_lines()
    {
        var posting = PostingRules.ForOpeningCancel(Cancel(10m), Booked, Azn, "en");

        Assert.Equal(
            [
                JournalLine.CreditOf(new AccountCode("205"), 10m, Azn),
                JournalLine.DebitOf(new AccountCode("341"), 10m, Azn),
            ],
            posting.Value.Lines);
    }

    [Fact]
    public void Without_the_stored_entry_the_cancel_is_refused_and_never_booked_by_role()
    {
        var mirrored = PostingRules.ForOpeningCancel(Cancel(10m), [], Azn, "en");
        var byRole = PostingRules.For(Cancel(10m), Remapped, Azn);

        Assert.Equal("ledger.original_entry_missing", mirrored.Error?.Code);
        Assert.Equal("ledger.original_entry_missing", byRole.Error?.Code);
    }

    [Fact]
    public void A_cancel_without_a_value_books_nothing()
    {
        var posting = PostingRules.ForOpeningCancel(Cancel(0m), [], Azn, "en");

        Assert.True(posting.Value.IsEmpty);
    }

    private static StockMoved Cancel(decimal value) => new(
        Guid.CreateVersion7(),
        new TenantId(Guid.CreateVersion7()),
        Guid.CreateVersion7(),
        StockMovementKinds.OpeningCancel,
        Guid.CreateVersion7(),
        Guid.CreateVersion7(),
        -1m,
        new Money(-value, Azn),
        new DateTimeOffset(2026, 12, 23, 8, 0, 0, TimeSpan.Zero),
        null,
        Guid.CreateVersion7(),
        new DateOnly(2026, 12, 23),
        Guid.CreateVersion7());
}
