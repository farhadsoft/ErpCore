using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ErpCore.IntegrationTests.Auth;
using Npgsql;
using static ErpCore.IntegrationTests.Auth.LocationScopeSetup;

namespace ErpCore.IntegrationTests.Sales;

/// <summary>
/// A customer order's number (GH #823): taken on the transaction of the first save, one series per company and order-date year,
/// no number lost to a failed save, and never changed or given again afterwards. Each Fact works in a company of its own on one shared host.
/// </summary>
public sealed class OrderNumberTests(PostgresFixture postgres, SharedHost host)
    : IAsyncLifetime, IClassFixture<PostgresFixture>, IClassFixture<SharedHost>
{
    private const string Day = "2026-03-05";

    private SalesHarness _company = null!;

    private Guid _customer;

    private Guid _product;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _company = SalesHarness.OnHost(await host.EnsureStartedAsync(postgres), "order-number");
        await _company.InitializeAsync();
        _customer = await _company.CreateCustomerAsync("Kappa Trade");
        _product = await _company.CreateProductAsync();
    }

    public async ValueTask DisposeAsync() => await _company.DisposeAsync();

    [Fact]
    public async Task Two_orders_of_one_day_and_customer_get_the_next_two_numbers()
    {
        var first = await CreateAsync(Day);
        var second = await CreateAsync(Day);
        var earlierYear = await CreateAsync("2025-12-31");

        Assert.Equal("SF/2026/0001", Number(first));
        Assert.Equal("SF/2026/0002", Number(second));
        Assert.Equal("SF/2025/0001", Number(earlierYear));
        Assert.Equal("SF/2026/0002", Number(await OrderAsync(Id(second))));
    }

    [Fact]
    public async Task Concurrent_saves_never_share_a_number()
    {
        var created = await Task.WhenAll(Enumerable.Range(0, 12).Select(_ => CreateAsync(Day)));

        Assert.Equal(
            Enumerable.Range(1, 12).Select(n => string.Create(CultureInfo.InvariantCulture, $"SF/2026/{n:D4}")),
            created.Select(order => Number(order)!).Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task Each_company_counts_its_own_orders()
    {
        await CreateAsync(Day);
        await CreateAsync(Day);

        var other = SalesHarness.OnHost(_company.Handler, "order-number-other");
        await other.InitializeAsync();
        var customer = await other.CreateCustomerAsync("Lambda Trade");
        var product = await other.CreateProductAsync();
        var theirs = await other.PostJsonAsync("/api/sales/orders", Body(customer, product, Day));

        Assert.Equal("SF/2026/0001", Number(await ReadAsync(theirs, HttpStatusCode.Created)));
    }

    [Fact]
    public async Task A_save_that_fails_takes_no_number()
    {
        Assert.Equal("SF/2026/0001", Number(await CreateAsync(Day)));

        // The insert of the order itself fails, after everything that leads up to it, the number included.
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(_company.Handler.OwnerConnectionString, Ct);
        await TestDatabase.ExecuteAsync(
            owner,
            """
            CREATE FUNCTION test_fail_order_insert() RETURNS trigger AS $$
            BEGIN RAISE EXCEPTION 'fault injection: the order cannot be saved'; END;
            $$ LANGUAGE plpgsql;
            CREATE TRIGGER test_fail_order_insert BEFORE INSERT ON sales.orders
              FOR EACH ROW EXECUTE FUNCTION test_fail_order_insert();
            """,
            Ct);
        try
        {
            var failed = await _company.PostJsonAsync("/api/sales/orders", Body(_customer, _product, Day));
            Assert.Equal(HttpStatusCode.InternalServerError, failed.StatusCode);
        }
        finally
        {
            await TestDatabase.ExecuteAsync(
                owner,
                "DROP TRIGGER test_fail_order_insert ON sales.orders; DROP FUNCTION test_fail_order_insert();",
                Ct);
        }

        Assert.Equal("SF/2026/0002", Number(await CreateAsync(Day)));
    }

    [Fact]
    public async Task A_date_outside_the_series_years_is_refused_on_the_date_field()
    {
        var refused = await _company.PostJsonAsync("/api/sales/orders", Body(_customer, _product, "1999-12-31"));

        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        using var problem = JsonDocument.Parse(await refused.Content.ReadAsStringAsync(Ct));
        Assert.Equal("numbering.year_invalid", problem.RootElement.GetProperty("code").GetString());
        Assert.True(problem.RootElement.GetProperty("errors").TryGetProperty("/orderDate", out _));
    }

    [Fact]
    public async Task A_repeated_save_returns_the_same_order_and_number()
    {
        var key = new Dictionary<string, string> { ["Idempotency-Key"] = Guid.NewGuid().ToString("N") };
        var body = Body(_customer, _product, Day);

        var first = await ReadAsync(await BffHarness.PostJsonAsync(_company.Client, "/api/sales/orders", body, key), HttpStatusCode.Created);
        var again = await ReadAsync(await BffHarness.PostJsonAsync(_company.Client, "/api/sales/orders", body, key), HttpStatusCode.Created);

        Assert.Equal("SF/2026/0001", Number(first));
        Assert.Equal("SF/2026/0001", Number(again));
        Assert.Equal(Id(first), Id(again));
        Assert.Equal("SF/2026/0002", Number(await CreateAsync(Day)));
    }

    [Fact]
    public async Task The_number_stays_through_edits_marks_and_invoicing_and_links_both_ways()
    {
        var warehouse = await _company.CreateWarehouseAsync();
        await _company.ReceiveAsync(warehouse, _product, 10m, 10m);
        var order = await CreateAsync(_company.Today, warehouse);
        var id = Id(order);
        var number = Number(order)!;

        var moved = await _company.PutJsonAsync(
            $"/api/sales/orders/{id}",
            Body(_customer, _product, "2027-01-10", warehouse, order.GetProperty("version").GetInt32()));
        Assert.Equal(number, Number(await ReadAsync(moved, HttpStatusCode.OK)));

        var marked = await _company.PostJsonAsync($"/api/sales/orders/{id}/mark-for-deletion", new { });
        Assert.Equal(number, Number(await ReadAsync(marked, HttpStatusCode.OK)));
        var unmarked = await _company.PostJsonAsync($"/api/sales/orders/{id}/unmark-for-deletion", new { });
        Assert.Equal(number, Number(await ReadAsync(unmarked, HttpStatusCode.OK)));

        var made = await ReadAsync(
            await _company.PostJsonAsync($"/api/sales/orders/{id}/invoice", new { issueDate = _company.Today, warehouseId = warehouse }),
            HttpStatusCode.Created);
        var invoiceId = Id(made);
        Assert.Equal(number, made.GetProperty("orderNumber").GetString());

        // A draft invoice has no number yet; a posted one does, and the order names it.
        Assert.Equal(JsonValueKind.Null, (await OrderAsync(id)).GetProperty("invoiceNumber").ValueKind);
        var posted = await _company.PostAndReadAsync(invoiceId);
        var invoiceNumber = posted.GetProperty("number").GetString();
        Assert.Equal(number, posted.GetProperty("orderNumber").GetString());

        var invoiced = await OrderAsync(id);
        Assert.Equal(number, Number(invoiced));
        Assert.Equal(invoiceNumber, invoiced.GetProperty("invoiceNumber").GetString());
        var listedOrder = Assert.Single((await GetAsync("/api/sales/orders")).EnumerateArray());
        Assert.Equal(invoiceNumber, listedOrder.GetProperty("invoiceNumber").GetString());
        var listedInvoice = Assert.Single((await GetAsync("/api/sales/invoices")).EnumerateArray());
        Assert.Equal(number, listedInvoice.GetProperty("orderNumber").GetString());
        Assert.Equal(number, (await GetAsync($"/api/sales/invoices/{invoiceId}")).GetProperty("orderNumber").GetString());

        Assert.Contains(number, await TextAsync("/api/sales/orders/export?format=csv"), StringComparison.Ordinal);
        var invoices = await TextAsync("/api/sales/invoices/export?format=csv");
        Assert.Contains("Order number", invoices, StringComparison.Ordinal);
        Assert.Contains(number, invoices, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_list_search_finds_an_order_by_its_number_or_customer()
    {
        var first = Id(await CreateAsync(Day));
        var second = Id(await CreateAsync(Day));

        Assert.Equal([second], await IdsAsync("/api/sales/orders?q=0002"));
        Assert.Equal([first], await IdsAsync("/api/sales/orders?q=sf/2026/0001"));
        Assert.Equal([second, first], await IdsAsync("/api/sales/orders?q=kappa"));
        Assert.Empty(await IdsAsync("/api/sales/orders?q=SF/2025"));
    }

    [Fact]
    public async Task A_member_does_not_read_the_number_of_another_shops_document()
    {
        var own = await _company.CreateWarehouseAsync("SHOPA");
        var other = await _company.CreateWarehouseAsync("SHOPB");
        await _company.ReceiveAsync(own, _product, 10m, 10m);
        await _company.ReceiveAsync(other, _product, 10m, 10m);

        // Each order is invoiced from the other shop than its own.
        var (ownOrder, _) = await InvoicedAsync(own, other);
        var (_, ownInvoice) = await InvoicedAsync(other, own);
        var (bothOrder, bothInvoice) = await InvoicedAsync(own, own);

        var member = await MemberAsync(_company.Handler, _company.Client, "Sales");
        await RestrictAsync(_company.Handler, member.Email, own);

        var order = await member.Browser.GetFromJsonAsync<JsonElement>($"/api/sales/orders/{ownOrder}", Ct);
        Assert.Equal("invoiced", order.GetProperty("status").GetString());
        Assert.Equal(JsonValueKind.Null, order.GetProperty("invoiceId").ValueKind);
        Assert.Empty(order.GetProperty("invoices").EnumerateArray());
        Assert.Equal(JsonValueKind.Null, order.GetProperty("invoiceNumber").ValueKind);
        var listedOrders = (await member.Browser.GetFromJsonAsync<JsonElement>("/api/sales/orders", Ct)).EnumerateArray().ToList();
        Assert.Equal(JsonValueKind.Null, listedOrders.Single(row => Id(row) == ownOrder).GetProperty("invoiceNumber").ValueKind);

        var invoice = await member.Browser.GetFromJsonAsync<JsonElement>($"/api/sales/invoices/{ownInvoice}", Ct);
        Assert.Equal(JsonValueKind.Null, invoice.GetProperty("orderNumber").ValueKind);
        var listedInvoices = (await member.Browser.GetFromJsonAsync<JsonElement>("/api/sales/invoices", Ct)).EnumerateArray().ToList();
        Assert.Equal(JsonValueKind.Null, listedInvoices.Single(row => Id(row) == ownInvoice).GetProperty("orderNumber").ValueKind);

        // Both documents in the member's own shop: each shows the other's number, in the document and in the list.
        var both = await member.Browser.GetFromJsonAsync<JsonElement>($"/api/sales/orders/{bothOrder}", Ct);
        var bothMade = await member.Browser.GetFromJsonAsync<JsonElement>($"/api/sales/invoices/{bothInvoice}", Ct);
        var invoiceNumber = bothMade.GetProperty("number").GetString();
        Assert.NotNull(invoiceNumber);
        Assert.Equal(invoiceNumber, both.GetProperty("invoiceNumber").GetString());
        Assert.Equal(Number(both), bothMade.GetProperty("orderNumber").GetString());
        Assert.Equal(
            invoiceNumber,
            (await member.Browser.GetFromJsonAsync<JsonElement>("/api/sales/orders", Ct)).EnumerateArray()
                .Single(row => Id(row) == bothOrder).GetProperty("invoiceNumber").GetString());
        Assert.Equal(
            Number(both),
            listedInvoices.Single(row => Id(row) == bothInvoice).GetProperty("orderNumber").GetString());
    }

    // The next three put a company where the upgrade leaves it: its orders are numbered and the year has no counter.
    [Fact]
    public async Task The_first_new_order_continues_past_the_numbers_already_given()
    {
        await CreateAsync(Day);
        var moved = await CreateAsync(Day);
        var response = await _company.PutJsonAsync(
            $"/api/sales/orders/{Id(moved)}",
            Body(_customer, _product, "2027-01-10", version: moved.GetProperty("version").GetInt32()));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        await RemoveCountersAsync();

        // The order that moved to 2027 still holds 2026's second number, and 2027 has given none.
        Assert.Equal("SF/2026/0003", Number(await CreateAsync(Day)));
        Assert.Equal("SF/2027/0001", Number(await CreateAsync("2027-02-01")));
    }

    [Fact]
    public async Task The_number_of_a_deleted_order_is_not_given_again()
    {
        await CreateAsync(Day);
        var last = await CreateAsync(Day);
        await RemoveCountersAsync();

        Assert.Equal(HttpStatusCode.NoContent, (await DeleteAsync(Id(last))).StatusCode);

        Assert.Equal("SF/2026/0003", Number(await CreateAsync(Day)));
    }

    [Fact]
    public async Task The_first_orders_saved_together_after_an_upgrade_share_no_number()
    {
        await CreateAsync(Day);
        await CreateAsync(Day);
        await RemoveCountersAsync();

        var created = await Task.WhenAll(Enumerable.Range(0, 6).Select(_ => CreateAsync(Day)));

        Assert.Equal(
            Enumerable.Range(3, 6).Select(n => string.Create(CultureInfo.InvariantCulture, $"SF/2026/{n:D4}")),
            created.Select(order => Number(order)!).Order(StringComparer.Ordinal));
    }

    private static object Body(Guid customer, Guid product, string orderDate, Guid? warehouse = null, int? version = null) =>
        new
        {
            customerId = customer,
            orderDate,
            warehouseId = warehouse,
            version,
            lines = new[] { new { productId = product, quantity = "1", unitPrice = "10.00", discountPercent = "0" } },
        };

    private static Guid Id(JsonElement document) => document.GetProperty("id").GetGuid();

    private static string? Number(JsonElement order) => order.GetProperty("number").GetString();

    private static async Task<JsonElement> ReadAsync(HttpResponseMessage response, HttpStatusCode expected)
    {
        var body = await response.Content.ReadAsStringAsync(Ct);
        Assert.True(response.StatusCode == expected, $"{(int)response.StatusCode}: {body}");
        return JsonSerializer.Deserialize<JsonElement>(body);
    }

    private async Task<JsonElement> CreateAsync(string orderDate, Guid? warehouse = null) =>
        await ReadAsync(
            await _company.PostJsonAsync("/api/sales/orders", Body(_customer, _product, orderDate, warehouse)),
            HttpStatusCode.Created);

    private async Task<(Guid Order, Guid Invoice)> InvoicedAsync(Guid orderWarehouse, Guid invoiceWarehouse)
    {
        var order = Id(await CreateAsync(_company.Today, orderWarehouse));
        var invoice = Id(await ReadAsync(
            await _company.PostJsonAsync(
                $"/api/sales/orders/{order}/invoice",
                new { issueDate = _company.Today, warehouseId = invoiceWarehouse }),
            HttpStatusCode.Created));
        await _company.PostAndReadAsync(invoice);
        return (order, invoice);
    }

    private Task<JsonElement> GetAsync(string path) => _company.Client.GetFromJsonAsync<JsonElement>(path, Ct);

    private Task<JsonElement> OrderAsync(Guid id) => GetAsync($"/api/sales/orders/{id}");

    private Task<string> TextAsync(string path) => _company.Client.GetStringAsync(path, Ct);

    private async Task<List<Guid>> IdsAsync(string path) => [.. (await GetAsync(path)).EnumerateArray().Select(Id)];

    private async Task<HttpResponseMessage> DeleteAsync(Guid id)
    {
        using var request = new HttpRequestMessage(HttpMethod.Delete, $"/api/sales/orders/{id}");
        request.Headers.Add("X-XSRF-TOKEN", await BffHarness.XsrfTokenAsync(_company.Client));
        return await _company.Client.SendAsync(request, Ct);
    }

    private async Task RemoveCountersAsync()
    {
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(_company.Handler.OwnerConnectionString, Ct);
        await using var command = new NpgsqlCommand("DELETE FROM numbering.number_series WHERE tenant_id = @tenant AND code = 'SF'", owner);
        command.Parameters.AddWithValue("tenant", _company.Tenant.Value);
        Assert.NotEqual(0, await command.ExecuteNonQueryAsync(Ct));
    }
}
