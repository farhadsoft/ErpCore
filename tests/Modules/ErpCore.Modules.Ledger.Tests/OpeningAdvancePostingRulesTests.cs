using ErpCore.Modules.Ledger.Application;
using ErpCore.Modules.Payments.Contracts;
using ErpCore.SharedKernel;

namespace ErpCore.Modules.Ledger.Tests;

/// <summary>A customer's old advance in the ledger: which accounts, which side, which source type and which text.</summary>
public sealed class OpeningAdvancePostingRulesTests
{
    private static readonly Currency Azn = new("AZN");

    private static readonly DateOnly Start = new(2027, 1, 1);

    private static readonly (string Role, string Code)[] AllRoles =
        [("customer_advances", "543"), ("opening_balance", "000"), ("revenue_goods", "601")];

    [Fact]
    public void An_old_advance_debits_the_opening_balances_account_against_customer_advances()
    {
        var recorded = Recorded();

        var posting = PostingRules.For(recorded, ChartOf("en"), Azn).Value;

        Assert.Equal(
            [("000", 50m, 0m), ("543", 0m, 50m)],
            posting.Lines.Select(line => (line.Account.Value, line.Debit, line.Credit)));
        Assert.Equal(("payments.opening_advance", recorded.AdvanceId, Start), (posting.SourceType, posting.SourceEventId, posting.Date));
    }

    [Theory]
    [InlineData("en", "Opening advance of a customer, AV-17")]
    [InlineData("az", "Müştərinin ilkin avansı, AV-17")]
    public void The_entry_names_the_old_document_in_the_books_language(string language, string description) =>
        Assert.Equal(description, PostingRules.For(Recorded(), ChartOf(language), Azn).Value.Description);

    [Theory]
    [InlineData("customer_advances")]
    [InlineData("opening_balance")]
    public void Without_either_account_it_is_refused(string role)
    {
        var posting = PostingRules.For(Recorded(), ChartOf("en", without: role), Azn);

        Assert.Equal("ledger.role_unmapped", posting.Error?.Code);
        Assert.Contains($"'{role}'", posting.Error!.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Another_currency_than_the_companys_is_refused() =>
        Assert.Equal("ledger.currency_mismatch", PostingRules.For(Recorded(), ChartOf("en"), new Currency("UAH")).Error?.Code);

    private static CustomerOpeningAdvanceRecorded Recorded() =>
        new(Guid.CreateVersion7(), new TenantId(Guid.CreateVersion7()), Guid.CreateVersion7(), "AV-17", Start, new Money(50m, Azn), null);

    private static Chart ChartOf(string language, string? without = null)
    {
        var roles = AllRoles.Where(role => role.Role != without).ToList();
        return new Chart(
            roles.ToDictionary(role => role.Role, role => role.Code, StringComparer.Ordinal),
            roles.Select(role => role.Code).ToHashSet(StringComparer.Ordinal),
            language);
    }
}
