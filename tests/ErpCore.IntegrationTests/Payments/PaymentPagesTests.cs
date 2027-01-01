using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ErpCore.IntegrationTests.Auth;
using ErpCore.IntegrationTests.Sales;
using Npgsql;
using static ErpCore.IntegrationTests.Auth.LocationScopeSetup;
using static ErpCore.IntegrationTests.Payments.CustomerOpeningDebtTests;
using static ErpCore.IntegrationTests.Payments.RefundCompany;

namespace ErpCore.IntegrationTests.Payments;

/// <summary>
/// The payment list in pages (decision 178): payments, refunds and order money are one list, so the pages of it are held to the list read
/// whole, in the order date, time entered, id, each newest first. An Azerbaijani company that pays no VAT sells 4 pieces at 25.00.
/// </summary>
public sealed class PaymentPagesTests(PostgresFixture postgres, RefundHost host)
    : IAsyncLifetime, IClassFixture<PostgresFixture>, IClassFixture<RefundHost>
{
    private const string List = "/api/payments/payments";

    private SalesHarness _sales = null!;

    private Guid _shop;

    private Guid _customer;

    private Guid _product;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        await host.EnsureStartedAsync(postgres);
        _sales = SalesHarness.OnHost(host.Harness, "payment-pages", "AZ", "AZN");
        await _sales.InitializeAsync();
        _shop = await _sales.CreateWarehouseAsync();
        _customer = await _sales.CreateCustomerAsync();
        _product = await _sales.CreateProductAsync(vatRate: "18");
        await _sales.TrackedAsync(() => _sales.ReceiveAsync(_shop, _product, 100m, 10m, _sales.Today));
        await _sales.StopVatAsync("2026-01-01");
    }

    public async ValueTask DisposeAsync() => await _sales.DisposeAsync();

    [Fact]
    public async Task The_pages_put_together_are_the_whole_list_in_its_order_with_every_mark()
    {
        var (invoice, earlier) = await MoneyOfEveryKindAsync();
        var whole = await RowsAsync(_sales.Client, List);
        Assert.Equal(
            ["advance", "advance_refund", "advance_refund_undo", "payment", "payment_undo", "refund", "refund_undo"],
            whole.Select(row => Text(row, "kind")!).Distinct().Order(StringComparer.Ordinal));
        Assert.Equal(11, whole.Count);

        foreach (var limit in new[] { 1, 3, 11, 500 })
        {
            Assert.Equal(Raw(InOrder(whole)), Raw(await WalkedAsync(_sales.Client, limit)));
        }

        // A period and one invoice are paged the same way; a list of one invoice holds no order money.
        var yesterday = _sales.TodayPlus(-1);
        await DatedAsync("order_advances", "date", earlier, yesterday);
        Assert.Equal(earlier, Id(Assert.Single(await WalkedAsync(_sales.Client, 1, $"&from={yesterday}&to={yesterday}"))));
        var today = $"from={_sales.Today}&to={_sales.Today}";
        Assert.Equal(Raw(InOrder(await RowsAsync(_sales.Client, $"{List}?{today}"))), Raw(await WalkedAsync(_sales.Client, 2, $"&{today}")));
        var ofInvoice = await RowsAsync(_sales.Client, $"{List}?invoiceId={invoice}");
        Assert.Equal(["payment", "payment", "refund", "refund_undo"], ofInvoice.Select(row => Text(row, "kind")!).Order(StringComparer.Ordinal));
        Assert.Equal(Raw(InOrder(ofInvoice)), Raw(await WalkedAsync(_sales.Client, 1, $"&invoiceId={invoice}")));

        // Without a limit the answer is every row and no mark, as the export, the day total and the documents ask for it.
        var unpaged = await _sales.Client.GetAsync(List, Ct);
        Assert.False(unpaged.Headers.Contains("Next-Cursor"));
    }

    [Fact]
    public async Task Rows_entered_in_the_same_moment_are_each_shown_once_across_pages()
    {
        await MoneyOfEveryKindAsync();
        foreach (var table in new[] { "payments", "refunds", "order_advances" })
        {
            await AsOwnerAsync(owner => TestDatabase.ExecuteAsync(
                owner, $"UPDATE payments.{table} SET created_at = date_trunc('day', now()) WHERE tenant_id = '{_sales.Tenant.Value}'", Ct));
        }

        var whole = InOrder(await RowsAsync(_sales.Client, List));
        Assert.Single(whole.Select(row => Text(row, "createdAt")).Distinct());
        foreach (var limit in new[] { 1, 2, 3 })
        {
            Assert.Equal(whole.Select(Id), (await WalkedAsync(_sales.Client, limit)).Select(Id));
        }
    }

    [Fact]
    public async Task The_download_holds_the_whole_list_in_its_order_past_many_pages()
    {
        await MoneyOfEveryKindAsync();
        var first = (await RowsAsync(_sales.Client, List)).First(row => Text(row, "kind") == "payment");

        // More than two pages of the download, all entered in one moment: the pages are cut inside a tie.
        await AsOwnerAsync(async owner =>
        {
            var columns = Assert.Single(await TestDatabase.StringsAsync(
                owner,
                """
                SELECT string_agg(column_name, ',' ORDER BY ordinal_position) FROM information_schema.columns
                 WHERE table_schema = 'payments' AND table_name = 'payments' AND is_generated = 'NEVER' AND column_name <> 'id'
                """,
                Ct));
            Assert.Equal(2_500, await TestDatabase.ExecuteAsync(
                owner,
                $"INSERT INTO payments.payments (id, {columns}) SELECT gen_random_uuid(), {columns} FROM payments.payments, generate_series(1, 2500) WHERE id = '{Id(first)}'",
                Ct));
        });

        var whole = InOrder(await RowsAsync(_sales.Client, List));
        var csv = await _sales.Client.GetStringAsync($"{List}/export", Ct);
        var lines = csv.Split("\r\n", StringSplitOptions.RemoveEmptyEntries).Skip(1).Select(line => line.Split(',')).ToList();

        Assert.Equal(2_511, lines.Count);
        Assert.Equal(
            whole.Select(row => (Id(row), Text(row, "kind")!, Number(row.GetProperty("amount").ToString()))),
            lines.Select(cells => (Guid.Parse(cells[0]), cells[1], Number(cells[5]))));

        static decimal Number(string text) => decimal.Parse(text, System.Globalization.CultureInfo.InvariantCulture);
    }

    [Fact]
    public async Task A_member_limited_to_a_shop_gets_full_pages_of_it_past_any_number_of_other_rows()
    {
        var second = await _sales.CreateWarehouseAsync("SECOND");
        await _sales.TrackedAsync(() => _sales.ReceiveAsync(second, _product, 100m, 10m, _sales.Today));
        var own = await _sales.AdvanceOrderAsync(_customer, second, _product, "4", "25.00");
        var other = await _sales.AdvanceOrderAsync(_customer, _shop, _product, "4", "25.00");
        await _sales.TrackedAsync(() => _sales.TakenAsync(own, "10.00"));
        await _sales.TrackedAsync(() => _sales.TakenAsync(other, "10.00"));
        var (ownInvoice, _) = await _sales.UsedAsync(own, "4");
        await PayAsync(ownInvoice, "20.00", "cash");
        await PayAsync(ownInvoice, "30.00", "card");
        var (otherInvoice, _) = await _sales.UsedAsync(other, "4");
        var hidden = Id(await PayAsync(otherInvoice, "1.00", "bank"));

        // More rows of the other shop than are read at a time, newer than the member's own and all entered in one moment.
        await AsOwnerAsync(async owner =>
        {
            var columns = Assert.Single(await TestDatabase.StringsAsync(
                owner,
                """
                SELECT string_agg(column_name, ',' ORDER BY ordinal_position) FROM information_schema.columns
                 WHERE table_schema = 'payments' AND table_name = 'payments' AND is_generated = 'NEVER' AND column_name <> 'id'
                """,
                Ct));
            Assert.Equal(620, await TestDatabase.ExecuteAsync(
                owner,
                $"INSERT INTO payments.payments (id, {columns}) SELECT gen_random_uuid(), {columns} FROM payments.payments, generate_series(1, 620) WHERE id = '{hidden}'",
                Ct));
        });

        var member = await MemberAsync(host.Harness, _sales.Client, "Sales");
        await RestrictAsync(host.Harness, member.Email, second);
        var whole = await RowsAsync(member.Browser, List);
        Assert.Equal(3, whole.Count);
        Assert.Equal(Raw(InOrder(whole)), Raw(await WalkedAsync(member.Browser, 2)));
        Assert.Equal(625, (await RowsAsync(_sales.Client, List)).Count);
    }

    [Fact]
    public async Task A_member_limited_to_a_shop_sees_no_refund_or_old_debt_money_of_another_in_pages()
    {
        await _sales.StartedAsync(DateOnly.Parse(_sales.Today, System.Globalization.CultureInfo.InvariantCulture).AddDays(-9));
        var second = await _sales.CreateWarehouseAsync("SECOND");
        await _sales.TrackedAsync(() => _sales.ReceiveAsync(second, _product, 100m, 10m, _sales.Today));
        var own = await RefundedAsync(second);
        var other = await RefundedAsync(_shop);
        var debt = (await SavedAsync(_sales, Line(_customer, "D-1", "100.00")))[0];
        var ownDebt = await DebtPaidAsync(debt, "cash", second);
        var otherDebt = await DebtPaidAsync(debt, "cash", _shop);
        var noTill = await DebtPaidAsync(debt, "bank", null);

        var member = await MemberAsync(host.Harness, _sales.Client, "Sales");
        await RestrictAsync(host.Harness, member.Email, second);
        var whole = await RowsAsync(member.Browser, List);
        var walked = await WalkedAsync(member.Browser, 1);

        Assert.Equal(Raw(InOrder(whole)), Raw(walked));
        var seen = walked.Select(Id).ToList();

        // Of the member's shop: the order's money, two payments, the refund and the old debt paid at its till.
        Assert.Equal(5, seen.Count);
        Assert.Contains(own, seen);
        Assert.Contains(ownDebt, seen);
        Assert.DoesNotContain(other, seen);
        Assert.DoesNotContain(otherDebt, seen);
        Assert.DoesNotContain(noTill, seen);
    }

    [Fact]
    public async Task The_totals_are_the_whole_period_by_method_with_money_given_back_and_undone_taken_off()
    {
        var (invoice, earlier) = await MoneyOfEveryKindAsync();
        await RefundedAsync(_shop);
        var order = await OrderAsync();
        await _sales.TrackedAsync(() => _sales.TakenAsync(order, "50.00", "cash"));
        await _sales.TrackedAsync(() => _sales.GivenBackAsync(order, "15.00", "cash"));

        // Worked out by hand: 110 + 50 - 15 in cash, 50 + 45 by card, and in the bank 40 less a refund of 10 beside a payment undone.
        Assert.Equal(("AZN 17 270.00", "cash 7 145.00, card 5 95.00, bank 5 30.00"), await TotalsAsync(_sales.Client));

        var yesterday = _sales.TodayPlus(-1);
        await DatedAsync("order_advances", "date", earlier, yesterday);
        Assert.Equal(("AZN 1 60.00", "cash 1 60.00, card 0 0.00, bank 0 0.00"), await TotalsAsync(_sales.Client, $"?from={yesterday}&to={yesterday}"));
        Assert.Equal(("AZN 16 210.00", "cash 6 85.00, card 5 95.00, bank 5 30.00"), await TotalsAsync(_sales.Client, $"?from={_sales.Today}"));
        Assert.Equal(("AZN 7 145.00", "cash 7 145.00, card 0 0.00, bank 0 0.00"), await TotalsAsync(_sales.Client, "?method=cash"));

        // One invoice has no order money in its list, so none in its totals.
        Assert.Equal(("AZN 4 75.00", "cash 3 30.00, card 1 45.00, bank 0 0.00"), await TotalsAsync(_sales.Client, $"?invoiceId={invoice}"));
        Assert.Equal(("AZN 0 0.00", "cash 0 0.00, card 0 0.00, bank 0 0.00"), await TotalsAsync(_sales.Client, $"?openingDebtId={Guid.NewGuid()}"));
    }

    [Theory]
    [InlineData("cash", 5)]
    [InlineData("card", 4)]
    [InlineData("bank", 2)]
    public async Task One_method_is_listed_paged_and_downloaded_alike(string method, int rows)
    {
        await MoneyOfEveryKindAsync();
        var whole = InOrder(await RowsAsync(_sales.Client, List));
        var expected = whole.Where(row => Text(row, "method") == method).ToList();
        Assert.Equal(rows, expected.Count);

        Assert.Equal(Raw(expected), Raw(InOrder(await RowsAsync(_sales.Client, $"{List}?method={method}"))));
        Assert.Equal(Raw(expected), Raw(await WalkedAsync(_sales.Client, 2, $"&method={method}")));
        var csv = await _sales.Client.GetStringAsync($"{List}/export?method={method}", Ct);
        Assert.Equal(
            expected.Select(Id),
            csv.Split("\r\n", StringSplitOptions.RemoveEmptyEntries).Skip(1).Select(line => Guid.Parse(line.Split(',')[0])));

        // A filter sent empty is no filter.
        Assert.Equal(11, (await RowsAsync(_sales.Client, $"{List}?method=")).Count);
    }

    [Theory]
    [InlineData("?method=cheque")]
    [InlineData("?method=cheque&limit=2")]
    [InlineData("/totals?method=cheque")]
    [InlineData("/export?method=cheque")]
    public async Task A_method_that_does_not_exist_is_refused_with_the_ones_that_do(string query)
    {
        var response = await _sales.Client.GetAsync(List + query, Ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
        Assert.Equal("payments.method_invalid", Text(problem, "code"));
        Assert.Contains("\"cheque\"", Text(problem, "title"), StringComparison.Ordinal);
        Assert.Contains("cash, card, bank", Text(problem, "title"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_totals_of_a_member_limited_to_a_shop_hold_no_money_of_another()
    {
        await _sales.StartedAsync(DateOnly.Parse(_sales.Today, System.Globalization.CultureInfo.InvariantCulture).AddDays(-9));
        var second = await _sales.CreateWarehouseAsync("SECOND");
        await _sales.TrackedAsync(() => _sales.ReceiveAsync(second, _product, 100m, 10m, _sales.Today));
        await RefundedAsync(second);
        await RefundedAsync(_shop);
        var debt = (await SavedAsync(_sales, Line(_customer, "D-1", "100.00")))[0];
        await DebtPaidAsync(debt, "cash", second);
        await DebtPaidAsync(debt, "cash", _shop);
        await DebtPaidAsync(debt, "bank", null);

        var member = await MemberAsync(host.Harness, _sales.Client, "Sales");
        await RestrictAsync(host.Harness, member.Email, second);

        Assert.Equal(("AZN 5 78.00", "cash 1 3.00, card 1 45.00, bank 3 30.00"), await TotalsAsync(member.Browser));
        Assert.Equal(("AZN 1 3.00", "cash 1 3.00, card 0 0.00, bank 0 0.00"), await TotalsAsync(member.Browser, $"?openingDebtId={debt}"));
        Assert.Equal(("AZN 11 159.00", "cash 2 6.00, card 2 90.00, bank 7 63.00"), await TotalsAsync(_sales.Client));
    }

    [Theory]
    [InlineData("nonsense")]
    [InlineData("MS4yLng")]
    [InlineData("LTEuMS4wMDAwMDAwMDAwMDAwMDAwMDAwMDAwMDAwMDAwMDAwMQ")]
    public async Task A_mark_the_list_did_not_give_is_refused(string cursor) =>
        await RefusedAsync(_sales.Client.GetAsync($"{List}?limit=2&cursor={cursor}", Ct), HttpStatusCode.BadRequest, "payments.cursor_invalid");

    /// <summary>
    /// Eleven rows: three of an order's money (one given back and that undone), an invoice with two payments and a refund that was undone, another with a
    /// payment and its undo, and what each of the two orders took. Answers the invoice and the order money taken first.
    /// </summary>
    private async Task<(Guid Invoice, Guid Earlier)> MoneyOfEveryKindAsync()
    {
        var order = await OrderAsync();
        var earlier = await _sales.TakenAsync(order, "60.00", "cash");
        var givenBack = await _sales.GivenBackAsync(order, "20.00", "card");
        await _sales.TrackedAsync(async () => await CreatedAsync(_sales.UndoAdvanceAsync(givenBack)));

        var sold = await OrderAsync();
        await _sales.TrackedAsync(() => _sales.TakenAsync(sold, "20.00", "cash"));
        var (invoice, _) = await _sales.UsedAsync(sold, "4");
        await PayAsync(invoice, "30.00", "cash");
        await PayAsync(invoice, "45.00", "card");
        var line = Id((await ReadAsync(_sales.Client, $"/api/sales/invoices/{invoice}")).GetProperty("lines")[0]);
        var note = Id(await CreatedAsync(_sales.PostJsonAsync(
            $"/api/sales/invoices/{invoice}/credit-notes",
            new { issueDate = _sales.Today, lines = new[] { new { invoiceLineId = line, quantity = "4" } } })));
        await _sales.PostAndReadAsync(note);
        var refund = Id(await CreatedAsync(RefundAsync(_sales.Client, new PostedInvoice(invoice, line), "10.00", "cash")));
        await CreatedAsync(UndoRefundAsync(_sales.Client, refund, DateOnly.Parse(_sales.Today, System.Globalization.CultureInfo.InvariantCulture)));

        var mistaken = await OrderAsync();
        await _sales.TrackedAsync(() => _sales.TakenAsync(mistaken, "5.00", "card"));
        var (other, _) = await _sales.UsedAsync(mistaken, "4");
        var payment = Id(await PayAsync(other, "10.00", "bank"));
        await CreatedAsync(UndoAsync(_sales.Client, payment, DateOnly.Parse(_sales.Today, System.Globalization.CultureInfo.InvariantCulture)));
        return (invoice, earlier);
    }

    /// <summary>An order of one shop with money taken, invoiced, paid twice, credited in full and partly given back; answers the refund.</summary>
    private async Task<Guid> RefundedAsync(Guid shop)
    {
        var order = await _sales.AdvanceOrderAsync(_customer, shop, _product, "4", "25.00");
        await _sales.TrackedAsync(() => _sales.TakenAsync(order, "10.00", "bank"));
        var (invoice, _) = await _sales.UsedAsync(order, "4");
        await PayAsync(invoice, "30.00", "bank");
        await PayAsync(invoice, "45.00", "card");
        var line = Id((await ReadAsync(_sales.Client, $"/api/sales/invoices/{invoice}")).GetProperty("lines")[0]);
        var note = Id(await CreatedAsync(_sales.PostJsonAsync(
            $"/api/sales/invoices/{invoice}/credit-notes",
            new { issueDate = _sales.Today, lines = new[] { new { invoiceLineId = line, quantity = "4" } } })));
        await _sales.PostAndReadAsync(note);
        return Id(await CreatedAsync(RefundAsync(
            _sales.Client, new PostedInvoice(invoice, line), "10.00", "bank", DateOnly.Parse(_sales.Today, System.Globalization.CultureInfo.InvariantCulture))));
    }

    private async Task<Guid> DebtPaidAsync(Guid debt, string method, Guid? till)
    {
        JsonElement row = default;
        await _sales.TrackedAsync(async () => row = await CreatedAsync(_sales.PostJsonAsync(
            List, new { openingDebtId = debt, amount = "3.00", method, paymentDate = _sales.Today, warehouseId = till })));
        return Id(row);
    }

    private Task<Guid> OrderAsync() => _sales.AdvanceOrderAsync(_customer, _shop, _product, "4", "25.00");

    private Task<JsonElement> PayAsync(Guid invoice, string amount, string method) => CreatedAsync(_sales.PostJsonAsync(
        List, new { invoiceId = invoice, amount, method, paymentDate = _sales.Today }));

    /// <summary>The totals as "currency count total" and a line "method count amount" for each method.</summary>
    private static async Task<(string Whole, string Methods)> TotalsAsync(HttpClient browser, string query = "")
    {
        var totals = await ReadAsync(browser, $"{List}/totals{query}");
        return (
            $"{Text(totals, "currency")} {totals.GetProperty("count").GetInt32()} {Text(totals, "total")}",
            string.Join(", ", totals.GetProperty("methods").EnumerateArray()
                .Select(line => $"{Text(line, "method")} {line.GetProperty("count").GetInt32()} {Text(line, "amount")}")));
    }

    /// <summary>Every page from the first to the last; each but the last is full, and only the last carries no mark.</summary>
    private static async Task<List<JsonElement>> WalkedAsync(HttpClient browser, int limit, string filter = "")
    {
        var rows = new List<JsonElement>();
        string? cursor = null;
        do
        {
            var response = await browser.GetAsync($"{List}?limit={limit}{filter}{(cursor is null ? string.Empty : $"&cursor={cursor}")}", Ct);
            Assert.True(response.IsSuccessStatusCode, $"answered {(int)response.StatusCode}: {await response.Content.ReadAsStringAsync(Ct)}");
            var page = (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).EnumerateArray().ToList();
            cursor = response.Headers.TryGetValues("Next-Cursor", out var values) ? values.Single() : null;
            Assert.InRange(page.Count, cursor is null ? 1 : limit, limit);
            rows.AddRange(page);
            Assert.True(rows.Count <= 100, "The pages do not come to an end.");
        }
        while (cursor is not null);

        return rows;
    }

    /// <summary>The order of the pages, worked out here from the rows themselves: the text of an id sorts as the database sorts ids.</summary>
    private static List<JsonElement> InOrder(List<JsonElement> rows) =>
    [
        .. rows.OrderByDescending(row => Text(row, "paymentDate"), StringComparer.Ordinal)
            .ThenByDescending(row => row.GetProperty("createdAt").GetDateTimeOffset())
            .ThenByDescending(row => Text(row, "id"), StringComparer.Ordinal),
    ];

    private static List<string> Raw(List<JsonElement> rows) => [.. rows.Select(row => row.GetRawText())];

    private static async Task<JsonElement> ReadAsync(HttpClient browser, string path)
    {
        var response = await browser.GetAsync(path, Ct);
        Assert.True(response.IsSuccessStatusCode, $"{path} answered {(int)response.StatusCode}: {await response.Content.ReadAsStringAsync(Ct)}");
        return await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
    }

    private static async Task<List<JsonElement>> RowsAsync(HttpClient browser, string path) => [.. (await ReadAsync(browser, path)).EnumerateArray()];

    /// <summary>Writes past the triggers that keep money rows unchanged.</summary>
    private async Task AsOwnerAsync(Func<NpgsqlConnection, Task> write)
    {
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        await using var transaction = await owner.BeginTransactionAsync(Ct);
        await TestDatabase.ExecuteAsync(owner, "SET LOCAL session_replication_role = replica", Ct);
        await write(owner);
        await transaction.CommitAsync(Ct);
    }

    private Task DatedAsync(string table, string column, Guid row, string date) => AsOwnerAsync(async owner =>
        Assert.Equal(1, await TestDatabase.ExecuteAsync(owner, $"UPDATE payments.{table} SET {column} = '{date}' WHERE id = '{row}'", Ct)));

    private static Guid Id(JsonElement row) => row.GetProperty("id").GetGuid();

    private static string? Text(JsonElement row, string name) => row.GetProperty(name).GetString();
}
