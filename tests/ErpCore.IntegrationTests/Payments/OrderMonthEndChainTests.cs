using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ErpCore.IntegrationTests.Auth;
using ErpCore.IntegrationTests.Sales;
using static ErpCore.IntegrationTests.Payments.RefundCompany;

namespace ErpCore.IntegrationTests.Payments;

/// <summary>
/// A shop's month end with an order's money and goods on the way in one chain (Auditor's report R0444-1): the order is paid in
/// advance, its goods are sent in two steps and arrive one damaged and one short, the missing piece is written off, two invoices use
/// the money, and one piece comes back against cash. An Azerbaijani company that pays no VAT; a piece costs 6.00 and sells for 10.00.
/// </summary>
public sealed class OrderMonthEndChainTests(PostgresFixture postgres, RefundHost host)
    : IAsyncLifetime, IClassFixture<PostgresFixture>, IClassFixture<RefundHost>
{
    private SalesHarness _sales = null!;

    private Guid _depot;

    private Guid _shop;

    private Guid _customer;

    private Guid _product;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        await host.EnsureStartedAsync(postgres);
        _sales = SalesHarness.OnHost(host.Harness, "month-end-chain", "AZ", "AZN");
        await _sales.InitializeAsync();
        _depot = await _sales.CreateWarehouseAsync("DEPOT");
        _shop = await _sales.CreateWarehouseAsync("SHOP");
        _customer = await _sales.CreateCustomerAsync();
        _product = await _sales.CreateProductAsync(vatRate: "18");
        await _sales.TrackedAsync(() => _sales.ReceiveAsync(_depot, _product, 10m, 6m));
        await _sales.StopVatAsync("2026-01-01");
    }

    public async ValueTask DisposeAsync() => await _sales.DisposeAsync();

    [Fact]
    public async Task The_accounts_and_the_reports_agree_after_the_whole_chain()
    {
        // 1. An order of 10 pieces at 10.00, paid in cash.
        var order = await _sales.AdvanceOrderAsync(_customer, _shop, _product, "10", "10.00");
        await _sales.TrackedAsync(() => _sales.TakenAsync(order, "100.00", "cash", _shop));
        await AssertAccountsAsync(("205", 60m), ("221", 100m), ("543", -100m));

        // 2. The depot sends the 10 to the shop: nothing is booked, and the stock is worth what it was.
        await TwoStepAsync();
        var transfer = await SendAsync(order);
        await AssertStockValueAsync(60m);

        // 3. The shop finds 8 good, 1 damaged and takes it in, 1 missing.
        await ActAsync(transfer, "receipts", new { lineNo = 1, good = "8", damagedIn = "1" });
        await AssertStockValueAsync(60m);

        // 4. The missing piece is written off.
        await ActAsync(transfer, "write-offs", new { lineNo = 1, neverArrived = "1" });
        await AssertAccountsAsync(("205", 54m), ("701", 6m));

        // 5. Invoices of 5 and of 4 use the money.
        var (first, _) = await _sales.UsedAsync(order, "5");
        await _sales.UsedAsync(order, "4");
        await AssertAccountsAsync(("205", 0m), ("211", 0m), ("543", -10m), ("601", -90m), ("701", 60m));

        // 6. One piece comes back.
        var line = (await ReadAsync($"/api/sales/invoices/{first}")).GetProperty("lines")[0].GetProperty("id").GetGuid();
        var note = (await CreatedAsync(_sales.PostJsonAsync(
            $"/api/sales/invoices/{first}/credit-notes",
            new { issueDate = _sales.Today, lines = new[] { new { invoiceLineId = line, quantity = "1" } } }))).GetProperty("id").GetGuid();
        await _sales.TrackedAsync(() => _sales.PostAndReadAsync(note));
        await AssertAccountsAsync(("205", 6m), ("211", -10m), ("601", -80m), ("701", 54m));

        // 7. Its 10.00 is given back in cash.
        await _sales.TrackedAsync(async () =>
            await CreatedAsync(RefundAsync(_sales.Client, new PostedInvoice(first, line), "10.00", "cash")));

        // The month end. 543 is the money still held for the piece that was lost.
        await AssertAccountsAsync(("205", 6m), ("211", 0m), ("221", 90m), ("543", -10m), ("601", -80m), ("701", 54m));
        Assert.Equal("10.00", (await _sales.AdvancesAsync(order)).GetProperty("held").GetString());
        Assert.Equal((0m, 1m), (await _sales.StockAsync(_depot, _product), await _sales.StockAsync(_shop, _product)));
        await AssertStockValueAsync(6m);
        AssertReconciled(await ReadAsync($"/api/reporting/receivables?asOf={_sales.Today}"), 0m);

        var sales = await ReadAsync($"/api/reporting/sales?from={_sales.Today}&to={_sales.Today}&groupBy=period");
        Assert.Equal(80m, SalesHarness.Amount(sales.GetProperty("totals").GetProperty("net")));
        AssertReconciled(sales, 80m);

        await AssertDifferenceAsync(transfer);
    }

    /// <summary>The report of differences shows the one line, with the lost piece's cost: the part of 701 no other report has.</summary>
    private async Task AssertDifferenceAsync(Guid transfer)
    {
        var report = await ReadAsync($"/api/inventory/transfer-differences?from={_sales.Today}&to={_sales.Today}");
        var row = Assert.Single(report.GetProperty("items").EnumerateArray());
        Assert.Equal(transfer, row.GetProperty("documentId").GetGuid());
        Assert.Equal(
            (1m, 1m, 1m, 0m, 1m, 0m),
            (Number(row, "short"), Number(row, "damaged"), Number(row, "takenIn"), Number(row, "sentBack"), Number(row, "writtenOff"), Number(row, "stillOpen")));
        Assert.Equal(6m, SalesHarness.Amount(row.GetProperty("writtenOffCost").GetProperty("amount")));
        Assert.Equal(6m, SalesHarness.Amount(report.GetProperty("writtenOffCost").GetProperty("amount")));
        Assert.Equal(0m, SalesHarness.Amount(report.GetProperty("stillOpenCost").GetProperty("amount")));
    }

    private static decimal Number(JsonElement row, string field) =>
        decimal.Parse(row.GetProperty(field).GetString()!, CultureInfo.InvariantCulture);

    /// <summary>Debit less credit of each account named, over every entry of the company.</summary>
    private async Task AssertAccountsAsync(params (string Account, decimal Balance)[] expected)
    {
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        var booked = await TestDatabase.StringsAsync(
            owner,
            $"""
             SELECT l.account_code || '=' || round(sum(l.debit - l.credit), 2)::text
               FROM ledger.journal_lines l JOIN ledger.journal_entries e ON e.id = l.entry_id
              WHERE e.tenant_id = '{_sales.Tenant.Value}'
              GROUP BY l.account_code
             """,
            Ct);
        var balances = booked
            .Select(row => row.Split('='))
            .ToDictionary(parts => parts[0], parts => decimal.Parse(parts[1], CultureInfo.InvariantCulture), StringComparer.Ordinal);

        Assert.Equal(expected, expected.Select(account => (account.Account, balances.GetValueOrDefault(account.Account))));
    }

    /// <summary>The stock report's value, the same as the ledger's, with nothing waiting and nothing refused.</summary>
    private async Task AssertStockValueAsync(decimal value)
    {
        var report = await ReadAsync($"/api/reporting/stock?asOf={_sales.Today}");
        Assert.Equal(value, SalesHarness.Amount(report.GetProperty("totalValue")));
        AssertReconciled(report, value);
    }

    private static void AssertReconciled(JsonElement report, decimal balance)
    {
        var reconciliation = report.GetProperty("reconciliation");
        Assert.Equal(
            (true, balance, balance, 0, 0),
            (reconciliation.GetProperty("matches").GetBoolean(),
                SalesHarness.Amount(reconciliation.GetProperty("subLedger")),
                SalesHarness.Amount(reconciliation.GetProperty("ledger")),
                reconciliation.GetProperty("pendingPostings").GetInt32(),
                reconciliation.GetProperty("unresolvedFailures").GetInt32()));
    }

    private async Task<JsonElement> ReadAsync(string path)
    {
        var response = await _sales.Client.GetAsync(path, Ct);
        Assert.True(response.IsSuccessStatusCode, $"{path} answered {(int)response.StatusCode}: {await response.Content.ReadAsStringAsync(Ct)}");
        return await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
    }

    /// <summary>Turns on receiving in two steps, which has no settings route yet.</summary>
    private async Task TwoStepAsync()
    {
        Assert.Equal(HttpStatusCode.OK, (await _sales.PutJsonAsync("/api/inventory/settings", new { allowNegativeStock = false })).StatusCode);
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(_sales.Handler.OwnerConnectionString, Ct);
        Assert.Equal(1, await TestDatabase.ExecuteAsync(
            owner,
            $"UPDATE inventory.settings SET require_transfer_receipt = true WHERE tenant_id = '{_sales.Tenant.Value}'",
            Ct));
    }

    /// <summary>The order's transfer from the depot, of all 10 pieces.</summary>
    private async Task<Guid> SendAsync(Guid order)
    {
        var document = Guid.Empty;
        await _sales.TrackedAsync(async () =>
        {
            using var response = await BffHarness.PostJsonAsync(
                _sales.Client,
                $"/api/sales/orders/{order}/transfer",
                new { fromWarehouseId = _depot, lines = new[] { new { productId = _product, quantity = "10" } } },
                Key());
            var body = await response.Content.ReadAsStringAsync(Ct);
            Assert.True(response.StatusCode == HttpStatusCode.Created, $"{(int)response.StatusCode} {body}");
            document = JsonDocument.Parse(body).RootElement.GetProperty("documentId").GetGuid();
        });
        return document;
    }

    /// <summary>One of the receiving routes of a transfer, for its only line.</summary>
    private async Task ActAsync(Guid document, string route, object line) =>
        await _sales.TrackedAsync(async () =>
        {
            using var response = await BffHarness.PostJsonAsync(
                _sales.Client, $"/api/inventory/documents/{document}/{route}", new { lines = new[] { line } }, Key());
            Assert.True(response.StatusCode == HttpStatusCode.OK, await response.Content.ReadAsStringAsync(Ct));
        });

    private static Dictionary<string, string> Key() => new() { ["Idempotency-Key"] = Guid.NewGuid().ToString("N") };
}
