using ErpCore.Modules.Inventory.Contracts;
using ErpCore.Modules.Ledger.Application;
using ErpCore.Modules.Ledger.Contracts;
using ErpCore.Modules.Ledger.Domain;
using ErpCore.Modules.Ledger.Infrastructure;
using ErpCore.SharedKernel;

namespace ErpCore.Modules.Ledger.Tests;

/// <summary>
/// Posting rule for a cancelled goods receipt (plan PR 7a): Dr grni c, Cr inventory v, difference d = c - v to cogs with the
/// balancing sign, zero lines omitted.
/// </summary>
public sealed class ReceiptCancelPostingRulesTests
{
    private static readonly Currency Azn = new("AZN");

    private static readonly DateOnly CancelDay = new(2026, 12, 26);

    private static readonly Chart AzChart = new(
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["inventory"] = "205",
            ["grni"] = "531",
            ["cogs"] = "701",
        },
        new HashSet<string>(StringComparer.Ordinal) { "205", "531", "701" },
        "az");

    [Fact]
    public void Equal_receipt_and_stock_costs_debit_grni_and_credit_inventory_without_cogs()
    {
        var posting = PostingRules.For(Cancel(stockValueOut: 1000m, receiptCost: new Money(1000m, Azn)), AzChart, Azn);

        Assert.True(posting.IsSuccess, posting.Error?.Message);
        Assert.Equal(LedgerSourceTypes.InventoryMovement, posting.Value.SourceType);
        Assert.Equal(CancelDay, posting.Value.Date);
        AssertBalanced(posting.Value);
        Assert.Equal(
            [
                JournalLine.DebitOf(new AccountCode("531"), 1000m, Azn),
                JournalLine.CreditOf(new AccountCode("205"), 1000m, Azn),
            ],
            posting.Value.Lines);
    }

    [Fact]
    public void Positive_difference_credits_cogs()
    {
        // Case 3: c = 200, v = 150 -> d = +50 -> Dr 531 200, Cr 205 150, Cr 701 50.
        var posting = PostingRules.For(Cancel(stockValueOut: 150m, receiptCost: new Money(200m, Azn)), AzChart, Azn);

        Assert.True(posting.IsSuccess, posting.Error?.Message);
        AssertBalanced(posting.Value);
        Assert.Equal(
            [
                JournalLine.DebitOf(new AccountCode("531"), 200m, Azn),
                JournalLine.CreditOf(new AccountCode("205"), 150m, Azn),
                JournalLine.CreditOf(new AccountCode("701"), 50m, Azn),
            ],
            posting.Value.Lines);
    }

    [Fact]
    public void Negative_difference_debits_cogs()
    {
        // Case 4: c = 100, v = 150 -> d = -50 -> Dr 531 100, Cr 205 150, Dr 701 50.
        var posting = PostingRules.For(Cancel(stockValueOut: 150m, receiptCost: new Money(100m, Azn)), AzChart, Azn);

        Assert.True(posting.IsSuccess, posting.Error?.Message);
        AssertBalanced(posting.Value);
        Assert.Equal(
            [
                JournalLine.DebitOf(new AccountCode("531"), 100m, Azn),
                JournalLine.CreditOf(new AccountCode("205"), 150m, Azn),
                JournalLine.DebitOf(new AccountCode("701"), 50m, Azn),
            ],
            posting.Value.Lines);
    }

    [Fact]
    public void Zero_stock_value_with_positive_receipt_cost_still_posts_grni_against_cogs()
    {
        // The early exit for a zero TotalCost does not apply to receipt_cancel when c > 0.
        var posting = PostingRules.For(Cancel(stockValueOut: 0m, receiptCost: new Money(100m, Azn)), AzChart, Azn);

        Assert.True(posting.IsSuccess, posting.Error?.Message);
        AssertBalanced(posting.Value);
        Assert.Equal(
            [
                JournalLine.DebitOf(new AccountCode("531"), 100m, Azn),
                JournalLine.CreditOf(new AccountCode("701"), 100m, Azn),
            ],
            posting.Value.Lines);
    }

    [Fact]
    public void Zero_receipt_cost_with_positive_stock_value_posts_cogs_against_inventory()
    {
        var posting = PostingRules.For(Cancel(stockValueOut: 50m, receiptCost: new Money(0m, Azn)), AzChart, Azn);

        Assert.True(posting.IsSuccess, posting.Error?.Message);
        AssertBalanced(posting.Value);
        Assert.Equal(
            [
                JournalLine.CreditOf(new AccountCode("205"), 50m, Azn),
                JournalLine.DebitOf(new AccountCode("701"), 50m, Azn),
            ],
            posting.Value.Lines);
    }

    [Fact]
    public void Both_costs_zero_posts_nothing()
    {
        var posting = PostingRules.For(Cancel(stockValueOut: 0m, receiptCost: new Money(0m, Azn)), AzChart, Azn);

        Assert.True(posting.IsSuccess, posting.Error?.Message);
        Assert.True(posting.Value.IsEmpty);
    }

    [Fact]
    public void Missing_receipt_cost_is_refused()
    {
        var posting = PostingRules.For(Cancel(stockValueOut: 100m, receiptCost: null), AzChart, Azn);

        Assert.True(posting.IsFailure);
        Assert.Equal("ledger.receipt_cost_invalid", posting.Error?.Code);
    }

    [Fact]
    public void Negative_receipt_cost_is_refused()
    {
        var posting = PostingRules.For(Cancel(stockValueOut: 100m, receiptCost: new Money(-10m, Azn)), AzChart, Azn);

        Assert.True(posting.IsFailure);
        Assert.Equal("ledger.receipt_cost_invalid", posting.Error?.Code);
    }

    [Fact]
    public void Receipt_cost_in_another_currency_is_refused()
    {
        var posting = PostingRules.For(Cancel(stockValueOut: 100m, receiptCost: new Money(100m, new Currency("USD"))), AzChart, Azn);

        Assert.True(posting.IsFailure);
        Assert.Equal("ledger.currency_mismatch", posting.Error?.Code);
    }

    [Fact]
    public void Positive_total_cost_is_refused()
    {
        var moved = Cancel(stockValueOut: 0m, receiptCost: new Money(100m, Azn)) with { TotalCost = new Money(10m, Azn) };

        var posting = PostingRules.For(moved, AzChart, Azn);

        Assert.True(posting.IsFailure);
        Assert.Equal("ledger.receipt_cost_invalid", posting.Error?.Code);
    }

    [Fact]
    public void Old_stored_payload_without_receipt_cost_deserializes_and_new_payload_round_trips()
    {
        const string legacyJson =
            """{"movementId":"0199f000-0000-7000-8000-000000000002","tenantId":{"value":"0199f000-0000-7000-8000-000000000001"},"documentId":"0199f000-0000-7000-8000-000000000003","kind":"receipt","warehouseId":"0199f000-0000-7000-8000-000000000004","productId":"0199f000-0000-7000-8000-000000000005","quantity":5,"totalCost":{"amount":50,"currency":"AZN"},"occurredAt":"2026-12-26T08:00:00+00:00","sourceKey":null,"actorUserId":null,"documentDate":"2026-12-26","reversesMovementId":null}""";

        var legacy = LedgerPayload.Deserialize<StockMoved>(legacyJson, Azn);
        Assert.NotNull(legacy);
        Assert.Null(legacy.ReceiptCost);
        Assert.Equal(50m, legacy.TotalCost.Amount);

        var cancel = Cancel(stockValueOut: 150m, receiptCost: new Money(200m, Azn));
        var roundTripped = LedgerPayload.Deserialize<StockMoved>(LedgerPayload.Serialize(cancel), Azn);
        Assert.Equal(cancel, roundTripped);
    }

    private static StockMoved Cancel(decimal stockValueOut, Money? receiptCost) => new(
        Guid.CreateVersion7(),
        new TenantId(Guid.CreateVersion7()),
        Guid.CreateVersion7(),
        StockMovementKinds.ReceiptCancel,
        Guid.CreateVersion7(),
        Guid.CreateVersion7(),
        -10m,
        new Money(-stockValueOut, Azn),
        new DateTimeOffset(2026, 12, 26, 9, 0, 0, TimeSpan.Zero),
        null,
        Guid.CreateVersion7(),
        CancelDay,
        ReversesMovementId: null,
        ReceiptCost: receiptCost);

    private static void AssertBalanced(JournalPosting posting)
    {
        Assert.Equal(posting.Lines.Sum(line => line.Debit), posting.Lines.Sum(line => line.Credit));
        Assert.True(posting.Lines.All(line => line.Debit > 0m || line.Credit > 0m));
    }
}
