using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ErpCore.IntegrationTests.Auth;
using ErpCore.IntegrationTests.Payments;
using static ErpCore.IntegrationTests.Auth.LocationScopeSetup;
using static ErpCore.IntegrationTests.Payments.RefundCompany;

namespace ErpCore.IntegrationTests.Sales;

/// <summary>
/// What an order read says is paid, moved and sold (plan 60, H5). An Azerbaijani company that pays no VAT, so that money may be taken in
/// advance, sells 4 pieces at 25.00: an order is worth 100.00.
/// </summary>
public sealed class OrderStateTests(PostgresFixture postgres, RefundHost host)
    : IAsyncLifetime, IClassFixture<PostgresFixture>, IClassFixture<RefundHost>
{
    private SalesHarness _sales = null!;

    private Guid _shop;

    private Guid _customer;

    private Guid _product;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        await host.EnsureStartedAsync(postgres);
        _sales = SalesHarness.OnHost(host.Harness, "order-state", "AZ", "AZN");
        await _sales.InitializeAsync();
        _shop = await _sales.CreateWarehouseAsync();
        _customer = await _sales.CreateCustomerAsync();
        _product = await _sales.CreateProductAsync(vatRate: "18");
        await _sales.TrackedAsync(() => _sales.ReceiveAsync(_shop, _product, 100m, 10m));
        await _sales.StopVatAsync("2026-01-01");
    }

    public async ValueTask DisposeAsync() => await _sales.DisposeAsync();

    [Fact]
    public async Task An_order_goes_from_none_to_part_to_full_and_a_draft_invoice_counts_for_nothing()
    {
        var order = await OrderAsync();
        await AssertStatesAsync(order, "none", "none", "0.00");

        var first = await _sales.SoldAsync(order, "2");
        await AssertStatesAsync(order, "none", "none", "0.00");

        await PostedAsync(first);
        await AssertStatesAsync(order, "part", "none", "0.00");

        await PaidAsync(first, "20.00");
        await AssertStatesAsync(order, "part", "part", "20.00");

        var second = await _sales.SoldAsync(order, "2");
        await PostedAsync(second);
        await PaidAsync(second, "50.00");
        await AssertStatesAsync(order, "full", "part", "70.00");

        await PaidAsync(first, "30.00");
        await AssertStatesAsync(order, "full", "full", "100.00");
    }

    [Fact]
    public async Task Money_held_counts_and_a_return_lowers_what_is_paid()
    {
        var order = await OrderAsync();
        await _sales.TrackedAsync(() => _sales.TakenAsync(order, "100.00"));
        await AssertStatesAsync(order, "none", "full", "100.00");

        var invoice = await _sales.SoldAsync(order, "2");
        await PostedAsync(invoice);
        await AssertStatesAsync(order, "part", "full", "100.00");

        await CreditAsync(invoice, "return", new { invoiceLineId = await LineIdAsync(invoice), quantity = "1" });

        await AssertStatesAsync(order, "part", "part", "75.00");
    }

    [Fact]
    public async Task A_price_credit_that_takes_back_a_raise_does_not_lower_what_is_paid()
    {
        var order = await OrderAsync();
        var invoice = await _sales.SoldAsync(order, "4", "30.00");
        await PostedAsync(invoice);

        await CreditAsync(invoice, "price", new { invoiceLineId = await LineIdAsync(invoice), newUnitPrice = "25.00" });
        await PaidAsync(invoice, "100.00");

        await AssertStatesAsync(order, "full", "full", "100.00");
    }

    [Fact]
    public async Task A_return_at_a_raised_price_lowers_what_is_paid_by_the_orders_price()
    {
        var order = await OrderAsync();
        var invoice = await _sales.SoldAsync(order, "4", "30.00");
        await PostedAsync(invoice);

        await CreditAsync(invoice, "return", new { invoiceLineId = await LineIdAsync(invoice), quantity = "1" });
        await PaidAsync(invoice, "90.00");

        // Three pieces stay sold, 75.00 at the order's price; the raise on them and on the returned one counts for nothing.
        await AssertStatesAsync(order, "full", "full", "75.00");
    }

    [Fact]
    public async Task Extra_goods_on_an_invoice_are_not_the_orders_payment()
    {
        var other = await _sales.CreateProductAsync("P-2", vatRate: "18");
        await _sales.TrackedAsync(() => _sales.ReceiveAsync(_shop, other, 10m, 10m));
        var order = await OrderAsync();
        var invoice = await _sales.SoldAsync(order, "2");
        await EditAsync(invoice, Line(_product, "2", "25.00"), Line(other, "3", "40.00"));
        await PostedAsync(invoice);

        await PaidAsync(invoice, "170.00");

        await AssertStatesAsync(order, "part", "part", "50.00");
    }

    [Fact]
    public async Task An_order_sold_in_full_at_a_lower_price_is_paid_in_full_once_nothing_is_owed()
    {
        var order = await OrderAsync();
        var invoice = await _sales.SoldAsync(order, "4", "20.00");
        await PostedAsync(invoice);
        await AssertStatesAsync(order, "full", "none", "0.00");

        await PaidAsync(invoice, "80.00");

        await AssertStatesAsync(order, "full", "full", "80.00");
    }

    [Fact]
    public async Task Moved_follows_the_transfers_and_is_left_out_where_the_question_does_not_arise()
    {
        var depot = await _sales.CreateWarehouseAsync("DEPOT");
        await _sales.TrackedAsync(() => _sales.ReceiveAsync(depot, _product, 10m, 10m));
        var order = await OrderAsync();
        await AssertMovedAsync(order, "none", ("4", "0", "4"));

        await SendAsync(order, depot, "2");
        await AssertMovedAsync(order, "part", ("4", "2", "2"));

        await SendAsync(order, depot, "2");
        await AssertMovedAsync(order, "full", ("4", "4", "0"));

        // Sold from the shop's own stock: nothing was ever to be sent.
        var shelf = await OrderAsync();
        await PostedAsync(await _sales.SoldAsync(shelf, "4"));
        Assert.False((await OrderReadAsync(_sales.Client, shelf)).TryGetProperty("moved", out _));
        Assert.False((await ListedAsync(_sales.Client, shelf)).TryGetProperty("moved", out _));

        var service = await _sales.CreateProductAsync("S-1", kind: "service", vatRate: "18");
        var work = await _sales.AdvanceOrderAsync(_customer, _shop, service, "1", "25.00");
        var read = await OrderReadAsync(_sales.Client, work);
        Assert.False(read.TryGetProperty("moved", out _));
        Assert.Equal("none", Text(read, "sold"));
        Assert.Empty(read.GetProperty("toSend").EnumerateArray());
    }

    [Fact]
    public async Task A_member_limited_to_a_shop_lists_its_orders_and_amounts_need_the_right_to_read_payments()
    {
        var second = await _sales.CreateWarehouseAsync("SECOND");
        var order = await OrderAsync();
        var elsewhere = await _sales.AdvanceOrderAsync(_customer, second, _product, "4", "25.00");
        await _sales.TrackedAsync(() => _sales.TakenAsync(order, "30.00"));

        var seller = await MemberAsync(host.Harness, _sales.Client, "Sales");
        await RestrictAsync(host.Harness, seller.Email, _shop);
        var row = Assert.Single((await ListAsync(seller.Browser)).EnumerateArray());
        Assert.Equal((order, "30.00"), (Id(row), Text(row.GetProperty("paid"), "amount")));
        using var hidden = await seller.Browser.GetAsync($"/api/sales/orders/{elsewhere}", Ct);
        Assert.Equal(HttpStatusCode.NotFound, hidden.StatusCode);

        var reader = await MemberAsync(host.Harness, _sales.Client, await RoleAsync("sales.read"));
        foreach (var answer in new[] { await OrderReadAsync(reader.Browser, order), await ListedAsync(reader.Browser, order) })
        {
            Assert.Equal(("none", "none"), (Text(answer, "sold"), Text(answer, "moved")));
            Assert.False(answer.TryGetProperty("paid", out _));
        }
    }

    private static Guid Id(JsonElement element) => element.GetProperty("id").GetGuid();

    private static string? Text(JsonElement element, string name) => element.GetProperty(name).GetString();

    private static object Line(Guid product, string quantity, string unitPrice) => new { productId = product, quantity, unitPrice, discountPercent = "0" };

    private Task<Guid> OrderAsync() => _sales.AdvanceOrderAsync(_customer, _shop, _product, "4", "25.00");

    private async Task PostedAsync(Guid document) => await _sales.TrackedAsync(() => _sales.PostAndReadAsync(document));

    private async Task<Guid> LineIdAsync(Guid invoice) =>
        (await ReadAsync($"/api/sales/invoices/{invoice}")).GetProperty("lines")[0].GetProperty("id").GetGuid();

    private async Task CreditAsync(Guid invoice, string kind, object line)
    {
        var note = Id(await CreatedAsync(_sales.PostJsonAsync(
            $"/api/sales/invoices/{invoice}/credit-notes",
            new { issueDate = _sales.Today, kind, lines = new[] { line } })));
        await PostedAsync(note);
    }

    private async Task PaidAsync(Guid invoice, string amount) =>
        await _sales.TrackedAsync(async () => await CreatedAsync(_sales.PostJsonAsync(
            "/api/payments/payments",
            new { invoiceId = invoice, amount, method = "bank", paymentDate = _sales.Today })));

    private async Task SendAsync(Guid order, Guid from, string quantity) =>
        await _sales.TrackedAsync(async () => await CreatedAsync(BffHarness.PostJsonAsync(
            _sales.Client,
            $"/api/sales/orders/{order}/transfer",
            new { fromWarehouseId = from, lines = new[] { new { productId = _product, quantity } } },
            new Dictionary<string, string> { ["Idempotency-Key"] = Guid.NewGuid().ToString() })));

    /// <summary>Saves the draft invoice with other lines, as its screen does.</summary>
    private async Task EditAsync(Guid invoice, params object[] lines)
    {
        var read = await ReadAsync($"/api/sales/invoices/{invoice}");
        var saved = await _sales.PutJsonAsync($"/api/sales/invoices/{invoice}", new
        {
            customerId = _customer,
            issueDate = _sales.Today,
            warehouseId = _shop,
            version = read.GetProperty("version").GetInt32(),
            lines,
        });
        Assert.True(saved.StatusCode == HttpStatusCode.OK, await saved.Content.ReadAsStringAsync(Ct));
    }

    /// <summary>The order's read and its row in the list say the same: what is sold, and what is paid of 100.00.</summary>
    private async Task AssertStatesAsync(Guid order, string sold, string paid, string amount)
    {
        foreach (var answer in new[] { await OrderReadAsync(_sales.Client, order), await ListedAsync(_sales.Client, order) })
        {
            var money = answer.GetProperty("paid");
            Assert.Equal((sold, paid, amount, "100.00"), (Text(answer, "sold"), Text(money, "state"), Text(money, "amount"), Text(money, "total")));
        }
    }

    private async Task AssertMovedAsync(Guid order, string state, (string Quantity, string Moved, string Left) goods)
    {
        var read = await OrderReadAsync(_sales.Client, order);
        var row = Assert.Single(read.GetProperty("toSend").EnumerateArray());
        Assert.Equal(state, Text(read, "moved"));
        Assert.Equal(
            (Number(goods.Quantity), Number(goods.Moved), Number(goods.Left)),
            (SalesHarness.Amount(row.GetProperty("quantity")), SalesHarness.Amount(row.GetProperty("moved")), SalesHarness.Amount(row.GetProperty("leftToSend"))));

        var listed = await ListedAsync(_sales.Client, order);
        Assert.Equal(state, Text(listed, "moved"));
        Assert.False(listed.TryGetProperty("toSend", out _));

        static decimal Number(string value) => decimal.Parse(value, System.Globalization.CultureInfo.InvariantCulture);
    }

    private static async Task<JsonElement> OrderReadAsync(HttpClient browser, Guid order)
    {
        using var response = await browser.GetAsync($"/api/sales/orders/{order}", Ct);
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync(Ct));
        return await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
    }

    private static async Task<JsonElement> ListAsync(HttpClient browser)
    {
        using var response = await browser.GetAsync("/api/sales/orders?limit=50", Ct);
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync(Ct));
        return await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
    }

    private static async Task<JsonElement> ListedAsync(HttpClient browser, Guid order) =>
        Assert.Single((await ListAsync(browser)).EnumerateArray(), row => Id(row) == order);

    private Task<JsonElement> ReadAsync(string path) => _sales.Client.GetFromJsonAsync<JsonElement>(path, Ct)!;

    /// <summary>A role of the company that holds one permission: no starter role reads orders without reading payments.</summary>
    private async Task<string> RoleAsync(string permission)
    {
        var name = $"r-{Guid.NewGuid():N}";
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(host.Harness.OwnerConnectionString, Ct);
        await TestDatabase.ExecuteAsync(
            owner,
            $"INSERT INTO identity.tenant_roles (id, tenant_id, name) VALUES (gen_random_uuid(), '{_sales.Tenant.Value}', '{name}')",
            Ct);
        Assert.Equal(
            1,
            await TestDatabase.ExecuteAsync(
                owner,
                $"INSERT INTO identity.tenant_role_permissions (role_id, permission, tenant_id) SELECT id, '{permission}', tenant_id FROM identity.tenant_roles WHERE name = '{name}'",
                Ct));
        return name;
    }
}
