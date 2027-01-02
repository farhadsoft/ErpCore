using System.Collections.Concurrent;
using System.Data.Common;
using System.Globalization;
using System.Net;
using System.Text.Json;
using ErpCore.IntegrationTests.Sales;
using ErpCore.Modules.Ledger.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using static ErpCore.IntegrationTests.Payments.RefundCompany;

namespace ErpCore.IntegrationTests.Payments;

/// <summary>
/// What is in the tills. The sum of all of them is the ledger's cash account (100 in the Polish chart): decision "customer advances
/// count" of 25 December 2026.
/// </summary>
public sealed class TillBalanceTests(PostgresFixture postgres, RefundHost host) : IAsyncLifetime, IClassFixture<RefundHost>, IClassFixture<PostgresFixture>
{
    private static readonly string[] Figures = ["start", "sales", "returned", "advancesIn", "advancesBack", "expenses", "now"];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync() => await host.EnsureStartedAsync(postgres);

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    [Fact]
    public async Task A_day_in_two_shops_adds_up_per_till_and_to_the_cash_account()
    {
        await using var company = await OpenAsync(host, "till-day");
        var sales = company.Sales;
        await sales.MapExpensesAsync();
        await sales.MapAdvancesAsync();
        await sales.MapOpeningsAsync();
        var second = await sales.CreateWarehouseAsync("SHOPB");
        await sales.StartedAsync(Today.AddDays(-20));
        await sales.OpenedAsync("100.00", shop: company.Shop, date: Today.AddDays(-20));
        await sales.OpenedAsync("50.00", shop: second, date: Today);
        await sales.OpenedAsync("1000.00", "bank");

        var expense = Guid.Empty;
        await sales.TrackedAsync(async () =>
        {
            var invoice = await company.InvoiceAsync();
            await company.PaidAsync(invoice, "7.00", Today.AddDays(-2), "cash");
            await company.PaidAsync(invoice, "40.00", Today, "cash");
            await company.PaidAsync(invoice, "20.00", Today, "card");

            // A sale of the first shop, paid into the second one's till.
            await company.PaidAsync(invoice, "25.00", Today, "cash", second);

            var owed = await company.OwedInvoiceAsync();
            await CreatedAsync(company.RefundAsync(owed, "9.00", "cash", till: company.Shop));

            await sales.CreatedExpenseAsync(Text(Today), "12.30", shop: company.Shop);
            expense = (await sales.CreatedExpenseAsync(Text(Today), "5.00", shop: second)).GetProperty("id").GetGuid();

            await sales.StopVatAsync(Text(Today));
            var order = await sales.AdvanceOrderAsync(company.Customer, company.Shop, company.Product);
            await sales.TakenAsync(order, "15.00", "cash", company.Shop);
            await CreatedAsync(sales.GiveBackAsync(order, "4.00", "cash", till: company.Shop));
        });
        await sales.TrackedAsync(() => CreatedAsync(sales.UndoExpenseAsync(expense, Text(Today))));

        var tills = await company.ReadAsync("/api/payments/tills");
        Assert.Equal(
            [(company.Shop, "136.70"), (second, "75.00")],
            tills.GetProperty("rows").EnumerateArray().Select(row => (row.GetProperty("warehouseId").GetGuid(), row.GetProperty("balance").GetString()!)));
        Assert.Equal(("211.70", "211.70"), (tills.GetProperty("total").GetString(), tills.GetProperty("bookBalance").GetString()));
        Assert.Equal(211.70m, await CashAccountAsync(sales));

        Assert.Equal(
            "start 107.00, sales 40.00, returned 9.00, advancesIn 15.00, advancesBack 4.00, expenses 12.30, now 136.70, waiting 0 0.00",
            Line(await DayAsync(company, $"?warehouseId={company.Shop}")));

        // An opening dated today is what the day began with; an expense taken back the same day leaves nothing.
        Assert.Equal(
            "start 50.00, sales 25.00, returned 0.00, advancesIn 0.00, advancesBack 0.00, expenses 0.00, now 75.00, waiting 0 0.00",
            Line(await DayAsync(company, $"?warehouseId={second}")));
        Assert.Equal(
            "start 157.00, sales 65.00, returned 9.00, advancesIn 15.00, advancesBack 4.00, expenses 12.30, now 211.70, waiting 0 0.00",
            Line(await DayAsync(company, "")));
    }

