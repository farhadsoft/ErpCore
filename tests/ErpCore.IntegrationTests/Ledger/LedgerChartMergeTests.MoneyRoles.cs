using System.Net;
using ErpCore.IntegrationTests.Sales;
using ErpCore.Modules.Payments.Contracts;
using ErpCore.SharedKernel;

namespace ErpCore.IntegrationTests.Ledger;

/// <summary>
/// The German and Polish templates map the roles that opening money, the owner's money and the expenses post to, so these book for
/// a new company and for one that already has journal entries.
/// </summary>
public sealed partial class LedgerChartMergeTests
{
    private static readonly string[] MoneyRoleNames = ["opening_balance", "owner_money", "expense_transport", "expense_other"];

    [Theory]
    [InlineData("DE", "EUR", "1000", "1200", "9000", "0730", "4730", "4905", false)]
    [InlineData("DE", "EUR", "1000", "1200", "9000", "0730", "4730", "4905", true)]
    [InlineData("PL", "PLN", "100", "120", "000", "241", "402", "409", false)]
    [InlineData("PL", "PLN", "100", "120", "000", "241", "402", "409", true)]
    public async Task Opening_money_the_owners_money_and_expenses_book(
        string country, string currency, string cash, string bank, string opening, string owner, string transport, string other, bool hasEntries)
    {
        string[] codes = [opening, owner, transport, other];
        await using var company = await CompanyAsync(country, currency);
        if (hasEntries)
        {
            await BecomeACompanyFromBeforeTheRolesAsync(company, currency, codes);
        }

        var money = new Money(12.30m, new Currency(currency));
        var day = new DateOnly(2026, 12, 10);
        await InvokeAsync(new OpeningMoneyRecorded(Guid.CreateVersion7(), company.Tenant, day, "cash", money, null));
        await InvokeAsync(new OwnerMoneyRecorded(Guid.CreateVersion7(), company.Tenant, "SP/1", day, true, "bank", money, null));
        await InvokeAsync(new ExpenseRecorded(Guid.CreateVersion7(), company.Tenant, "RX/1", "transport", day, "cash", money, null));
        await InvokeAsync(new ExpenseRecorded(Guid.CreateVersion7(), company.Tenant, "RX/2", "other", day, "bank", money, null));

        Assert.Empty(await StringsAsync(company, "SELECT error_code FROM ledger.posting_failures"));
        var roles = await RolesAsync(company);
        Assert.Equal(codes, MoneyRoleNames.Select(role => roles[role]));
        await using var reader = await OwnerAsync();
        Assert.Equal(
            new[]
            {
                $"{cash} 12.30|{opening} -12.30",
                $"{bank} 12.30|{owner} -12.30",
                $"{transport} 12.30|{cash} -12.30",
                $"{other} 12.30|{bank} -12.30",
            }.Order(StringComparer.Ordinal),
            (await TestDatabase.StringsAsync(
                reader,
                "SELECT string_agg(account_code || ' ' || (debit - credit)::text, '|' ORDER BY (debit - credit) DESC) "
                + "FROM ledger.journal_lines WHERE entry_id IN "
                + "(SELECT id FROM ledger.journal_entries WHERE source_type <> 'payments.payment') "
                + $"AND tenant_id = '{company.Tenant.Value}' GROUP BY entry_id",
                Ct)).Order(StringComparer.Ordinal));
    }

    [Theory]
    [InlineData("DE", "EUR", "4905")]
    [InlineData("PL", "PLN", "409")]
    public async Task A_companys_own_account_on_a_new_code_is_kept_and_the_retry_books_once_the_code_is_free(
        string country, string currency, string other)
    {
        await using var company = await CompanyAsync(country, currency);
        await BecomeACompanyFromBeforeTheRolesAsync(company, currency, [other]);
        await CreateAccountAsync(company, other, "Own account", "expense");

        await InvokeAsync(new ExpenseRecorded(
            Guid.CreateVersion7(), company.Tenant, "RX/1", "other", new DateOnly(2026, 12, 10), "cash",
            new Money(12.30m, new Currency(currency)), null));

        var failure = Assert.Single(await StringsAsync(company, "SELECT id::text FROM ledger.posting_failures"));
        Assert.Equal(["ledger.role_unmapped"], await StringsAsync(company, "SELECT error_code FROM ledger.posting_failures"));
        Assert.Equal(["Own account"], await StringsAsync(company, $"SELECT name FROM ledger.accounts WHERE code = '{other}'"));
        Assert.False((await RolesAsync(company)).ContainsKey("expense_other"));

        await DeleteAsync(company, [other]);
        var retried = await company.PostJsonAsync($"/api/ledger/posting-failures/{failure}/retry", new { });

        Assert.True(retried.StatusCode == HttpStatusCode.OK, await retried.Content.ReadAsStringAsync(Ct));
        Assert.Equal(other, (await RolesAsync(company))["expense_other"]);
    }

    /// <summary>A first posting, then the chart as the earlier template left it: without the given accounts and their roles.</summary>
    private async Task BecomeACompanyFromBeforeTheRolesAsync(SalesHarness company, string currency, string[] codes)
    {
        await InvokeAsync(CashPayment(company) with { Amount = new Money(50.00m, new Currency(currency)) });
        Assert.Equal(1L, await EntriesAsync(company));
        await DeleteAsync(company, codes);
    }

    private async Task DeleteAsync(SalesHarness company, string[] codes)
    {
        var list = string.Join(", ", codes.Select(code => $"'{code}'"));
        await using var owner = await OwnerAsync();
        await TestDatabase.ExecuteAsync(
            owner,
            $"DELETE FROM ledger.account_roles WHERE tenant_id = '{company.Tenant.Value}' AND account_code IN ({list}); "
            + $"DELETE FROM ledger.accounts WHERE tenant_id = '{company.Tenant.Value}' AND code IN ({list})",
            Ct);
    }
}
