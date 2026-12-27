using System.Globalization;
using System.Net;
using System.Text.Json;
using ErpCore.IntegrationTests.Sales;
using ErpCore.Modules.Payments.Contracts;
using ErpCore.SharedKernel;
using Microsoft.Extensions.DependencyInjection;
using Wolverine;
using static ErpCore.IntegrationTests.Payments.RefundCompany;

namespace ErpCore.IntegrationTests.Payments;

/// <summary>
/// An expense and its undo in the books. The Azerbaijani chart: 711 transport, 721 every other expense, 221 cash, 223 bank. The Polish
/// one leaves the expense accounts to the accountant, so an expense waits as a posting failure until they are chosen.
/// </summary>
public sealed class ExpenseLedgerTests(PostgresFixture postgres, RefundHost host) : IAsyncLifetime, IClassFixture<RefundHost>, IClassFixture<PostgresFixture>
{
    private static readonly string Day = Text(Today);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync() => await host.EnsureStartedAsync(postgres);

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    [Theory]
    [InlineData("transport", "cash", "711", "221", "nəqliyyat")]
    [InlineData("rent", "bank", "721", "223", "icarə")]
    public async Task An_expense_goes_to_its_categorys_account_and_the_undo_swaps_the_sides(
        string category, string method, string expense, string money, string word)
    {
        await using var company = await AzerbaijaniAsync();
        var row = await company.SpentAsync(Day, "12.30", category, method);

        Assert.Equal(new Dictionary<string, decimal> { [expense] = 12.30m, [money] = -12.30m }, await LinesAsync(company, "payments.expense", row));
        var text = $"Xərc XR/{Today.Year}/0001 ({word})";
        Assert.Equal(text, await EntryAsync(company, "description", "payments.expense", row));

        var undo = await UndoneAsync(company, row);
        Assert.Equal(
            new Dictionary<string, decimal> { [money] = 12.30m, [expense] = -12.30m }, await LinesAsync(company, "payments.expense_reversal", undo));
        Assert.Equal($"Storno: {text}", await EntryAsync(company, "description", "payments.expense_reversal", undo));
    }

    [Fact]
    public async Task An_undo_leaves_the_account_the_expense_went_to_though_the_role_has_moved()
    {
        await using var company = await AzerbaijaniAsync();
        var expense = await company.SpentAsync(Day, category: "transport");
        Assert.Equal(HttpStatusCode.OK, (await company.PutJsonAsync("/api/ledger/roles/expense_transport", new { accountCode = "721" })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await company.PutJsonAsync("/api/ledger/roles/cash", new { accountCode = "223" })).StatusCode);

        var undo = await UndoneAsync(company, expense);

        Assert.Equal(
            new Dictionary<string, decimal> { ["221"] = 10.00m, ["711"] = -10.00m }, await LinesAsync(company, "payments.expense_reversal", undo));
    }

    [Fact]
    public async Task An_expense_without_an_account_is_a_failure_and_a_retry_posts_it_once_the_account_is_chosen()
    {
        await using var company = await OpenAsync(host, "expense-retry");
        await company.Sales.UnmapAsync("expense_other");
        var expense = await company.Sales.SpentAsync(Day);
        Assert.Empty(await LinesAsync(company.Sales, "payments.expense", expense));

        await company.Sales.MapExpensesAsync();
        var failure = Assert.Single((await company.ReadAsync("/api/ledger/posting-failures")).EnumerateArray());
        var retried = await company.Sales.PostJsonAsync($"/api/ledger/posting-failures/{failure.GetProperty("id").GetGuid()}/retry", new { });
        Assert.True(retried.StatusCode == HttpStatusCode.OK, await retried.Content.ReadAsStringAsync(Ct));

        Assert.Equal(new Dictionary<string, decimal> { ["403"] = 10.00m, ["100"] = -10.00m }, await LinesAsync(company.Sales, "payments.expense", expense));
        await CreatedAsync(company.Sales.UndoExpenseAsync(expense, Day));
    }