    [Fact]
    public async Task Cash_recorded_before_the_first_shop_stays_a_till_of_its_own()
    {
        await using var company = SalesHarness.OnHost(host.Harness, "till-none");
        await company.InitializeAsync();
        await company.MapExpensesAsync();
        await company.MapOpeningsAsync();
        await company.StartedAsync(Today.AddDays(-3));
        await company.OpenedAsync("30.00");
        await company.SpentAsync(Text(Today), "10.00");
        Assert.Equal([(null, "20.00", true)], await RowsAsync(company));

        var shop = await company.CreateWarehouseAsync();
        await company.SpentAsync(Text(Today), "50.00", shop: shop);

        // Below zero is shown, not refused.
        Assert.Equal([(shop, "-50.00", true), (null, "20.00", false)], await RowsAsync(company));
        Assert.Equal(-30.00m, await CashAccountAsync(company));
        Assert.Equal(
            "start 30.00, sales 0.00, returned 0.00, advancesIn 0.00, advancesBack 0.00, expenses 10.00, now 20.00, waiting 0 0.00",
            Line(await ReadAsync(company, "/api/payments/tills/today?noShop=true")));
        await RefusedAsync(
            company.Client.GetAsync($"/api/payments/tills/today?noShop=true&warehouseId={shop}", Ct), HttpStatusCode.BadRequest, "payments.till_invalid");
        await RefusedAsync(
            company.Client.GetAsync($"/api/payments/tills/today?warehouseId={Guid.CreateVersion7()}", Ct), HttpStatusCode.NotFound, "payments.till_not_found");
    }

    [Fact]
    public async Task A_row_the_ledger_refused_is_counted_as_waiting_until_it_is_posted()
    {
        await using var company = await OpenAsync(host, "till-waiting");
        await company.Sales.UnmapAsync("expense_other");
        await company.Sales.SpentAsync(Text(Today), "10.00", shop: company.Shop);

        var before = await company.ReadAsync("/api/payments/tills");
        Assert.Equal(("-10.00", "0.00"), (before.GetProperty("total").GetString(), before.GetProperty("bookBalance").GetString()));
        Assert.EndsWith("now -10.00, waiting 1 -10.00", Line(await DayAsync(company, "")), StringComparison.Ordinal);

        // It waits in its own till only: a member limited to another shop learns nothing of it.
        var other = await company.Sales.CreateWarehouseAsync("SHOPB");
        Assert.EndsWith("waiting 1 -10.00", Line(await DayAsync(company, $"?warehouseId={company.Shop}")), StringComparison.Ordinal);
        Assert.EndsWith("waiting 0 0.00", Line(await DayAsync(company, $"?warehouseId={other}")), StringComparison.Ordinal);
        Assert.EndsWith("waiting 0 0.00", Line(await DayAsync(company, "?noShop=true")), StringComparison.Ordinal);

        await company.Sales.MapExpensesAsync();
        var failure = Assert.Single((await company.ReadAsync("/api/ledger/posting-failures")).EnumerateArray());
        var retried = await company.Sales.PostJsonAsync($"/api/ledger/posting-failures/{failure.GetProperty("id").GetGuid()}/retry", new { });
        Assert.Equal(HttpStatusCode.OK, retried.StatusCode);

        var after = await company.ReadAsync("/api/payments/tills");
        Assert.Equal(("-10.00", "-10.00"), (after.GetProperty("total").GetString(), after.GetProperty("bookBalance").GetString()));
        Assert.EndsWith("now -10.00, waiting 0 0.00", Line(await DayAsync(company, "")), StringComparison.Ordinal);
    }

