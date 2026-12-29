using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Npgsql;

namespace ErpCore.IntegrationTests.Sales;

/// <summary>
/// Turning a draft order into a draft invoice is one step or none: the order row is locked, the draft check happens again inside the
/// transaction, and the invoice and the order's link commit together. Two callers therefore produce one invoice and one refusal, and a
/// failure after the invoice is tracked leaves no orphan draft behind.
/// </summary>
public sealed class OrderInvoiceTests(PostgresFixture postgres) : IAsyncLifetime, IClassFixture<PostgresFixture>
{
    private SalesHarness _harness = null!;

    private Guid _warehouse;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _harness = new SalesHarness(postgres, "order-invoice");
        await _harness.InitializeAsync();
    }

    public async ValueTask DisposeAsync() => await _harness.DisposeAsync();

    [Fact]
    public async Task Two_conversions_of_one_order_produce_one_invoice()
    {
        var order = await DraftOrderAsync();

        var conversions = await Task.WhenAll(ConvertAsync(order), ConvertAsync(order));

        Assert.Single(conversions, response => response.StatusCode == HttpStatusCode.Created);
        var refused = conversions.Single(response => response.StatusCode == HttpStatusCode.Conflict);
        using var problem = JsonDocument.Parse(await refused.Content.ReadAsStringAsync(Ct));
        Assert.Equal("sales.order_already_invoiced", problem.RootElement.GetProperty("code").GetString());

        Assert.Equal(1, await InvoiceCountAsync());
        Assert.NotNull(await OrderInvoiceIdAsync(order));
    }

    [Fact]
    public async Task A_second_conversion_is_refused_with_the_stable_code()
    {
        var order = await DraftOrderAsync();
        Assert.Equal(HttpStatusCode.Created, (await ConvertAsync(order)).StatusCode);

        var repeat = await ConvertAsync(order);
        Assert.Equal(HttpStatusCode.Conflict, repeat.StatusCode);
        using var problem = JsonDocument.Parse(await repeat.Content.ReadAsStringAsync(Ct));
        Assert.Equal("sales.order_already_invoiced", problem.RootElement.GetProperty("code").GetString());
        Assert.Equal(1, await InvoiceCountAsync());
    }

    [Fact]
    public async Task A_failure_at_the_order_link_leaves_no_invoice()
    {
        var order = await DraftOrderAsync();

        // The link save is the only update of the order in this command, so a trigger that refuses it lands exactly between the
        // invoice save and the commit: before the fix the draft invoice was already its own transaction and stayed behind.
        await using var owner = new NpgsqlConnection(_harness.Handler.OwnerConnectionString);
        await owner.OpenAsync(Ct);
        await TestDatabase.ExecuteAsync(
            owner,
            """
            CREATE FUNCTION test_fail_order_link() RETURNS trigger AS $$
            BEGIN RAISE EXCEPTION 'fault injection: the order link cannot be saved'; END;
            $$ LANGUAGE plpgsql;
            CREATE TRIGGER test_fail_order_link BEFORE UPDATE ON sales.orders
              FOR EACH ROW EXECUTE FUNCTION test_fail_order_link();
            """,
            Ct);
        try
        {
            var failed = await ConvertAsync(order);
            Assert.Equal(HttpStatusCode.InternalServerError, failed.StatusCode);
            Assert.Equal(0, await InvoiceCountAsync());
            Assert.Null(await OrderInvoiceIdAsync(order));
        }
        finally
        {
            await TestDatabase.ExecuteAsync(
                owner,
                "DROP TRIGGER IF EXISTS test_fail_order_link ON sales.orders; DROP FUNCTION IF EXISTS test_fail_order_link();",
                Ct);
        }
    }

    [Fact]
    public async Task An_orders_invoice_for_a_customer_switched_off_since_says_to_turn_them_on()
    {
        var converted = await ConvertAsync(await DraftOrderAsync());
        Assert.Equal(HttpStatusCode.Created, converted.StatusCode);
        var invoice = await converted.Content.ReadFromJsonAsync<JsonElement>(Ct);
        var customer = $"/api/metadata/records/customer/{invoice.GetProperty("customerId").GetGuid()}";
        var record = await _harness.Client.GetFromJsonAsync<JsonElement>(customer, Ct);
        var saved = await _harness.PutJsonAsync(customer, new
        {
            version = record.GetProperty("version").GetInt32(),
            data = new { name = "Acme Sp. z o.o.", kind = "legal", country = "PL", taxId = "1111111111", isActive = false },
        });
        Assert.True(saved.IsSuccessStatusCode, await saved.Content.ReadAsStringAsync(Ct));

        var refused = await _harness.PostAsync(invoice.GetProperty("id").GetGuid());

        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        using var problem = JsonDocument.Parse(await refused.Content.ReadAsStringAsync(Ct));
        Assert.Equal("sales.invoice_customer_off", problem.RootElement.GetProperty("code").GetString());
        Assert.True(problem.RootElement.GetProperty("fromOrder").GetBoolean());
        Assert.Equal(
            "Acme Sp. z o.o. is switched off. The invoice keeps the order's customer: turn Acme Sp. z o.o. on again, or ask an administrator to, then post it.",
            problem.RootElement.GetProperty("title").GetString());
    }

    private async Task<Guid> DraftOrderAsync()
    {
        _warehouse = await _harness.CreateWarehouseAsync();
        var customer = await _harness.CreateCustomerAsync();
        var product = await _harness.CreateProductAsync();
        await _harness.ReceiveAsync(_warehouse, product, 10m, 10m);

        var created = await _harness.PostJsonAsync(
            "/api/sales/orders",
            new
            {
                customerId = customer,
                orderDate = DateOnly.FromDateTime(DateTime.UtcNow).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                lines = new[]
                {
                    new Dictionary<string, object?>
                    {
                        ["productId"] = product,
                        ["quantity"] = "2",
                        ["unitPrice"] = "100.00",
                        ["discountPercent"] = "0",
                    },
                },
            });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var body = await created.Content.ReadFromJsonAsync<JsonElement>(Ct);
        return body.GetProperty("id").GetGuid();
    }

    private Task<HttpResponseMessage> ConvertAsync(Guid order) =>
        _harness.PostJsonAsync(
            $"/api/sales/orders/{order}/invoice",
            new
            {
                issueDate = DateOnly.FromDateTime(DateTime.UtcNow).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                warehouseId = _warehouse,
            });

    private Task<long> InvoiceCountAsync() => CompanyCountAsync("sales.invoices");

    private async Task<Guid?> OrderInvoiceIdAsync(Guid order)
    {
        await using var owner = new NpgsqlConnection(_harness.Handler.OwnerConnectionString);
        await owner.OpenAsync(Ct);
        var values = await TestDatabase.StringsAsync(
            owner,
            $"""
             SELECT coalesce(invoice_id::text, '')
               FROM sales.orders
              WHERE id = '{order}' AND tenant_id = '{_harness.Tenant.Value}'
             """,
            Ct);
        var link = Assert.Single(values);
        return link.Length > 0 ? Guid.Parse(link) : null;
    }

    private async Task<long> CompanyCountAsync(string table)
    {
        await using var owner = new NpgsqlConnection(_harness.Handler.OwnerConnectionString);
        await owner.OpenAsync(Ct);
        return await TestDatabase.CountAsync(
            owner,
            $"SELECT count(*) FROM {table} WHERE tenant_id = '{_harness.Tenant.Value}'",
            Ct);
    }
}
