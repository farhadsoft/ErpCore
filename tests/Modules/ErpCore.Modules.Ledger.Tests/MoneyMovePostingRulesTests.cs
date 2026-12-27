using System.Text.Json;
using ErpCore.Modules.Ledger.Application;
using ErpCore.Modules.Payments.Contracts;
using ErpCore.SharedKernel;

namespace ErpCore.Modules.Ledger.Tests;

/// <summary>A transfer with the bank and the owner's money in the ledger (GH #81): which accounts, which side, and which chart knows them.</summary>
public sealed class MoneyMovePostingRulesTests
{
    private static readonly Currency Azn = new("AZN");

    private static readonly DateOnly Day = new(2026, 12, 23);

    private static readonly (string Role, string Code)[] AllRoles = [("owner_money", "002"), ("cash", "221"), ("bank", "223")];

    [Theory]
    [InlineData("cash", "bank", "223", "221", "az", "Pul köçürməsi PK/2026/0001 (kassadan banka)")]
    [InlineData("bank", "cash", "221", "223", "az", "Pul köçürməsi PK/2026/0001 (bankdan kassaya)")]
    [InlineData("cash", "bank", "223", "221", "en", "Transfer PK/2026/0001 (till to bank)")]
    [InlineData("bank", "cash", "221", "223", "en", "Transfer PK/2026/0001 (bank to till)")]
    public void A_transfer_debits_where_the_money_went(string from, string to, string debit, string credit, string language, string text)
    {
        var posting = PostingRules.For(Transfer(from, to), ChartOf(language, AllRoles), Azn).Value;

        Assert.Equal(
            [(debit, 12.30m, 0m), (credit, 0m, 12.30m)],
            posting.Lines.OrderByDescending(line => line.Debit).Select(line => (line.Account.Value, line.Debit, line.Credit)));
        Assert.Equal((Day, text), (posting.Date, posting.Description));
    }

    [Theory]
    [InlineData(true, "cash", "221", "002", "az", "Sahibkar pul qoydu SP/2026/0001")]
    [InlineData(false, "cash", "002", "221", "az", "Sahibkar pul götürdü SP/2026/0001")]
    [InlineData(true, "bank", "223", "002", "en", "Money from the owner SP/2026/0001")]
    [InlineData(false, "bank", "002", "223", "en", "Money to the owner SP/2026/0001")]
    public void The_owners_money_goes_against_its_own_account(bool moneyIn, string method, string debit, string credit, string language, string text)
    {
        var posting = PostingRules.For(Owner(moneyIn, method), ChartOf(language, AllRoles), Azn).Value;

        Assert.Equal(
            [(debit, 12.30m, 0m), (credit, 0m, 12.30m)],
            posting.Lines.OrderByDescending(line => line.Debit).Select(line => (line.Account.Value, line.Debit, line.Credit)));
        Assert.Equal((Day, text), (posting.Date, posting.Description));
    }

    [Theory]
    [InlineData("cash")]
    [InlineData("bank")]
    [InlineData("owner_money")]
    public void A_missing_role_is_refused(string missing)
    {
        var chart = ChartOf("az", [.. AllRoles.Where(role => role.Role != missing)]);
        var posting = missing == "owner_money" ? PostingRules.For(Owner(true, "cash"), chart, Azn) : PostingRules.For(Transfer("cash", "bank"), chart, Azn);

        Assert.True(posting.IsFailure);
        Assert.Equal("ledger.role_unmapped", posting.Error!.Code);
        Assert.Contains($"'{missing}'", posting.Error.Message, StringComparison.Ordinal);
    }

    // AZ and UA hold the owner's money on an equity account; the German and Polish charts use an account owed to the owner.
    [Theory]
    [InlineData("az", "002", "equity")]
    [InlineData("ua", "002", "equity")]
    [InlineData("pl", "241", "liability")]
    [InlineData("de-skr03", "0730", "liability")]
    public void The_template_maps_the_owners_money_to_its_account(string template, string code, string type)
    {
        using var stream = typeof(LedgerModule).Assembly.GetManifestResourceStream($"charts/{template}.json")!;
        using var document = JsonDocument.Parse(stream);

        Assert.Equal(code, document.RootElement.GetProperty("roles").GetProperty("owner_money").GetString());
        var account = document.RootElement.GetProperty("accounts").EnumerateArray().Single(found => found.GetProperty("code").GetString() == code);
        Assert.Equal(type, account.GetProperty("type").GetString());
    }

    private static Chart ChartOf(string language, (string Role, string Code)[] roles) => new(
        roles.ToDictionary(role => role.Role, role => role.Code, StringComparer.Ordinal),
        roles.Select(role => role.Code).ToHashSet(StringComparer.Ordinal),
        language);

    private static MoneyTransferred Transfer(string from, string to) => new(
        Guid.CreateVersion7(), new TenantId(Guid.CreateVersion7()), "PK/2026/0001", Day, from, to, new Money(12.30m, Azn), null);

    private static OwnerMoneyRecorded Owner(bool moneyIn, string method) => new(
        Guid.CreateVersion7(), new TenantId(Guid.CreateVersion7()), "SP/2026/0001", Day, moneyIn, method, new Money(12.30m, Azn), null);
}