    /// <summary>As <c>PostingWithoutCurrencyTests</c> does for the older events: a stored payload without a currency is read as the company's.</summary>
    [Fact]
    public async Task An_expense_and_its_undo_stored_without_a_currency_are_booked_by_the_retry()
    {
        await using var company = await OpenAsync(host, "expense-no-currency");
        await company.Sales.UnmapAsync("expense_other");
        var expense = await company.Sales.SpentAsync(Day);
        var undo = await RefusedUndoAsync(company.Sales, expense);
        var refused = (await company.ReadAsync("/api/ledger/posting-failures")).EnumerateArray().ToList();
        Assert.Equal(["payments.expense", "payments.expense_reversal"], refused.Select(row => row.GetProperty("sourceType").GetString()));

        await using (var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct))
        {
            Assert.Equal(2, await TestDatabase.ExecuteAsync(
                owner,
                "UPDATE ledger.posting_failures SET payload = replace(payload::text, '\"currency\": \"PLN\"', '\"currency\": null')::jsonb "
                + $"WHERE tenant_id = '{company.Sales.Tenant.Value}' AND payload::text LIKE '%\"currency\": \"PLN\"%'",
                Ct));
        }

        await company.Sales.MapExpensesAsync();
        foreach (var row in refused)
        {
            var retried = await company.Sales.PostJsonAsync($"/api/ledger/posting-failures/{row.GetProperty("id").GetGuid()}/retry", new { });
            Assert.True(retried.StatusCode == HttpStatusCode.OK, await retried.Content.ReadAsStringAsync(Ct));
        }

        Assert.Equal(new Dictionary<string, decimal> { ["403"] = 10.00m, ["100"] = -10.00m }, await LinesAsync(company.Sales, "payments.expense", expense));
        Assert.Equal(new Dictionary<string, decimal> { ["403"] = -10.00m, ["100"] = 10.00m }, await LinesAsync(company.Sales, "payments.expense_reversal", undo));
    }

    [Fact]
    public async Task Neither_entry_is_reversed_by_hand()
    {
        await using var company = await AzerbaijaniAsync();
        var expense = await company.SpentAsync(Day);
        var undo = await UndoneAsync(company, expense);

        foreach (var (source, id) in new[] { ("payments.expense", expense), ("payments.expense_reversal", undo) })
        {
            var entry = await EntryAsync(company, "id::text", source, id);
            await RefusedAsync(
                company.PostJsonAsync($"/api/ledger/entries/{entry}/reverse", new { date = Day }),
                HttpStatusCode.Conflict,
                "ledger.reverse_payment_instead");
        }
    }

    private async Task<SalesHarness> AzerbaijaniAsync()
    {
        var company = SalesHarness.OnHost(host.Harness, "expense-az", "AZ", "AZN", taxId: "1400057421");
        await company.InitializeAsync();
        return company;
    }

    /// <summary>
    /// The id of an undo the ledger refused, because the expense has no entry yet. The endpoint does not allow such an undo, so the event
    /// is handed to the ledger directly.
    /// </summary>
    private async Task<Guid> RefusedUndoAsync(SalesHarness company, Guid expense)
    {
        var undo = Guid.CreateVersion7();
        await using var scope = host.Harness.Factory.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<IMessageBus>().InvokeAsync(
            new ExpenseReversed(undo, company.Tenant, expense, Today, "cash", new Money(10.00m, new Currency("PLN")), ActorUserId: null),
            Ct);
        return undo;
    }

    /// <summary>The id of the undo, once the ledger has handled it.</summary>
    private static async Task<Guid> UndoneAsync(SalesHarness company, Guid expense)
    {
        JsonElement row = default;
        await company.TrackedAsync(async () => row = await CreatedAsync(company.UndoExpenseAsync(expense, Day)));
        return row.GetProperty("id").GetGuid();
    }

    /// <summary>One column of the one entry a source posted.</summary>
    private async Task<string> EntryAsync(SalesHarness company, string column, string sourceType, Guid source)
    {
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        return Assert.Single(await TestDatabase.StringsAsync(
            owner,
            $"""
             SELECT {column} FROM ledger.journal_entries
              WHERE tenant_id = '{company.Tenant.Value}' AND source_type = '{sourceType}' AND source_event_id = '{source}'
             """,
            Ct));
    }

    /// <summary>The lines of what a source posted, as account and debit less credit; empty when it posted nothing.</summary>
    private async Task<Dictionary<string, decimal>> LinesAsync(SalesHarness company, string sourceType, Guid source)
    {
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        var rows = await TestDatabase.StringsAsync(
            owner,
            $"""
             SELECT l.account_code || '=' || (l.debit - l.credit)::text
               FROM ledger.journal_lines l JOIN ledger.journal_entries e ON e.id = l.entry_id
              WHERE e.tenant_id = '{company.Tenant.Value}' AND e.source_type = '{sourceType}' AND e.source_event_id = '{source}'
             """,
            Ct);
        return rows.Select(row => row.Split('=')).ToDictionary(row => row[0], row => decimal.Parse(row[1], CultureInfo.InvariantCulture));
    }
}