    /// <summary>The journal has no index by date: asked for a range of days it was read whole, 0.3 s of the till in a company with much data.</summary>
    [Fact]
    public async Task The_till_asks_the_journal_about_its_own_rows_and_not_about_days()
    {
        var sent = new JournalCommands();
        await using var own = new RefundHost
        {
            Added = services => services.ConfigureDbContext<LedgerDbContext>(options => options.AddInterceptors(sent)),
        };
        await own.EnsureStartedAsync(postgres);
        await using var company = await OpenAsync(own, "till-journal");
        await company.Sales.UnmapAsync("expense_other");
        await company.Sales.SpentAsync(Text(Today), "10.00", shop: company.Shop);
        sent.All.Clear();

        Assert.EndsWith("waiting 1 -10.00", Line(await DayAsync(company, "")), StringComparison.Ordinal);

        Assert.NotEmpty(sent.All);
        Assert.All(sent.All, text =>
        {
            var where = text[text.IndexOf("WHERE", StringComparison.Ordinal)..];
            Assert.Contains("source_event_id = ANY", where, StringComparison.Ordinal);
            Assert.DoesNotContain(".date", where, StringComparison.Ordinal);
        });
    }

    [Fact]
    public async Task A_closed_shop_keeps_its_till_and_an_unused_one_disappears()
    {
        await using var company = await OpenAsync(host, "till-closed");
        var used = await company.Sales.CreateWarehouseAsync("USED");
        var unused = await company.Sales.CreateWarehouseAsync("UNUSED");
        await company.Sales.StartedAsync(Today);
        await company.Sales.OpenedAsync("5.00", shop: used, date: Today);

        await company.DeactivateAsync(used, "USED");
        await company.DeactivateAsync(unused, "UNUSED");

        Assert.Equal([(company.Shop, "0.00", true), (used, "5.00", false)], await RowsAsync(company.Sales));
        await RefusedAsync(
            company.Sales.OpeningAsync("5.00", shop: unused, date: Today), HttpStatusCode.BadRequest, "payments.till_invalid");
    }

    private static async Task<List<(Guid? Shop, string Balance, bool Active)>> RowsAsync(SalesHarness company) =>
    [
        .. (await ReadAsync(company, "/api/payments/tills")).GetProperty("rows").EnumerateArray().Select(row => (
            row.GetProperty("warehouseId").ValueKind == JsonValueKind.Null ? (Guid?)null : row.GetProperty("warehouseId").GetGuid(),
            row.GetProperty("balance").GetString()!,
            row.GetProperty("active").GetBoolean())),
    ];

    private static async Task<JsonElement> ReadAsync(SalesHarness company, string path)
    {
        var response = await company.Client.GetAsync(path, Ct);
        var text = await response.Content.ReadAsStringAsync(Ct);
        Assert.True(response.StatusCode == HttpStatusCode.OK, text);
        return JsonDocument.Parse(text).RootElement;
    }

    private static Task<JsonElement> DayAsync(RefundCompany company, string query) => company.ReadAsync($"/api/payments/tills/today{query}");

    private static string Line(JsonElement day)
    {
        var figures = Figures.Select(name => $"{name} {day.GetProperty(name).GetString()}");
        var waiting = day.GetProperty("waiting");
        return $"{string.Join(", ", figures)}, waiting {waiting.GetProperty("count").GetInt32()} {waiting.GetProperty("amount").GetString()}";
    }

    /// <summary>Debit less credit of the cash account, read past the API.</summary>
    private async Task<decimal> CashAccountAsync(SalesHarness company)
    {
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        return decimal.Parse(
            Assert.Single(await TestDatabase.StringsAsync(
                owner,
                $"""
                 SELECT sum(l.debit - l.credit)::text
                   FROM ledger.journal_lines l JOIN ledger.journal_entries e ON e.id = l.entry_id
                  WHERE e.tenant_id = '{company.Tenant.Value}' AND l.account_code = '100'
                 """,
                Ct)),
            CultureInfo.InvariantCulture);
    }

    /// <summary>What was asked of the journal.</summary>
    private sealed class JournalCommands : DbCommandInterceptor
    {
        public ConcurrentQueue<string> All { get; } = new();

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default)
        {
            if (command.CommandText.Contains("FROM ledger.journal_entries", StringComparison.Ordinal))
            {
                All.Enqueue(command.CommandText);
            }

            return ValueTask.FromResult(result);
        }
    }
}
