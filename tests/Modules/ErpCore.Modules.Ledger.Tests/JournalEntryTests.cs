using ErpCore.Modules.Ledger.Domain;
using ErpCore.SharedKernel;
using FsCheck.Xunit;

namespace ErpCore.Modules.Ledger.Tests;

public sealed class JournalEntryTests
{
    private static readonly TenantId Tenant = TenantId.New();
    private static readonly DateOnly Day = new(2026, 3, 1);
    private static readonly Currency Pln = new("PLN");

    private const string Description = "Test entry";

    private const string Source = "test.entry";

    private static readonly Guid Event = Guid.CreateVersion7();

    private static readonly DateTimeOffset Now = new(2026, 3, 1, 12, 0, 0, TimeSpan.Zero);

    [Property(Arbitrary = [typeof(JournalGenerators)])]
    internal bool Balanced_lines_create_an_entry_whose_debits_equal_its_credits(BalancedLines input)
    {
        var result = JournalEntry.Create(Tenant, Day, input.Lines, Description, Source, Event, Now);

        return result.IsSuccess
            && result.Value.Lines.Sum(l => l.Debit) == result.Value.Lines.Sum(l => l.Credit)
            && result.Value.Lines.Count == input.Lines.Count;
    }

    [Property(Arbitrary = [typeof(JournalGenerators)])]
    internal bool Unbalanced_lines_are_rejected(UnbalancedLines input)
    {
        var result = JournalEntry.Create(Tenant, Day, input.Lines, Description, Source, Event, Now);

        return result.IsFailure && result.Error!.Code == "ledger.unbalanced";
    }

    [Property(Arbitrary = [typeof(JournalGenerators)])]
    internal bool An_entry_and_its_reversal_net_to_zero_on_every_account(BalancedLines input)
    {
        var entry = JournalEntry.Create(Tenant, Day, input.Lines, Description, Source, Event, Now).Value;
        var reversal = entry.Reverse(Day.AddDays(1));

        var netPerAccount = entry.Lines.Concat(reversal.Lines)
            .GroupBy(l => l.Account)
            .Select(g => g.Sum(l => l.Debit - l.Credit));

        return netPerAccount.All(net => net == 0m)
            && reversal.ReversesEntryId == entry.Id
            && reversal.Id != entry.Id
            && reversal.TenantId == entry.TenantId
            && reversal.Lines.Sum(l => l.Debit) == reversal.Lines.Sum(l => l.Credit);
    }

    [Fact]
    public void An_entry_needs_at_least_two_lines()
    {
        var result = JournalEntry.Create(Tenant, Day, [Debit("100", 10m)], Description, Source, Event, Now);

        Assert.Equal("ledger.too_few_lines", result.Error?.Code);
    }

    [Fact]
    public void A_line_cannot_be_both_debit_and_credit()
    {
        var both = new JournalLine(new AccountCode("100"), 10m, 10m, Pln);

        var result = JournalEntry.Create(Tenant, Day, [both, Credit("221", 0m)], Description, Source, Event, Now);

        Assert.Equal("ledger.line_on_both_sides", result.Error?.Code);
    }

    [Fact]
    public void Amounts_in_different_currencies_are_rejected()
    {
        var eur = JournalLine.CreditOf(new AccountCode("221"), 10m, new Currency("EUR"));

        var result = JournalEntry.Create(Tenant, Day, [Debit("100", 10m), eur], Description, Source, Event, Now);

        Assert.Equal("ledger.currency_mismatch", result.Error?.Code);
    }

    [Fact]
    public void Negative_amounts_are_rejected()
    {
        var result = JournalEntry.Create(Tenant, Day, [Debit("100", -10m), Credit("221", -10m)], Description, Source, Event, Now);

        Assert.Equal("ledger.negative_amount", result.Error?.Code);
    }

    [Fact]
    public void A_failed_creation_has_no_value()
    {
        var result = JournalEntry.Create(Tenant, Day, [Debit("100", 10m), Credit("221", 5m)], Description, Source, Event, Now);

        Assert.Throws<InvalidOperationException>(() => result.Value);
    }

    private static JournalLine Debit(string account, decimal amount) =>
        JournalLine.DebitOf(new AccountCode(account), amount, Pln);

    private static JournalLine Credit(string account, decimal amount) =>
        JournalLine.CreditOf(new AccountCode(account), amount, Pln);
}
