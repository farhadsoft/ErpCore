using ErpCore.Modules.Ledger.Application;
using ErpCore.Modules.Payments.Contracts;
using ErpCore.SharedKernel;

namespace ErpCore.Modules.Ledger.Tests;

/// <summary>A payment and an opening debt to a supplier in the ledger (GH #81): which accounts, which side, and which words.</summary>
public sealed class SupplierPaymentPostingRulesTests
{
    private static readonly Currency Azn = new("AZN");

    private static readonly DateOnly Day = new(2026, 12, 23);

    private static readonly (string Role, string Code)[] AllRoles = [("grni", "531"), ("opening_balance", "000"), ("cash", "221"), ("bank", "223")];

    [Theory]
    [InlineData("cash", "221", "az", "Təchizatçıya ödəniş TO/2026/0001")]
    [InlineData("bank", "223", "az", "Təchizatçıya ödəniş TO/2026/0001")]
    [InlineData("bank", "223", "en", "Payment to supplier TO/2026/0001")]
    public void A_payment_lowers_the_debt_and_the_money(string method, string money, string language, string text) =>
        AssertPosted(PostingRules.For(Paid(method), ChartOf(language, AllRoles), Azn), "531", money, text);

    [Theory]
    [InlineData("az", "Təchizatçıya ilkin borc")]
    [InlineData("en", "Opening debt to a supplier")]
    public void An_opening_debt_goes_against_the_opening_balances(string language, string text) =>
        AssertPosted(PostingRules.For(Owed(Azn), ChartOf(language, AllRoles), Azn), "000", "531", text);

    [Theory]
    [InlineData("cash")]
    [InlineData("grni")]
    [InlineData("opening_balance")]
    public void A_missing_role_is_refused(string missing)
    {
        var chart = ChartOf("az", [.. AllRoles.Where(role => role.Role != missing)]);
        var posting = missing == "opening_balance" ? PostingRules.For(Owed(Azn), chart, Azn) : PostingRules.For(Paid("cash"), chart, Azn);

        Assert.Equal("ledger.role_unmapped", posting.Error?.Code);
        Assert.Contains($"'{missing}'", posting.Error!.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void An_opening_debt_in_another_currency_is_refused() =>
        Assert.Equal("ledger.currency_mismatch", PostingRules.For(Owed(new Currency("EUR")), ChartOf("az", AllRoles), Azn).Error?.Code);

    private static void AssertPosted(Result<JournalPosting> posting, string debit, string credit, string text)
    {
        Assert.Equal(
            [(debit, 12.30m, 0m), (credit, 0m, 12.30m)],
            posting.Value.Lines.OrderByDescending(line => line.Debit).Select(line => (line.Account.Value, line.Debit, line.Credit)));
        Assert.Equal((Day, text), (posting.Value.Date, posting.Value.Description));
    }

    private static Chart ChartOf(string language, (string Role, string Code)[] roles) => new(
        roles.ToDictionary(role => role.Role, role => role.Code, StringComparer.Ordinal),
        roles.Select(role => role.Code).ToHashSet(StringComparer.Ordinal),
        language);

    private static SupplierPaid Paid(string method) => new(
        Guid.CreateVersion7(), new TenantId(Guid.CreateVersion7()), Guid.CreateVersion7(), "TO/2026/0001", Day, method, new Money(12.30m, Azn), null);

    private static SupplierOpeningDebtRecorded Owed(Currency currency) => new(
        Guid.CreateVersion7(), new TenantId(Guid.CreateVersion7()), Guid.CreateVersion7(), Day, new Money(12.30m, currency), null);
}
