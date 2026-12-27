using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ErpCore.IntegrationTests.Auth;
using ErpCore.IntegrationTests.Sales;
using ErpCore.SharedKernel;

namespace ErpCore.IntegrationTests.Reporting;

/// <summary>A sale's cost is booked by its document's entry: until that entry is there, the stock report has a posting in progress.</summary>
public sealed class StockReportSaleOnItsWayTests(PostgresFixture postgres, GoldenCompany golden)
    : IClassFixture<GoldenCompany>, IClassFixture<PostgresFixture>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_sale_or_return_the_ledger_has_not_booked_yet_is_pending_on_the_stock_report()
    {
        await using var company = await golden.OpenCompanyAsync(postgres, "stock-on-its-way");
        var customer = await company.CreateCustomerAsync();
        var warehouse = await company.CreateWarehouseAsync();
        var product = await company.CreateProductAsync();
        var today = CompanyTime.Today(DateTimeOffset.UtcNow, "Europe/Warsaw").ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        await company.TrackedAsync(() => company.ReceiveAsync(warehouse, product, 10m, 2.50m));
        var invoice = await company.DraftAsync(customer, warehouse, product, 4m, 10.00m, issueDate: today);
        await company.TrackedAsync(async () => Assert.Equal(HttpStatusCode.OK, (await company.PostAsync(invoice)).StatusCode));
        var posted = await ReadAsync(company.Client, $"/api/sales/invoices/{invoice}");
        var line = posted.GetProperty("lines").EnumerateArray().Single().GetProperty("id").GetGuid();
        var created = await company.PostJsonAsync(
            $"/api/sales/invoices/{invoice}/credit-notes",
            new { issueDate = today, lines = new[] { new { invoiceLineId = line, quantity = "1" } } });
        Assert.True(created.StatusCode == HttpStatusCode.Created, await created.Content.ReadAsStringAsync(Ct));
        var note = (await created.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();
        await company.TrackedAsync(async () => Assert.Equal(HttpStatusCode.OK, (await company.PostAsync(note)).StatusCode));

        await AssertStockBannerAsync(company, today, difference: 0m, pending: 0);

        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(company.Handler.OwnerConnectionString, Ct);
        await TestDatabase.ExecuteAsync(owner, $"SELECT set_config('app.tenant_id', '{company.Tenant.Value}', false)", Ct);

        // A key typed by hand before "sales:" keys were refused names no document: the report still answers, and waits for nothing.
        await TestDatabase.ExecuteAsync(owner, "ALTER TABLE inventory.stock_movements DISABLE TRIGGER USER", Ct);
        var typed = await TestDatabase.CountAsync(
            owner,
            "WITH changed AS (UPDATE inventory.stock_movements SET source_key = 'sales:PO-17' " +
            $"WHERE tenant_id = '{company.Tenant.Value}' AND product_id = '{product}' AND total_cost > 0 " +
            "AND (source_key IS NULL OR source_key NOT LIKE 'sales:%') RETURNING 1) SELECT count(*) FROM changed",
            Ct);
        Assert.Equal(1, typed);
        await TestDatabase.ExecuteAsync(owner, "ALTER TABLE inventory.stock_movements ENABLE TRIGGER USER", Ct);
        await AssertStockBannerAsync(company, today, difference: 0m, pending: 0);
        await TestDatabase.ExecuteAsync(owner, "ALTER TABLE ledger.journal_entries DISABLE TRIGGER USER", Ct);
        await TestDatabase.ExecuteAsync(owner, "ALTER TABLE ledger.journal_lines DISABLE TRIGGER USER", Ct);
        try
        {
            // An entry dated after the report's day is booked: nothing is on its way.
            await TestDatabase.ExecuteAsync(
                owner, $"UPDATE ledger.journal_entries SET date = date + 1 WHERE source_event_id = '{invoice}'", Ct);
            await AssertStockBannerAsync(company, today, difference: -10.00m, pending: 0);

            // No entry yet, as while the message is still on its way: first for the sale, then for the return too.
            await RemoveEntryAsync(invoice);
            await AssertStockBannerAsync(company, today, difference: -10.00m, pending: 1);
            await RemoveEntryAsync(note);
            await AssertStockBannerAsync(company, today, difference: -7.50m, pending: 2);
        }
        finally
        {
            await TestDatabase.ExecuteAsync(owner, "ALTER TABLE ledger.journal_entries ENABLE TRIGGER USER", Ct);
            await TestDatabase.ExecuteAsync(owner, "ALTER TABLE ledger.journal_lines ENABLE TRIGGER USER", Ct);
        }

        async Task RemoveEntryAsync(Guid document)
        {
            await TestDatabase.ExecuteAsync(
                owner,
                $"DELETE FROM ledger.journal_lines WHERE entry_id IN (SELECT id FROM ledger.journal_entries WHERE source_event_id = '{document}')",
                Ct);
            await TestDatabase.ExecuteAsync(owner, $"DELETE FROM ledger.journal_entries WHERE source_event_id = '{document}'", Ct);
        }
    }

    private static async Task AssertStockBannerAsync(SalesHarness company, string asOf, decimal difference, int pending)
    {
        var reconciliation = (await ReadAsync(company.Client, $"/api/reporting/stock?asOf={asOf}")).GetProperty("reconciliation");

        // Asked for apart, as the screen does, it is the same to the letter; the rows asked for alone come without it.
        var apart = await ReadAsync(company.Client, $"/api/reporting/stock/reconciliation?asOf={asOf}");
        Assert.Equal(asOf, apart.GetProperty("asOf").GetString());
        Assert.Equal(reconciliation.GetRawText(), apart.GetProperty("reconciliation").GetRawText());
        var rows = await ReadAsync(company.Client, $"/api/reporting/stock?asOf={asOf}&reconciliation=false");
        Assert.Equal(JsonValueKind.Null, rows.GetProperty("reconciliation").ValueKind);
        Assert.Equal(reconciliation.GetProperty("subLedger").GetString(), rows.GetProperty("totalValue").GetString());
        Assert.Equal(pending, reconciliation.GetProperty("pendingPostings").GetInt32());
        Assert.Equal(
            difference,
            decimal.Parse(
                reconciliation.GetProperty("difference").GetString()!,
                NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint,
                CultureInfo.InvariantCulture));
    }

    private static async Task<JsonElement> ReadAsync(HttpClient client, string path)
    {
        var response = await client.GetAsync(path, Ct);
        Assert.True(response.IsSuccessStatusCode, $"{path} answered {(int) response.StatusCode}: {await response.Content.ReadAsStringAsync(Ct)}");
        return await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
    }
}
