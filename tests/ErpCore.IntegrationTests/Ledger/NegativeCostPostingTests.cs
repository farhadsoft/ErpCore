using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ErpCore.IntegrationTests.Auth;
using ErpCore.IntegrationTests.Sales;
using Npgsql;

namespace ErpCore.IntegrationTests.Ledger;

/// <summary>
/// With negative stock allowed: receive 1 at 100, issue 3, receive 3 at 10 leaves quantity 1 with value -170. Whatever takes that
/// piece out or brings it back must move the inventory account the way the stock value moves (GH #935).
/// </summary>
public sealed class NegativeCostPostingTests(PostgresFixture postgres, SharedHost host) : IAsyncLifetime, IClassFixture<SharedHost>, IClassFixture<PostgresFixture>
{
    private SalesHarness _sales = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _sales = SalesHarness.OnHost(await host.EnsureStartedAsync(postgres), "negative-cost");
        await _sales.InitializeAsync();
    }

    public async ValueTask DisposeAsync() => await _sales.DisposeAsync();

    [Fact]
    public async Task A_manual_issue_of_negative_cost_keeps_the_account_equal_to_the_stock_value()
    {
        var (warehouse, product) = await NegativeValueAsync();

        await IssueAsync(warehouse, product, 1m);

        await AssertAccountEqualsStockAsync();
    }

    [Fact]
    public async Task An_invoice_of_negative_cost_keeps_the_account_equal_to_the_stock_value()
    {
        var (warehouse, product) = await NegativeValueAsync();
        var customer = await _sales.CreateCustomerAsync();
        var invoice = await _sales.DraftAsync(customer, warehouse, product, 1m, 20.00m);

        await _sales.TrackedAsync(() => _sales.PostAndReadAsync(invoice));

        await AssertAccountEqualsStockAsync();
    }

    [Fact]
    public async Task An_invoice_of_negative_cost_and_its_full_return_keep_the_account_equal_to_the_stock_value()
    {
        var (warehouse, product) = await NegativeValueAsync();
        var customer = await _sales.CreateCustomerAsync();
        var draft = await _sales.DraftAsync(customer, warehouse, product, 1m, 20.00m);
        JsonElement invoice = default;
        await _sales.TrackedAsync(async () => invoice = await _sales.PostAndReadAsync(draft));
        var line = invoice.GetProperty("lines").EnumerateArray().Single().GetProperty("id").GetGuid();

        var created = await _sales.PostJsonAsync(
            $"/api/sales/invoices/{draft}/credit-notes",
            new { issueDate = "2026-11-28", lines = new[] { new { invoiceLineId = line, quantity = "1" } } });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var note = (await created.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();
        HttpResponseMessage posted = null!;
        await _sales.TrackedAsync(async () => posted = await _sales.PostAsync(note), assertOnTimeout: false);

        Assert.True(posted.IsSuccessStatusCode, $"{(int)posted.StatusCode} {await posted.Content.ReadAsStringAsync(Ct)}");
        Assert.Equal(-170.00m, await StockValueAsync());
        await AssertAccountEqualsStockAsync();
    }

    /// <summary>One line costs -170 and the other 10: the document's cost is their net, -160, and the net decides the side.</summary>
    [Fact]
    public async Task An_invoice_of_lines_with_opposite_cost_signs_posts_their_net()
    {
        var (warehouse, negative) = await NegativeValueAsync();
        var positive = await _sales.CreateProductAsync("P-2");
        await _sales.TrackedAsync(() => _sales.ReceiveAsync(warehouse, positive, 1m, 10.00m));
        var customer = await _sales.CreateCustomerAsync();
        var created = await _sales.PostJsonAsync(
            "/api/sales/invoices",
            new
            {
                customerId = customer,
                issueDate = "2026-11-28",
                warehouseId = warehouse,
                lines = new[] { negative, positive }
                    .Select(productId => new { productId, quantity = "1", unitPrice = "20.00", discountPercent = "0" }),
            });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var draft = (await created.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();
        JsonElement invoice = default;

        await _sales.TrackedAsync(async () => invoice = await _sales.PostAndReadAsync(draft));

        Assert.Equal(-160.00m, SalesHarness.Amount(invoice.GetProperty("cost")));
        await AssertAccountEqualsStockAsync();
    }

    /// <summary>Negative stock stays off: 999 units at a rounded-up average take 0.20 of 0.15, and the last one holds -0.05.</summary>
    [Fact]
    public async Task A_value_made_negative_by_rounding_alone_keeps_the_account_equal_to_the_stock_value()
    {
        var warehouse = await _sales.CreateWarehouseAsync();
        var product = await _sales.CreateProductAsync();
        await _sales.TrackedAsync(() => _sales.ReceiveAsync(warehouse, product, 1m, 0.15m));
        await _sales.TrackedAsync(() => _sales.ReceiveAsync(warehouse, product, 999m, 0m));
        await IssueAsync(warehouse, product, 999m);
        Assert.Equal(-0.05m, await StockValueAsync());

        await IssueAsync(warehouse, product, 1m);

        await AssertAccountEqualsStockAsync(firstReceipt: 0.15m);
    }

    /// <summary>Only a sales return may carry a negative cost; its key is reserved, and another spelling of it is not that key.</summary>
    [Theory]
    [InlineData(null, HttpStatusCode.BadRequest)]
    [InlineData("Sales:credit:x", HttpStatusCode.BadRequest)]
    [InlineData("sales:credit:x", HttpStatusCode.UnprocessableEntity)]
    public async Task A_manual_receipt_of_negative_cost_is_refused(string? sourceKey, HttpStatusCode refusal)
    {
        var warehouse = await _sales.CreateWarehouseAsync();
        var product = await _sales.CreateProductAsync();

        var response = await _sales.PostJsonAsync(
            "/api/inventory/receipts",
            new { warehouseId = warehouse, sourceKey, lines = new[] { new { productId = product, quantity = "1", unitCost = "-1" } } });

        Assert.Equal(refusal, response.StatusCode);
    }

    private async Task<(Guid Warehouse, Guid Product)> NegativeValueAsync()
    {
        var warehouse = await _sales.CreateWarehouseAsync();
        var product = await _sales.CreateProductAsync();
        Assert.Equal(HttpStatusCode.OK, (await _sales.PutJsonAsync("/api/inventory/settings", new { allowNegativeStock = true })).StatusCode);
        await _sales.TrackedAsync(() => _sales.ReceiveAsync(warehouse, product, 1m, 100.00m));
        await IssueAsync(warehouse, product, 3m);
        await _sales.TrackedAsync(() => _sales.ReceiveAsync(warehouse, product, 3m, 10.00m));
        Assert.Equal(-170.00m, await StockValueAsync());
        return (warehouse, product);
    }

    private Task<Wolverine.Tracking.ITrackedSession> IssueAsync(Guid warehouse, Guid product, decimal quantity) => _sales.TrackedAsync(async () =>
    {
        var response = await _sales.PostJsonAsync(
            "/api/inventory/issues",
            new { warehouseId = warehouse, lines = new[] { new { productId = product, quantity = quantity.ToString(System.Globalization.CultureInfo.InvariantCulture) } } });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
    });

    /// <summary>The inventory account is the one the first receipt debited.</summary>
    private async Task AssertAccountEqualsStockAsync(decimal firstReceipt = 100m)
    {
        var stock = await StockValueAsync();
        var account = await ScalarAsync(
            """
            SELECT sum(l.debit - l.credit) FROM ledger.journal_lines l JOIN ledger.journal_entries e ON e.id = l.entry_id
            WHERE e.tenant_id = @tenant AND l.account_code = (
                SELECT fl.account_code FROM ledger.journal_lines fl JOIN ledger.journal_entries fe ON fe.id = fl.entry_id
                WHERE fe.tenant_id = @tenant AND fe.source_type = 'inventory.movement' AND fl.debit = @first LIMIT 1)
            """,
            firstReceipt);
        Assert.Equal(stock, account);
    }

    private Task<decimal> StockValueAsync() => ScalarAsync("SELECT sum(total_cost) FROM inventory.stock_balances WHERE tenant_id = @tenant");

    private async Task<decimal> ScalarAsync(string sql, decimal? firstReceipt = null)
    {
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        await using var command = new NpgsqlCommand(sql, owner);
        command.Parameters.AddWithValue("tenant", _sales.Tenant.Value);
        if (firstReceipt is { } first)
        {
            command.Parameters.AddWithValue("first", first);
        }

        return (decimal)(await command.ExecuteScalarAsync(Ct))!;
    }
}
