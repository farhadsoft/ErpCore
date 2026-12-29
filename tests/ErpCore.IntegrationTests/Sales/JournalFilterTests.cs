using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ErpCore.SharedKernel;

namespace ErpCore.IntegrationTests.Sales;

/// <summary>
/// The journals filter on the server (GAP-01): a period, a text search and a warehouse narrow the invoices, orders, payments
/// and stock movements, the newest come first, and each row carries the names the journal shows.
/// </summary>
public sealed class JournalFilterTests(PostgresFixture postgres) : IAsyncLifetime, IClassFixture<PostgresFixture>
{
    private SalesHarness _sales = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _sales = new SalesHarness(postgres, "journal-filter");
        await _sales.InitializeAsync();
    }

    public async ValueTask DisposeAsync() => await _sales.DisposeAsync();

    [Fact]
    public async Task Invoices_filter_by_period_text_and_warehouse_newest_first_with_the_customer_name()
    {
        var main = await _sales.CreateWarehouseAsync("MAIN");
        var shop = await _sales.CreateWarehouseAsync("SHOP");
        var acme = await _sales.CreateCustomerAsync("Acme Sp. z o.o.");
        var globex = await _sales.CreateCustomerAsync("Globex 100% Ltd", "2222222222");
        var product = await _sales.CreateProductAsync();

        var november = await _sales.DraftAsync(acme, main, product, 1m, 10m, issueDate: "2026-11-10");
        var december = await _sales.DraftAsync(globex, shop, product, 1m, 10m, issueDate: "2026-12-05");
        var latest = await _sales.DraftAsync(acme, shop, product, 1m, 10m, issueDate: "2026-12-06");

        var all = await ListAsync("/api/sales/invoices");
        Assert.Equal([latest, december, november], all.Select(Id));
        Assert.Equal("Acme Sp. z o.o.", all[0].GetProperty("customerName").GetString());

        Assert.Equal([latest, december], (await ListAsync("/api/sales/invoices?from=2026-12-01")).Select(Id));
        Assert.Equal([november], (await ListAsync("/api/sales/invoices?to=2026-11-30")).Select(Id));
        Assert.Equal([december], (await ListAsync("/api/sales/invoices?from=2026-12-05&to=2026-12-05")).Select(Id));
        Assert.Equal([latest, november], (await ListAsync("/api/sales/invoices?q=acme")).Select(Id));
        Assert.Equal([december], (await ListAsync("/api/sales/invoices?q=100%25")).Select(Id));
        Assert.Empty(await ListAsync("/api/sales/invoices?q=10_%25"));
        Assert.Equal([latest, december], (await ListAsync($"/api/sales/invoices?warehouseId={shop}")).Select(Id));
        Assert.Equal([december], (await ListAsync($"/api/sales/invoices?limit=1&cursor={latest}")).Select(Id));
    }

    [Fact]
    public async Task A_posted_invoice_is_found_by_its_number()
    {
        var warehouse = await _sales.CreateWarehouseAsync();
        var customer = await _sales.CreateCustomerAsync();
        var product = await _sales.CreateProductAsync();
        await _sales.ReceiveAsync(warehouse, product, 5m, 1m);
        var invoice = await _sales.DraftAsync(customer, warehouse, product, 1m, 10m);
        _ = await _sales.DraftAsync(customer, warehouse, product, 1m, 10m);
        var number = (await _sales.PostAndReadAsync(invoice)).GetProperty("number").GetString()!;

        Assert.Equal([invoice], (await ListAsync($"/api/sales/invoices?q={Uri.EscapeDataString(number)}")).Select(Id));
    }

    [Fact]
    public async Task Orders_filter_by_period_and_customer_name_newest_first()
    {
        var acme = await _sales.CreateCustomerAsync("Acme Sp. z o.o.");
        var globex = await _sales.CreateCustomerAsync("Globex Ltd", "2222222222");
        var product = await _sales.CreateProductAsync();

        var first = await OrderAsync(acme, product, "2026-11-10");
        var second = await OrderAsync(globex, product, "2026-12-05");

        var all = await ListAsync("/api/sales/orders");
        Assert.Equal([second, first], all.Select(Id));
        Assert.Equal("Globex Ltd", all[0].GetProperty("customerName").GetString());
        Assert.Equal([first], (await ListAsync("/api/sales/orders?to=2026-11-30")).Select(Id));
        Assert.Equal([second], (await ListAsync("/api/sales/orders?q=GLOBEX")).Select(Id));
    }

    [Fact]
    public async Task Invoices_and_orders_find_a_customer_named_with_the_Azerbaijani_I_by_the_dotless_i()
    {
        // İ and ı fold to i, as the record lists do, so ILKIN finds İlkin and qızıl finds QIZIL.
        var qizil = await _sales.CreateCustomerAsync("QIZIL MMC");
        var ilkin = await _sales.CreateCustomerAsync("İlkin Ltd", "2222222222");
        var warehouse = await _sales.CreateWarehouseAsync();
        var product = await _sales.CreateProductAsync();

        var invoice = await _sales.DraftAsync(qizil, warehouse, product, 1m, 10m);
        var order = await OrderAsync(ilkin, product, "2026-12-05");

        Assert.Equal([invoice], (await ListAsync($"/api/sales/invoices?q={Uri.EscapeDataString("qızıl")}")).Select(Id));
        Assert.Equal([order], (await ListAsync("/api/sales/orders?q=ILKIN")).Select(Id));
    }

    [Fact]
    public async Task A_posted_invoice_is_found_by_its_buyer_name_with_the_Azerbaijani_I_after_the_customer_is_renamed()
    {
        var warehouse = await _sales.CreateWarehouseAsync();
        var customer = await _sales.CreateCustomerAsync("Qızıl MMC");
        var product = await _sales.CreateProductAsync();
        await _sales.ReceiveAsync(warehouse, product, 5m, 1m);
        var invoice = await _sales.DraftAsync(customer, warehouse, product, 1m, 10m);
        await _sales.PostAndReadAsync(invoice);

        // The customer's current name no longer matches; only the buyer name the posted invoice keeps does.
        var record = await _sales.Client.GetFromJsonAsync<JsonElement>($"/api/metadata/records/customer/{customer}", Ct);
        var renamed = await _sales.PutJsonAsync(
            $"/api/metadata/records/customer/{customer}",
            new
            {
                version = record.GetProperty("version").GetInt32(),
                data = new Dictionary<string, object?> { ["name"] = "Gümüş MMC", ["kind"] = "legal", ["country"] = "PL", ["taxId"] = "1111111111" },
            });
        Assert.True(renamed.StatusCode == HttpStatusCode.OK, await renamed.Content.ReadAsStringAsync(Ct));

        // The stored buyer name holds ı: only folding the column, not just the search text, finds it for QIZIL.
        Assert.Equal([invoice], (await ListAsync("/api/sales/invoices?q=QIZIL")).Select(Id));
    }

    [Fact]
    public async Task Payments_filter_by_payment_date()
    {
        var warehouse = await _sales.CreateWarehouseAsync();
        var customer = await _sales.CreateCustomerAsync();
        var product = await _sales.CreateProductAsync();
        await _sales.ReceiveAsync(warehouse, product, 5m, 1m);
        var invoice = await _sales.DraftAsync(customer, warehouse, product, 1m, 100m);
        Assert.Equal(HttpStatusCode.OK, (await _sales.PostAsync(invoice)).StatusCode);

        var early = await PayAsync(invoice, "2026-11-28");
        var late = await PayAsync(invoice, "2026-12-02");

        Assert.Equal([late, early], (await ListAsync("/api/payments/payments")).Select(Id));
        Assert.Equal([late], (await ListAsync("/api/payments/payments?from=2026-12-01")).Select(Id));
        Assert.Equal([early], (await ListAsync("/api/payments/payments?to=2026-11-30")).Select(Id));
    }

    [Fact]
    public async Task Movements_come_newest_first_with_the_warehouse_name_and_filter_by_day()
    {
        var warehouse = await _sales.CreateWarehouseAsync("MAIN");
        var product = await _sales.CreateProductAsync();
        // Read the day on both sides of the receipts, so a run across the company's midnight cannot put them in the "other" day.
        var dayBefore = CompanyTime.Today(DateTimeOffset.UtcNow, "Europe/Warsaw");
        await _sales.ReceiveAsync(warehouse, product, 5m, 1m, _sales.Today);
        await _sales.ReceiveAsync(warehouse, product, 3m, 1m, _sales.Today);

        var page = await _sales.Client.GetFromJsonAsync<JsonElement>($"/api/inventory/movements?productId={product}", Ct);
        var items = page.GetProperty("items").EnumerateArray().ToList();
        Assert.Equal([3m, 5m], items.Select(item => SalesHarness.Amount(item.GetProperty("quantity"))));
        Assert.Equal("Warehouse MAIN", items[0].GetProperty("warehouseName").GetString());

        var dayAfter = CompanyTime.Today(DateTimeOffset.UtcNow, "Europe/Warsaw");
        var tomorrow = dayAfter.AddDays(1).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
        var yesterday = dayBefore.AddDays(-1).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
        Assert.Equal(2, (await _sales.Client.GetFromJsonAsync<JsonElement>(
            $"/api/inventory/movements?productId={product}&to=9999-12-31", Ct)).GetProperty("items").GetArrayLength());
        Assert.Empty((await _sales.Client.GetFromJsonAsync<JsonElement>(
            $"/api/inventory/movements?productId={product}&from={tomorrow}", Ct)).GetProperty("items").EnumerateArray());
        Assert.Empty((await _sales.Client.GetFromJsonAsync<JsonElement>(
            $"/api/inventory/movements?productId={product}&to={yesterday}", Ct)).GetProperty("items").EnumerateArray());

        var first = await _sales.Client.GetFromJsonAsync<JsonElement>($"/api/inventory/movements?productId={product}&limit=1", Ct);
        var cursor = first.GetProperty("nextCursor").GetGuid();
        var second = await _sales.Client.GetFromJsonAsync<JsonElement>(
            $"/api/inventory/movements?productId={product}&limit=1&cursor={cursor}", Ct);
        Assert.Equal(5m, SalesHarness.Amount(second.GetProperty("items").EnumerateArray().Single().GetProperty("quantity")));
    }

    private static Guid Id(JsonElement row) => row.GetProperty("id").GetGuid();

    private async Task<List<JsonElement>> ListAsync(string path) =>
        [.. (await _sales.Client.GetFromJsonAsync<JsonElement>(path, Ct)).EnumerateArray()];

    private async Task<Guid> OrderAsync(Guid customer, Guid product, string orderDate)
    {
        var response = await _sales.PostJsonAsync(
            "/api/sales/orders",
            new
            {
                customerId = customer,
                orderDate,
                lines = new[] { new { productId = product, quantity = "1", unitPrice = "10", discountPercent = "0" } },
            });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();
    }

    private async Task<Guid> PayAsync(Guid invoice, string paymentDate)
    {
        var response = await _sales.PostJsonAsync(
            "/api/payments/payments",
            new { invoiceId = invoice, amount = "10.00", method = "bank", paymentDate });
        Assert.True(response.StatusCode == HttpStatusCode.Created, await response.Content.ReadAsStringAsync(Ct));
        return (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();
    }
}
