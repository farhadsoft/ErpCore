using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ErpCore.IntegrationTests.Auth;
using ErpCore.Modules.Inventory.Contracts;
using ErpCore.Modules.Sales.Contracts;

namespace ErpCore.IntegrationTests.Sales;

/// <summary>
/// A draft order reserves its goods in its warehouse, and so does the draft invoice made from it, until that
/// invoice is posted or either is marked for deletion. Today's stock report shows reserved and free next to the balance; a past date
/// shows neither. The reservation is advice: posting is still decided by the balance alone.
/// </summary>
public sealed class ReservationTests(PostgresFixture postgres) : IAsyncLifetime, IClassFixture<PostgresFixture>
{
    private SalesHarness _sales = null!;

    private Guid _warehouse;

    private Guid _customer;

    private Guid _product;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _sales = new SalesHarness(postgres, "sales-reserve");
        await _sales.InitializeAsync();
        _warehouse = await _sales.CreateWarehouseAsync();
        _customer = await _sales.CreateCustomerAsync();
        _product = await _sales.CreateProductAsync();
        await _sales.TrackedAsync(() => _sales.ReceiveAsync(_warehouse, _product, 20m, 10.00m));
    }

    public async ValueTask DisposeAsync() => await _sales.DisposeAsync();

    [Fact]
    public async Task An_order_reserves_until_the_invoice_made_from_it_is_posted()
    {
        var order = await OrderAsync(_product, 5m, _warehouse);
        Assert.Equal(5m, await ReservedAsync(_product));
        Assert.Equal(15m, await FreeAsync(_product));

        var invoice = await InvoiceAsync(order);
        Assert.Equal(_warehouse, (await ReadAsync($"/api/sales/invoices/{invoice}")).GetProperty("warehouseId").GetGuid());
        Assert.Equal(5m, await ReservedAsync(_product));

        await _sales.TrackedAsync(async () => Assert.Equal(HttpStatusCode.OK, (await _sales.PostAsync(invoice)).StatusCode));
        Assert.Equal(0m, await ReservedAsync(_product));
        Assert.Equal(15m, await _sales.StockAsync(_warehouse, _product));
        Assert.Equal(15m, await FreeAsync(_product));
    }

    [Fact]
    public async Task A_marked_order_releases_the_reservation_and_a_marked_draft_invoice_gives_it_back_to_the_order()
    {
        var marked = await OrderAsync(_product, 4m, _warehouse);
        Assert.Equal(4m, await ReservedAsync(_product));
        await OkAsync($"/api/sales/orders/{marked}/mark-for-deletion");
        Assert.Equal(0m, await ReservedAsync(_product));

        var invoiced = await OrderAsync(_product, 3m, _warehouse);
        var invoice = await InvoiceAsync(invoiced);
        Assert.Equal(3m, await ReservedAsync(_product));

        // The marked invoice gives its goods back to the order, which is open again and reserves them until it is marked too.
        await OkAsync($"/api/sales/invoices/{invoice}/mark-for-deletion");
        Assert.Equal(3m, await ReservedAsync(_product));
        await OkAsync($"/api/sales/orders/{invoiced}/mark-for-deletion");
        Assert.Equal(0m, await ReservedAsync(_product));
    }

    [Fact]
    public async Task A_service_line_never_reserves()
    {
        var service = await _sales.CreateProductAsync("S-1", "service");
        await OrderAsync(service, 7m, _warehouse);
        var report = await ReadAsync($"/api/reporting/stock?asOf={_sales.Today}");
        Assert.DoesNotContain(report.GetProperty("rows").EnumerateArray(), row => row.GetProperty("productId").GetGuid() == service);
        Assert.Equal(0m, SalesHarness.Amount(report.GetProperty("totalReserved")));
    }

    [Fact]
    public async Task A_past_date_has_no_reserved_or_free()
    {
        await OrderAsync(_product, 5m, _warehouse);
        var report = await ReadAsync($"/api/reporting/stock?asOf={_sales.TodayPlus(-1)}");
        Assert.Equal(JsonValueKind.Null, report.GetProperty("totalReserved").ValueKind);
        Assert.Equal(JsonValueKind.Null, report.GetProperty("totalFree").ValueKind);
        Assert.All(report.GetProperty("rows").EnumerateArray(), row => Assert.Equal(JsonValueKind.Null, row.GetProperty("reserved").ValueKind));
    }

    [Fact]
    public async Task At_2330_utc_the_reservation_shows_on_the_companys_date_and_not_on_the_utc_date()
    {
        // The next 23:30 UTC, when it is already tomorrow in Warsaw. Not a past instant: the cookie jar reads the real clock.
        var real = DateTimeOffset.UtcNow;
        var instant = new DateTimeOffset(real.UtcDateTime.Date, TimeSpan.Zero).AddHours(23.5);
        if (instant < real)
        {
            instant = instant.AddDays(1);
        }

        await using var host = new BffHarness(postgres, now: instant);
        await host.InitializeAsync();
        await using var night = SalesHarness.OnHost(host, "sales-reserve-night");
        await night.InitializeAsync();
        var utcDate = instant.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        Assert.Equal(instant.AddDays(1).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), night.Today);

        var customer = await night.CreateCustomerAsync();
        var product = await night.CreateProductAsync();
        var order = await night.PostJsonAsync(
            "/api/sales/orders",
            new
            {
                customerId = customer,
                orderDate = night.Today,
                lines = new[] { new { productId = product, quantity = "2", unitPrice = "100.00", discountPercent = "0" } },
            });
        Assert.Equal(HttpStatusCode.Created, order.StatusCode);

        var today = await night.Client.GetFromJsonAsync<JsonElement>($"/api/reporting/stock?asOf={night.Today}", Ct);
        Assert.Equal(2m, SalesHarness.Amount(today.GetProperty("totalReserved")));
        var past = await night.Client.GetFromJsonAsync<JsonElement>($"/api/reporting/stock?asOf={utcDate}", Ct);
        Assert.Equal(JsonValueKind.Null, past.GetProperty("totalReserved").ValueKind);
    }

    [Fact]
    public async Task An_order_without_a_warehouse_reserves_on_the_no_warehouse_line()
    {
        await OrderAsync(_product, 2m, warehouse: null);
        var report = await ReadAsync($"/api/reporting/stock?asOf={_sales.Today}&groupBy=warehouse");
        var none = Assert.Single(
            report.GetProperty("groups").EnumerateArray(),
            group => group.GetProperty("id").ValueKind == JsonValueKind.Null);
        Assert.Equal("No warehouse", none.GetProperty("name").GetString());
        Assert.Equal(2m, SalesHarness.Amount(none.GetProperty("reserved")));
        Assert.Equal(-2m, SalesHarness.Amount(none.GetProperty("free")));
        Assert.Equal(2m, SalesHarness.Amount(report.GetProperty("totalReserved")));
    }

    [Fact]
    public async Task An_unknown_warehouse_on_an_order_is_refused()
    {
        var response = await _sales.PostJsonAsync("/api/sales/orders", OrderBody(_product, 1m, Guid.NewGuid()));
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("sales.warehouse_invalid", await SalesHarness.CodeOf(response));
    }

    [Fact]
    public async Task Availability_flags_a_line_short_of_free_stock_yet_posting_still_succeeds_and_another_company_sees_nothing()
    {
        await OrderAsync(_product, 18m, _warehouse);
        var mine = await OrderAsync(_product, 3m, _warehouse);
        var invoice = await InvoiceAsync(mine);

        var availability = await ReadAsync($"/api/sales/invoices/{invoice}/availability");
        Assert.True(availability.GetProperty("short").GetBoolean());
        var line = Assert.Single(availability.GetProperty("lines").EnumerateArray());
        Assert.Equal(3m, SalesHarness.Amount(line.GetProperty("requested")));
        Assert.Equal(20m, SalesHarness.Amount(line.GetProperty("onHand")));
        Assert.Equal(18m, SalesHarness.Amount(line.GetProperty("reservedByOthers")));
        Assert.Equal(2m, SalesHarness.Amount(line.GetProperty("free")));
        Assert.True(line.GetProperty("short").GetBoolean());

        await using var other = new SalesHarness(postgres, "sales-reserve-other");
        await other.InitializeAsync();
        Assert.Equal(HttpStatusCode.NotFound, (await other.Client.GetAsync($"/api/sales/invoices/{invoice}/availability", Ct)).StatusCode);
        var theirs = await other.Client.GetFromJsonAsync<JsonElement>($"/api/reporting/stock?asOf={other.Today}", Ct);
        Assert.Empty(theirs.GetProperty("rows").EnumerateArray());
        Assert.Equal(0m, SalesHarness.Amount(theirs.GetProperty("totalReserved")));

        await _sales.TrackedAsync(async () => Assert.Equal(HttpStatusCode.OK, (await _sales.PostAsync(invoice)).StatusCode));
        Assert.Equal(17m, await _sales.StockAsync(_warehouse, _product));
    }

    [Fact]
    public async Task Availability_needs_inventory_read_as_well_as_sales_read()
    {
        var invoice = await InvoiceAsync(await OrderAsync(_product, 3m, _warehouse));
        var path = $"/api/sales/invoices/{invoice}/availability";

        // The answer shows stock on hand, which is inventory's to show: sales.read alone reads the invoice, not its stock.
        var salesOnly = await MemberAsync(SalesPermissions.Read);
        Assert.Equal(HttpStatusCode.OK, (await salesOnly.GetAsync($"/api/sales/invoices/{invoice}", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await salesOnly.GetAsync(path, Ct)).StatusCode);

        var both = await MemberAsync(SalesPermissions.Read, InventoryPermissions.Read);
        Assert.Equal(HttpStatusCode.OK, (await both.GetAsync(path, Ct)).StatusCode);
    }

    [Fact]
    public async Task The_invoice_takes_the_order_warehouse_unless_the_caller_names_another()
    {
        var branch = await _sales.CreateWarehouseAsync("BRANCH");
        var order = await OrderAsync(_product, 1m, _warehouse);
        var response = await _sales.PostJsonAsync($"/api/sales/orders/{order}/invoice", new { issueDate = _sales.Today, warehouseId = branch });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var invoice = (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();
        Assert.Equal(branch, (await ReadAsync($"/api/sales/invoices/{invoice}")).GetProperty("warehouseId").GetGuid());
    }

    /// <summary>A member whose only role, made for the test, holds exactly <paramref name="permissions"/>.</summary>
    private async Task<HttpClient> MemberAsync(params string[] permissions)
    {
        var role = $"r-{Guid.NewGuid():N}";
        await using (var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct))
        {
            await TestDatabase.ExecuteAsync(
                owner,
                $"INSERT INTO identity.tenant_roles (id, tenant_id, name) VALUES (gen_random_uuid(), '{_sales.Tenant.Value}', '{role}')",
                Ct);
            foreach (var permission in permissions)
            {
                await TestDatabase.ExecuteAsync(
                    owner,
                    $"INSERT INTO identity.tenant_role_permissions (role_id, permission, tenant_id) SELECT id, '{permission}', tenant_id FROM identity.tenant_roles WHERE name = '{role}'",
                    Ct);
            }
        }

        var email = $"reserve-{Guid.NewGuid():N}@example.com";
        Assert.Equal(HttpStatusCode.Created, (await _sales.Handler.InviteAsync(email, [role])).StatusCode);
        await _sales.Handler.AcceptInvitationAsync(email);
        var browser = _sales.Handler.NewBrowser();
        await BffHarness.LoginAsync(browser, email);
        return browser;
    }

    private object OrderBody(Guid product, decimal quantity, Guid? warehouse) => new
    {
        customerId = _customer,
        orderDate = _sales.Today,
        warehouseId = warehouse,
        lines = new[]
        {
            new Dictionary<string, object?>
            {
                ["productId"] = product,
                ["quantity"] = SalesHarness.Text(quantity),
                ["unitPrice"] = "100.00",
                ["discountPercent"] = "0",
            },
        },
    };

    private async Task<Guid> OrderAsync(Guid product, decimal quantity, Guid? warehouse)
    {
        var response = await _sales.PostJsonAsync("/api/sales/orders", OrderBody(product, quantity, warehouse));
        Assert.True(response.StatusCode == HttpStatusCode.Created, $"the order was refused: {await response.Content.ReadAsStringAsync(Ct)}");
        return (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();
    }

    private async Task<Guid> InvoiceAsync(Guid order)
    {
        var response = await _sales.PostJsonAsync($"/api/sales/orders/{order}/invoice", new { issueDate = _sales.Today });
        Assert.True(response.StatusCode == HttpStatusCode.Created, $"the invoice was refused: {await response.Content.ReadAsStringAsync(Ct)}");
        return (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();
    }

    private async Task<decimal> ReservedAsync(Guid product) => SalesHarness.Amount((await RowAsync(product)).GetProperty("reserved"));

    private async Task<decimal> FreeAsync(Guid product) => SalesHarness.Amount((await RowAsync(product)).GetProperty("free"));

    private async Task<JsonElement> RowAsync(Guid product)
    {
        var report = await ReadAsync($"/api/reporting/stock?asOf={_sales.Today}");
        return Assert.Single(report.GetProperty("rows").EnumerateArray(), row => row.GetProperty("productId").GetGuid() == product);
    }

    private async Task<JsonElement> ReadAsync(string path)
    {
        var response = await _sales.Client.GetAsync(path, Ct);
        Assert.True(response.IsSuccessStatusCode, $"{path} answered {(int) response.StatusCode}: {await response.Content.ReadAsStringAsync(Ct)}");
        return await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
    }

    private async Task OkAsync(string path)
    {
        var response = await _sales.PostJsonAsync(path, new { });
        Assert.True(response.StatusCode == HttpStatusCode.OK, $"{path} answered {(int) response.StatusCode}: {await response.Content.ReadAsStringAsync(Ct)}");
    }
}
