using System.Net;
using System.Text.Json;
using ErpCore.IntegrationTests.Auth;
using ErpCore.IntegrationTests.Sales;
using static ErpCore.IntegrationTests.Payments.RefundCompany;
using static ErpCore.IntegrationTests.Payments.SupplierPaymentCalls;

namespace ErpCore.IntegrationTests.Payments;

/// <summary>The payments to suppliers a page at a time (ERPCO-737).</summary>
public sealed class SupplierPaymentPagesTests(PostgresFixture postgres, RefundHost host)
    : IAsyncLifetime, IClassFixture<RefundHost>, IClassFixture<PostgresFixture>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync() => await host.EnsureStartedAsync(postgres);

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    [Fact]
    public async Task The_pages_together_are_the_whole_list()
    {
        await using var company = await BuyerAsync("spg-walk");
        var alfa = await company.Sales.SupplierAsync("Alfa");
        var beta = await company.Sales.SupplierAsync("Beta");
        var sales = company.Sales;
        await sales.BoughtAsync(company.Shop, company.Product, alfa, "500.00", Text(Today.AddDays(-9)));
        await sales.BoughtAsync(company.Shop, company.Product, beta, "100.00", Text(Today.AddDays(-9)));
        var first = await sales.PaidSupplierAsync(alfa, "10.00", "500.00", date: Text(Today.AddDays(-3)));
        await sales.PaidSupplierAsync(beta, "20.00", "100.00", date: Text(Today.AddDays(-2)));
        await sales.PaidSupplierAsync(alfa, "30.00", "490.00", date: Text(Today.AddDays(-1)));
        var fourth = await sales.PaidSupplierAsync(alfa, "40.00", "460.00", date: Text(Today));
        await sales.MoveUndoneAsync(SupplierPayments, first, Text(Today.AddDays(-3)));
        await sales.MoveUndoneAsync(SupplierPayments, fourth, Text(Today));

        foreach (var query in new[] { "", $"&supplierId={alfa}", $"&from={Text(Today.AddDays(-2))}&to={Text(Today)}" })
        {
            var whole = await ListAsync(company, "?" + query);
            Assert.NotEmpty(whole);
            foreach (var limit in new[] { 1, 2, 3, 500 })
            {
                // The raw rows, so the books state and the undo mark of a row are the same on a page as in the whole list.
                Assert.Equal(whole, await WalkedAsync(company, limit, query));
            }
        }

        Assert.Equal(6, (await ListAsync(company, string.Empty)).Count);

        // A limit below one asks for one row, not for an empty page that looks like the end.
        var smallest = await company.Sales.Client.GetAsync($"{SupplierPayments}?limit=0", Ct);
        Assert.Single(await RowsAsync(smallest));
        Assert.True(smallest.Headers.Contains("Next-Cursor"));
    }

    [Fact]
    public async Task Payments_entered_in_the_same_moment_are_neither_lost_nor_repeated()
    {
        await using var company = await BuyerAsync("spg-ties");
        var supplier = await company.Sales.SupplierAsync("Alfa");
        await company.Sales.BoughtAsync(company.Shop, company.Product, supplier, "500.00", Text(Today.AddDays(-9)));
        for (var index = 0; index < 5; index++)
        {
            await company.Sales.PaidSupplierAsync(supplier, "10.00", $"{500 - (10 * index)}.00", date: Text(Today));
        }

        await SameMomentAsync(supplier);

        var whole = await ListAsync(company, string.Empty);

        Assert.Equal(5, whole.Count);
        Assert.Equal(whole, await WalkedAsync(company, 1, string.Empty));
        Assert.Equal(whole, await WalkedAsync(company, 2, string.Empty));
    }

    [Fact]
    public async Task The_totals_are_the_whole_period_by_method_and_one_method_can_be_asked_for()
    {
        await using var company = await BuyerAsync("spg-totals");
        var sales = company.Sales;
        await sales.OpenedAsync("300.00", shop: company.Shop, date: Today.AddDays(-10));
        var alfa = await sales.SupplierAsync("Alfa");
        var beta = await sales.SupplierAsync("Beta");
        await sales.BoughtAsync(company.Shop, company.Product, alfa, "500.00", Text(Today.AddDays(-9)));
        await sales.BoughtAsync(company.Shop, company.Product, beta, "100.00", Text(Today.AddDays(-9)));
        await sales.PaidSupplierAsync(alfa, "10.00", "500.00", date: Text(Today.AddDays(-3)));
        await sales.PaidSupplierAsync(alfa, "25.50", "490.00", "cash", company.Shop, Text(Today.AddDays(-2)));
        await sales.PaidSupplierAsync(beta, "20.00", "100.00", date: Text(Today.AddDays(-1)));
        var wrong = await sales.PaidSupplierAsync(beta, "30.00", "80.00", date: Text(Today.AddDays(-1)));
        await sales.MoveUndoneAsync(SupplierPayments, wrong, Text(Today));
        var currency = (await ReadAsync(company, "/totals")).GetProperty("currency").GetString();

        Assert.False(string.IsNullOrEmpty(currency));
        Assert.Equal("5 55.50: cash 1 25.50, bank 4 30.00", await TotalsAsync(company, string.Empty));
        Assert.Equal("2 35.50: cash 1 25.50, bank 1 10.00", await TotalsAsync(company, $"?supplierId={alfa}"));
        Assert.Equal("3 75.50: cash 1 25.50, bank 2 50.00", await TotalsAsync(company, $"?from={Text(Today.AddDays(-2))}&to={Text(Today.AddDays(-1))}"));
        Assert.Equal("4 30.00: cash 0 0.00, bank 4 30.00", await TotalsAsync(company, "?method=bank"));

        var bank = (await ListAsync(company, string.Empty)).Where(row => row.Contains("\"method\":\"bank\"", StringComparison.Ordinal)).ToList();
        Assert.Equal(4, bank.Count);
        Assert.Equal(bank, await ListAsync(company, "?method=bank"));
        Assert.Equal(bank, await WalkedAsync(company, 1, "&method=bank"));

        // A supplier is not paid by card.
        foreach (var query in new[] { "?method=card", "?method=card&limit=2", "/totals?method=card" })
        {
            var problem = await ProblemAsync(company.Sales.Client.GetAsync(SupplierPayments + query, Ct), HttpStatusCode.BadRequest, "payments.method_invalid");
            Assert.Contains("cash, bank", problem.GetProperty("title").GetString(), StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task A_cursor_the_list_did_not_return_is_refused()
    {
        await using var company = await BuyerAsync("spg-cursor");

        foreach (var cursor in new[] { "x", "1.2", "20260101.x.00000000000000000000000000000000" })
        {
            var response = await company.Sales.Client.GetAsync($"{SupplierPayments}?limit=2&cursor={cursor}", Ct);

            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            Assert.Contains("payments.cursor_invalid", await response.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
        }
    }

    private async Task<RefundCompany> BuyerAsync(string prefix)
    {
        var company = await OpenAsync(host, prefix);
        await company.Sales.StopVatAsync("2026-01-01");
        await company.Sales.MapOpeningsAsync();
        await company.Sales.StartedAsync(Today.AddDays(-10));
        return company;
    }

    private static async Task<JsonElement> ReadAsync(RefundCompany company, string path)
    {
        var response = await company.Sales.Client.GetAsync(SupplierPayments + path, Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct));
        return body.RootElement.Clone();
    }

    /// <summary>The totals as "count total: " and "method count amount" for each method.</summary>
    private static async Task<string> TotalsAsync(RefundCompany company, string query)
    {
        var totals = await ReadAsync(company, "/totals" + query);
        var methods = totals.GetProperty("methods").EnumerateArray()
            .Select(line => $"{line.GetProperty("method").GetString()} {line.GetProperty("count").GetInt32()} {line.GetProperty("amount").GetString()}");
        return $"{totals.GetProperty("count").GetInt32()} {totals.GetProperty("total").GetString()}: {string.Join(", ", methods)}";
    }

    private static async Task<List<string>> ListAsync(RefundCompany company, string query)
    {
        var response = await company.Sales.Client.GetAsync(SupplierPayments + query, Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.False(response.Headers.Contains("Next-Cursor"));
        return await RowsAsync(response);
    }

    private static async Task<List<string>> WalkedAsync(RefundCompany company, int limit, string query)
    {
        var rows = new List<string>();
        string? cursor = null;
        do
        {
            var response = await company.Sales.Client.GetAsync(
                $"{SupplierPayments}?limit={limit}{query}{(cursor is null ? string.Empty : "&cursor=" + cursor)}", Ct);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var page = await RowsAsync(response);
            Assert.InRange(page.Count, 1, limit);
            rows.AddRange(page);
            cursor = response.Headers.TryGetValues("Next-Cursor", out var next) ? next.Single() : null;

            // A full page only when there is nothing behind it may be the last one without a mark.
            Assert.True(cursor is null || page.Count == limit);
        }
        while (cursor is not null);

        return rows;
    }

    private static async Task<List<string>> RowsAsync(HttpResponseMessage response)
    {
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct));
        return [.. body.RootElement.GetProperty("rows").EnumerateArray().Select(row => row.GetRawText())];
    }

    /// <summary>Gives every payment to the supplier one time of entry, past the trigger that keeps money rows unchanged.</summary>
    private async Task SameMomentAsync(Guid supplier)
    {
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        await using var transaction = await owner.BeginTransactionAsync(Ct);
        await TestDatabase.ExecuteAsync(owner, "SET LOCAL session_replication_role = replica", Ct);
        Assert.Equal(5, await TestDatabase.ExecuteAsync(
            owner, $"UPDATE payments.money_out SET created_at = '2026-01-05 10:00:00+00' WHERE supplier_id = '{supplier}'", Ct));
        await transaction.CommitAsync(Ct);
    }
}
