using System.Text.Json;
using ErpCore.Modules.Ledger.Application;
using ErpCore.Modules.Payments.Contracts;
using ErpCore.SharedKernel;

namespace ErpCore.Modules.Ledger.Tests;

/// <summary>An expense in the ledger (GH #81): which accounts, which side, and which chart knows them.</summary>
public sealed class ExpensePostingRulesTests
{
    private static readonly Currency Azn = new("AZN");

    private static readonly (string Role, string Code)[] AllRoles =
        [("expense_transport", "711"), ("expense_other", "721"), ("cash", "221"), ("bank", "223")];

    [Theory]
    [InlineData("rent", "cash", "721", "221")]
    [InlineData("salary", "cash", "721", "221")]
    [InlineData("transport", "cash", "711", "221")]
    [InlineData("utilities", "cash", "721", "221")]
    [InlineData("other", "cash", "721", "221")]
    [InlineData("rent", "bank", "721", "223")]
    [InlineData("transport", "bank", "711", "223")]
    public void An_expense_debits_its_categorys_account_against_the_money(string category, string method, string debit, string credit)
    {
        var posting = PostingRules.For(Expense(category, method), ChartOf(AllRoles), Azn).Value;

        Assert.Equal(
            [(debit, 12.30m, 0m), (credit, 0m, 12.30m)],
            posting.Lines.Select(line => (line.Account.Value, line.Debit, line.Credit)));
        Assert.Equal(new DateOnly(2026, 12, 23), posting.Date);
    }

    [Theory]
    [InlineData("transport", "cash", "expense_transport")]
    [InlineData("rent", "cash", "expense_other")]
    [InlineData("rent", "cash", "cash")]
    [InlineData("rent", "bank", "bank")]
    public void A_missing_role_is_refused(string category, string method, string missing)
    {
        var posting = PostingRules.For(Expense(category, method), ChartOf([.. AllRoles.Where(role => role.Role != missing)]), Azn);

        Assert.True(posting.IsFailure);
        Assert.Equal("ledger.role_unmapped", posting.Error!.Code);
        Assert.Contains($"'{missing}'", posting.Error.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("az", "711", "721")]
    [InlineData("ua", "93", "92")]
    public void The_template_maps_both_roles_to_expense_accounts(string template, string transport, string other)
    {
        using var document = Template(template);
        var roles = document.RootElement.GetProperty("roles");
        var types = document.RootElement.GetProperty("accounts").EnumerateArray()
            .ToDictionary(account => account.GetProperty("code").GetString()!, account => account.GetProperty("type").GetString()!);

        Assert.Equal((transport, other), (roles.GetProperty("expense_transport").GetString(), roles.GetProperty("expense_other").GetString()));
        Assert.Equal(("expense", "expense"), (types[transport], types[other]));
    }

    // Their accountants have not confirmed an account yet, so an expense there waits until the company chooses one.
    [Theory]
    [InlineData("pl")]
    [InlineData("de-skr03")]
    public void The_other_templates_leave_both_roles_to_the_company(string template)
    {
        using var document = Template(template);

        Assert.DoesNotContain(document.RootElement.GetProperty("roles").EnumerateObject(), role => role.Name.StartsWith("expense_", StringComparison.Ordinal));
    }

    private static JsonDocument Template(string name)
    {
        using var stream = typeof(LedgerModule).Assembly.GetManifestResourceStream($"charts/{name}.json")!;
        return JsonDocument.Parse(stream);
    }

    private static Chart ChartOf(params (string Role, string Code)[] roles) => new(
        roles.ToDictionary(role => role.Role, role => role.Code, StringComparer.Ordinal),
        roles.Select(role => role.Code).ToHashSet(StringComparer.Ordinal));

    private static ExpenseRecorded Expense(string category, string method) => new(
        Guid.CreateVersion7(), new TenantId(Guid.CreateVersion7()), "XR/2026/0001", category, new DateOnly(2026, 12, 23), method,
        new Money(12.30m, Azn), null);
}
