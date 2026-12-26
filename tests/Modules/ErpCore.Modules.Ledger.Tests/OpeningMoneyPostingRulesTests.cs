using ErpCore.Modules.Ledger.Application;
using ErpCore.Modules.Payments.Contracts;
using ErpCore.SharedKernel;

namespace ErpCore.Modules.Ledger.Tests;

/// <summary>The cash and the bank money a company starts with, in the ledger: against the opening balances, never an income.</summary>
public sealed class OpeningMoneyPostingRulesTests
{
    private static readonly Currency Azn = new("AZN");

    private static readonly (string Role, string Code)[] AllRoles = [("opening_balance", "000"), ("cash", "221"), ("bank", "223")];

    [Theory]
    [InlineData("cash", "221", "az", "Kassanın ilkin qalığı")]
    [InlineData("bank", "223", "az", "Bankın ilkin qalığı")]
    [InlineData("cash", "221", "en", "Opening cash")]
    [InlineData("bank", "223", "en", "Opening bank balance")]
    public void An_opening_figure_debits_the_money_against_the_opening_balances(string method, string account, string language, string text)
    {
        var posting = PostingRules.For(Opening(method), ChartOf(language, AllRoles), Azn).Value;

        Assert.Equal(
            [(account, 120.50m, 0m), ("000", 0m, 120.50m)],
            posting.Lines.Select(line => (line.Account.Value, line.Debit, line.Credit)));
        Assert.Equal((new DateOnly(2026, 12, 1), text), (posting.Date, posting.Description));
    }

    [Theory]
    [InlineData("cash", "opening_balance")]
    [InlineData("cash", "cash")]
    [InlineData("bank", "bank")]
    public void A_missing_role_is_refused(string method, string missing)
    {
        var posting = PostingRules.For(Opening(method), ChartOf("az", [.. AllRoles.Where(role => role.Role != missing)]), Azn);

        Assert.True(posting.IsFailure);
        Assert.Equal("ledger.role_unmapped", posting.Error!.Code);
        Assert.Contains($"'{missing}'", posting.Error.Message, StringComparison.Ordinal);
    }

    private static Chart ChartOf(string language, (string Role, string Code)[] roles) => new(
        roles.ToDictionary(role => role.Role, role => role.Code, StringComparer.Ordinal),
        roles.Select(role => role.Code).ToHashSet(StringComparer.Ordinal),
        language);

    private static OpeningMoneyRecorded Opening(string method) => new(
        Guid.CreateVersion7(), new TenantId(Guid.CreateVersion7()), new DateOnly(2026, 12, 1), method, new Money(120.50m, Azn), null);
}
