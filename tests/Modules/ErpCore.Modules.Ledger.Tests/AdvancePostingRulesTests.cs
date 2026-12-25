using ErpCore.Modules.Ledger.Application;
using ErpCore.Modules.Payments.Contracts;
using ErpCore.SharedKernel;

namespace ErpCore.Modules.Ledger.Tests;

/// <summary>Customer advances in the ledger: which accounts, which side, which source type and which text.</summary>
public sealed class AdvancePostingRulesTests
{
    private static readonly Currency Azn = new("AZN");

    private static readonly DateOnly On = new(2027, 1, 10);

    private static readonly (string Role, string Code)[] AllRoles =
        [("cash", "221"), ("bank", "223"), ("receivables", "211"), ("customer_advances", "543")];

    [Theory]
    [InlineData("cash", "221")]
    [InlineData("card", "223")]
    [InlineData("bank", "223")]
    public void A_received_advance_debits_the_money_account_against_the_advances(string method, string money)
    {
        var received = Received(method);

        var posting = PostingRules.For(received, ChartOf("en"), Azn).Value;

        Assert.Equal([(money, 50m, 0m), ("543", 0m, 50m)], Lines(posting));
        Assert.Equal(("payments.advance", received.AdvanceId, On), (posting.SourceType, posting.SourceEventId, posting.Date));
    }

    [Theory]
    [InlineData("cash", "221")]
    [InlineData("card", "223")]
    [InlineData("bank", "223")]
    public void An_advance_given_back_debits_the_advances_against_the_money_account(string method, string money)
    {
        var refunded = Refunded(method);

        var posting = PostingRules.For(refunded, ChartOf("en"), Azn).Value;

        Assert.Equal([("543", 50m, 0m), (money, 0m, 50m)], Lines(posting));
        Assert.Equal(("payments.advance_refund", refunded.RefundId, On), (posting.SourceType, posting.SourceEventId, posting.Date));
    }

    [Fact]
    public void An_applied_advance_debits_the_advances_against_receivables_and_moves_no_money()
    {
        var applied = Applied();

        var posting = PostingRules.For(applied, ChartOf("en"), Azn).Value;

        Assert.Equal([("543", 50m, 0m), ("211", 0m, 50m)], Lines(posting));
        Assert.Equal(("payments.advance_application", applied.ApplicationId, On), (posting.SourceType, posting.SourceEventId, posting.Date));
    }

    [Fact]
    public void Without_an_account_for_advances_each_of_the_three_is_refused()
    {
        var chart = ChartOf("en", without: "customer_advances");

        Assert.All(
            new[]
            {
                PostingRules.For(Received("cash"), chart, Azn),
                PostingRules.For(Refunded("cash"), chart, Azn),
                PostingRules.For(Applied(), chart, Azn),
            },
            posting =>
            {
                Assert.Equal("ledger.role_unmapped", posting.Error?.Code);
                Assert.Contains("'customer_advances'", posting.Error!.Message, StringComparison.Ordinal);
            });
    }

    [Fact]
    public void Another_currency_than_the_companys_is_refused()
    {
        var chart = ChartOf("en");
        var pln = new Currency("PLN");

        Assert.Equal("ledger.currency_mismatch", PostingRules.For(Received("cash"), chart, pln).Error?.Code);
        Assert.Equal("ledger.currency_mismatch", PostingRules.For(Refunded("cash"), chart, pln).Error?.Code);
        Assert.Equal("ledger.currency_mismatch", PostingRules.For(Applied(), chart, pln).Error?.Code);
    }

    [Theory]
    [InlineData("en", "Advance received (cash)", "Advance given back (cash)", "Paid from advance, invoice FV/1", "Paid from advance")]
    [InlineData("az", "Alınmış avans (nağd)", "Avansın qaytarılması (nağd)", "Avansdan ödəniş, qaimə FV/1", "Avansdan ödəniş")]
    public void The_entries_describe_themselves_in_the_books_language(
        string language,
        string received,
        string refunded,
        string applied,
        string appliedWithoutNumber)
    {
        var chart = ChartOf(language);

        Assert.Equal(received, PostingRules.For(Received("cash"), chart, Azn).Value.Description);
        Assert.Equal(refunded, PostingRules.For(Refunded("cash"), chart, Azn).Value.Description);
        Assert.Equal(applied, PostingRules.For(Applied(), chart, Azn, "FV/1").Value.Description);
        Assert.Equal(appliedWithoutNumber, PostingRules.For(Applied(), chart, Azn).Value.Description);
    }

    private static AdvanceReceived Received(string method) =>
        new(Guid.CreateVersion7(), new TenantId(Guid.CreateVersion7()), Guid.CreateVersion7(), On, method, new Money(50m, Azn), null);

    private static AdvanceRefunded Refunded(string method) =>
        new(Guid.CreateVersion7(), new TenantId(Guid.CreateVersion7()), Guid.CreateVersion7(), On, method, new Money(50m, Azn), null);

    private static AdvanceApplied Applied() =>
        new(Guid.CreateVersion7(), new TenantId(Guid.CreateVersion7()), Guid.CreateVersion7(), Guid.CreateVersion7(), On, new Money(50m, Azn), null);

    private static Chart ChartOf(string language, string? without = null)
    {
        var roles = AllRoles.Where(role => role.Role != without).ToList();
        return new Chart(
            roles.ToDictionary(role => role.Role, role => role.Code, StringComparer.Ordinal),
            roles.Select(role => role.Code).ToHashSet(StringComparer.Ordinal),
            language);
    }

    private static List<(string, decimal, decimal)> Lines(JournalPosting posting) =>
        [.. posting.Lines.Select(line => (line.Account.Value, line.Debit, line.Credit))];
}
