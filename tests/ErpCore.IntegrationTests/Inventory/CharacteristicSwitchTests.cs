using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using ErpCore.IntegrationTests.Auth;
using ErpCore.IntegrationTests.Sales;
using ErpCore.Modules.Catalog.Contracts;

namespace ErpCore.IntegrationTests.Inventory;

/// <summary>
/// The company switch for series and the product's mark (plan 58, part B): switched on and set through their routes, and kept while
/// stock or an unfinished order still names a series.
/// </summary>
public sealed class CharacteristicSwitchTests(PostgresFixture postgres, SharedHost host)
    : IAsyncLifetime, IClassFixture<SharedHost>, IClassFixture<PostgresFixture>
{
    private const string Settings = "/api/inventory/settings";

    private const string Receipts = "/api/inventory/receipts";

    private const string Issues = "/api/inventory/issues";

    private const string Invoices = "/api/sales/invoices";

    private const string Orders = "/api/sales/orders";

    private SalesHarness _company = null!;

    private Guid _warehouse;

    private Guid _customer;

    private Guid _product;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private Guid Tenant => _company.Tenant.Value;

    public async ValueTask InitializeAsync()
    {
        _company = SalesHarness.OnHost(await host.EnsureStartedAsync(postgres), "series-switch");
        await _company.InitializeAsync();
        _warehouse = await _company.CreateWarehouseAsync();
        _customer = await _company.CreateCustomerAsync();
        _product = await _company.CreateProductAsync();
    }

    public async ValueTask DisposeAsync() => await _company.DisposeAsync();

    [Fact]
    public async Task A_company_switches_series_on_marks_a_product_and_receives_it_by_series()
    {
        var early = await RefusedAsync(await MarkAsync(_product, true), "inventory.characteristics_off");
        Assert.False(early.TryGetProperty("errors", out _));
        Assert.Equal((false, false), await TrackingAsync(_product));

        var on = await JsonAsync(await SwitchAsync(true), HttpStatusCode.OK);
        Assert.True(on.GetProperty("useCharacteristics").GetBoolean());

        // The screen for negative stock sends only its own flag: the switch stays as it is.
        var negative = await JsonAsync(
            await _company.PutJsonAsync(Settings, new { allowNegativeStock = true }), HttpStatusCode.OK);
        Assert.True(negative.GetProperty("useCharacteristics").GetBoolean());
        var read = await ReadAsync(Settings);
        Assert.True(read.GetProperty("allowNegativeStock").GetBoolean());
        Assert.True(read.GetProperty("useCharacteristics").GetBoolean());

        var version = await VersionAsync(_product);
        await JsonAsync(await MarkAsync(_product, true), HttpStatusCode.OK);
        await JsonAsync(await MarkAsync(_product, true), HttpStatusCode.OK);
        Assert.Equal((true, true), await TrackingAsync(_product));
        Assert.Equal(version + 1, await VersionAsync(_product));

        var silver = await ValueAsync(_product, "Ag");
        await ReceiveAsync(_product, "2", silver);
        await RefusedAsync(
            await _company.PostJsonAsync(Receipts, Stock(_product, "1", null, "4")), "inventory.characteristic_required", HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task A_service_takes_no_mark_and_the_mark_needs_its_flag()
    {
        await JsonAsync(await SwitchAsync(true), HttpStatusCode.OK);
        var service = await _company.CreateProductAsync("S-1", "service");

        await RefusedAsync(await MarkAsync(service, true), "catalog.kind_tracks_characteristic", HttpStatusCode.UnprocessableEntity);
        await RefusedAsync(
            await _company.PutJsonAsync(Tracking(_product), new { }), "catalog.characteristic_invalid", HttpStatusCode.BadRequest);

        Assert.Equal((false, true), await TrackingAsync(service));
        Assert.Equal((false, true), await TrackingAsync(_product));
    }

    [Fact]
    public async Task Stock_in_a_series_keeps_the_switch_and_the_mark()
    {
        var second = await _company.CreateProductAsync("P-2");
        await JsonAsync(await SwitchAsync(true), HttpStatusCode.OK);
        await JsonAsync(await MarkAsync(_product, true), HttpStatusCode.OK);
        await JsonAsync(await MarkAsync(second, true), HttpStatusCode.OK);
        var silver = await ValueAsync(_product, "Ag");
        var black = await ValueAsync(_product, "Qara");
        await ValueAsync(_product, "Never received");
        var red = await ValueAsync(second, "Qirmizi");
        await ReceiveAsync(_product, "1", silver);
        await ReceiveAsync(_product, "1", black);
        await ReceiveAsync(second, "1", red);

        // Refused as a whole: the other flag of the same call is not saved either.
        var refused = await RefusedAsync(
            await _company.PutJsonAsync(Settings, new { allowNegativeStock = true, useCharacteristics = false }),
            "inventory.characteristics_in_stock");
        Assert.Equal(2, refused.GetProperty("products").GetInt32());
        var kept = await ReadAsync(Settings);
        Assert.False(kept.GetProperty("allowNegativeStock").GetBoolean());
        Assert.True(kept.GetProperty("useCharacteristics").GetBoolean());
        var marked = await RefusedAsync(await MarkAsync(_product, false), "catalog.tracking_in_stock");
        Assert.Equal(["Ag", "Qara"], Texts(marked, "values"));

        await IssueAsync(_product, "1", silver);
        await IssueAsync(_product, "1", black);
        await JsonAsync(await MarkAsync(_product, false), HttpStatusCode.OK);
        Assert.Equal((false, true), await TrackingAsync(_product));
        var one = await RefusedAsync(await SwitchAsync(false), "inventory.characteristics_in_stock");
        Assert.Equal(1, one.GetProperty("products").GetInt32());

        await IssueAsync(second, "1", red);
        await JsonAsync(await SwitchAsync(false), HttpStatusCode.OK);
        Assert.Equal((true, false), await TrackingAsync(second));
    }

    [Fact]
    public async Task Goods_on_the_way_under_a_series_keep_the_switch_and_the_mark()
    {
        var target = await _company.CreateWarehouseAsync("SECOND");
        await JsonAsync(await SwitchAsync(true), HttpStatusCode.OK);
        await JsonAsync(await MarkAsync(_product, true), HttpStatusCode.OK);
        var silver = await ValueAsync(_product, "Ag");
        await ReceiveAsync(_product, "1", silver);
        await OwnerExecuteAsync($"UPDATE inventory.settings SET require_transfer_receipt = true WHERE tenant_id = '{Tenant}'");
        await JsonAsync(
            await _company.PostJsonAsync(
                "/api/inventory/transfers",
                new
                {
                    warehouseId = _warehouse,
                    targetWarehouseId = target,
                    lines = new[] { new { productId = _product, quantity = "1", characteristicId = silver } },
                }),
            HttpStatusCode.Created);

        var refused = await RefusedAsync(await SwitchAsync(false), "inventory.characteristics_in_stock");
        Assert.Equal(1, refused.GetProperty("products").GetInt32());
        await RefusedAsync(await MarkAsync(_product, false), "catalog.tracking_in_stock");
    }

    [Fact]
    public async Task Switching_off_and_unmarking_wait_for_a_posting_and_a_posting_waits_for_them()
    {
        await JsonAsync(await SwitchAsync(true), HttpStatusCode.OK);
        await JsonAsync(await MarkAsync(_product, true), HttpStatusCode.OK);
        var values = $"/api/catalog/products/{_product}/characteristics";
        var idle = await JsonAsync(await _company.PostJsonAsync(values, new { value = "Ag" }), HttpStatusCode.Created);
        var key = CharacteristicLock.Key(_company.Tenant);

        // What a posting holds, then what the switch and the mark hold. Each write must be found waiting on it.
        var shared = $"SELECT pg_advisory_xact_lock_shared(hashtext('{key}'))";
        await JsonAsync((await BehindAsync(shared, () => MarkAsync(_product, false)))[0], HttpStatusCode.OK);
        await JsonAsync((await BehindAsync(shared, () => SwitchAsync(false)))[0], HttpStatusCode.OK);
        await JsonAsync(
            (await BehindAsync(
                $"SELECT pg_advisory_xact_lock(hashtext('{key}'))",
                () => _company.PostJsonAsync(
                    Receipts,
                    new { warehouseId = _warehouse, lines = new[] { new { productId = _product, quantity = "1", unitCost = "5" } } })))[0],
            HttpStatusCode.Created);

        // A deactivation asks whether the value is held, so it waits for the postings too.
        var change = new { value = "Ag", isActive = false, version = idle.GetProperty("version").GetInt32() };
        await JsonAsync(
            (await BehindAsync(shared, () => _company.PutJsonAsync($"{values}/{idle.GetProperty("id").GetGuid()}", change)))[0],
            HttpStatusCode.OK);
    }

    [Theory]
    [InlineData("UPDATE inventory.settings SET use_characteristics = false WHERE tenant_id = '{tenant}'")]
    [InlineData("UPDATE catalog.products SET has_characteristics = false WHERE tenant_id = '{tenant}'")]
    [InlineData("UPDATE catalog.product_characteristics SET is_active = false WHERE tenant_id = '{tenant}'")]
    public async Task A_file_load_that_a_change_of_series_overtakes_writes_nothing(string change)
    {
        // A file of opening stock is taken from a company in Azerbaijan or Ukraine only.
        await _company.DisposeAsync();
        _company = SalesHarness.OnHost(await host.EnsureStartedAsync(postgres), "series-load", "AZ", "AZN", taxId: null);
        await _company.InitializeAsync();
        _warehouse = await _company.CreateWarehouseAsync();
        _product = await _company.CreateProductAsync(vatRate: "18");

        await JsonAsync(await SwitchAsync(true), HttpStatusCode.OK);
        await JsonAsync(await MarkAsync(_product, true), HttpStatusCode.OK);
        await ValueAsync(_product, "Ag");

        // The load has read the file when it asks for the lock; the change is committed before it gets it.
        var held = $"SELECT pg_advisory_xact_lock(hashtext('{CharacteristicLock.Key(_company.Tenant)}')); "
            + change.Replace("{tenant}", Tenant.ToString(), StringComparison.Ordinal);
        var stopped = (await BehindAsync(held, () => LoadAsync("warehouse,code,characteristic,quantity,unitCost\nMAIN,P-1,Ag,1,4\n")))[0];

        await RefusedAsync(stopped, "metadata.import_stopped", HttpStatusCode.InternalServerError);
        Assert.Equal(0m, await _company.StockAsync(_warehouse, _product));
    }

    [Fact]
    public async Task A_member_without_sales_access_is_not_told_which_orders_keep_the_mark()
    {
        await JsonAsync(await SwitchAsync(true), HttpStatusCode.OK);
        await JsonAsync(await MarkAsync(_product, true), HttpStatusCode.OK);
        var silver = await ValueAsync(_product, "Ag");
        var first = await OrderAsync(Line(_product, "1", silver));
        var second = await OrderAsync(Line(_product, "1", silver));
        var member = (await LocationScopeSetup.MemberAsync(_company.Handler, _company.Client, "Warehouse")).Browser;

        var refused = await RefusedAsync(
            await BffHarness.PutJsonAsync(member, Tracking(_product), new { isTracked = false }), "catalog.tracking_on_orders");

        Assert.False(refused.TryGetProperty("orders", out _));
        Assert.Equal(2, refused.GetProperty("orderCount").GetInt32());
        Assert.Contains(": 2.", refused.GetProperty("title").GetString(), StringComparison.Ordinal);
        Assert.DoesNotContain(first.GetProperty("number").GetString()!, refused.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain(second.GetProperty("number").GetString()!, refused.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_part_invoiced_order_whose_series_lines_are_all_on_invoices_holds_nothing_back()
    {
        await JsonAsync(await SwitchAsync(true), HttpStatusCode.OK);
        await JsonAsync(await MarkAsync(_product, true), HttpStatusCode.OK);
        var plain = await _company.CreateProductAsync("P-2");
        var silver = await ValueAsync(_product, "Ag");
        var order = await OrderAsync(Line(_product, "1", silver), Line(plain, "1", null));
        var named = order.GetProperty("lines")[0].GetProperty("id").GetGuid();

        await ReceiveAsync(_product, "1", silver);
        await JsonAsync(
            await _company.PostJsonAsync(
                $"{Orders}/{order.GetProperty("id").GetGuid()}/invoice",
                new { issueDate = _company.Today, lines = new[] { new { orderLineId = named, quantity = "1" } } }),
            HttpStatusCode.Created);
        await IssueAsync(_product, "1", silver);

        // The order is still open for its other line, which names no series.
        var after = await ReadAsync($"{Orders}/{order.GetProperty("id").GetGuid()}");
        Assert.Equal("draft", after.GetProperty("status").GetString(), ignoreCase: true);
        await JsonAsync(await MarkAsync(_product, false), HttpStatusCode.OK);
        await JsonAsync(await SwitchAsync(false), HttpStatusCode.OK);
    }

    [Fact]
    public async Task An_unfinished_order_that_names_a_series_keeps_the_switch_and_the_mark()
    {
        await JsonAsync(await SwitchAsync(true), HttpStatusCode.OK);
        await JsonAsync(await MarkAsync(_product, true), HttpStatusCode.OK);
        var other = await _company.CreateProductAsync("P-2");
        await JsonAsync(await MarkAsync(other, true), HttpStatusCode.OK);
        var silver = await ValueAsync(_product, "Ag");

        // No stock in any series: only the order names one.
        var order = await OrderAsync(Line(_product, "2", silver));
        var line = order.GetProperty("lines")[0].GetProperty("id").GetGuid();
        var orderId = order.GetProperty("id").GetGuid();
        var number = order.GetProperty("number").GetString()!;

        var switchedOff = await RefusedAsync(await SwitchAsync(false), "inventory.characteristics_on_orders");
        Assert.Equal([number], Texts(switchedOff, "orders"));
        var unmarked = await RefusedAsync(await MarkAsync(_product, false), "catalog.tracking_on_orders");
        Assert.Equal([number], Texts(unmarked, "orders"));

        // Another product's mark is not the order's business.
        await JsonAsync(await MarkAsync(other, false), HttpStatusCode.OK);

        // An order marked for deletion can be changed once unmarked, so it holds nothing back.
        await SucceedsAsync(await _company.PostJsonAsync($"{Orders}/{orderId}/mark-for-deletion", new { }));
        await JsonAsync(await MarkAsync(_product, false), HttpStatusCode.OK);
        await JsonAsync(await MarkAsync(_product, true), HttpStatusCode.OK);
        await SucceedsAsync(await _company.PostJsonAsync($"{Orders}/{orderId}/unmark-for-deletion", new { }));

        // One of the two is on a draft invoice: the other is still open.
        await ReceiveAsync(_product, "1", silver);
        await JsonAsync(
            await _company.PostJsonAsync(
                $"{Orders}/{orderId}/invoice",
                new { issueDate = _company.Today, lines = new[] { new { orderLineId = line, quantity = "1" } } }),
            HttpStatusCode.Created);
        await IssueAsync(_product, "1", silver);
        await RefusedAsync(await SwitchAsync(false), "inventory.characteristics_on_orders");
        await RefusedAsync(await MarkAsync(_product, false), "catalog.tracking_on_orders");

        // Both are on drafts: nothing is open.
        await ReceiveAsync(_product, "1", silver);
        var draft = await JsonAsync(
            await _company.PostJsonAsync($"{Orders}/{orderId}/invoice", new { issueDate = _company.Today }),
            HttpStatusCode.Created);
        var draftId = draft.GetProperty("id").GetGuid();
        await IssueAsync(_product, "1", silver);
        await JsonAsync(await MarkAsync(_product, false), HttpStatusCode.OK);
        await JsonAsync(await SwitchAsync(false), HttpStatusCode.OK);

        // The draft still names the series, so it posts only once series are kept again.
        var post = await (await _company.PostAsync(draftId)).Content.ReadFromJsonAsync<JsonElement>(Ct);
        Assert.Equal("inventory.characteristics_off", post.GetProperty("code").GetString());
        await JsonAsync(await SwitchAsync(true), HttpStatusCode.OK);
        await JsonAsync(await MarkAsync(_product, true), HttpStatusCode.OK);
        await ReceiveAsync(_product, "1", silver);
        await _company.PostAndReadAsync(draftId);
    }

    [Fact]
    public async Task A_stock_refusal_at_posting_names_the_invoice_line_after_a_service()
    {
        var service = await _company.CreateProductAsync("S-1", "service");
        var draft = await JsonAsync(
            await _company.PostJsonAsync(
                Invoices,
                new
                {
                    customerId = _customer,
                    issueDate = _company.Today,
                    warehouseId = _warehouse,
                    lines = new[]
                    {
                        new { productId = service, quantity = "1", unitPrice = "10", discountPercent = "0" },
                        new { productId = _product, quantity = "1", unitPrice = "10", discountPercent = "0" },
                    },
                }),
            HttpStatusCode.Created);

        // Saved before the mark: the goods line names no series, and it is the second line of the invoice.
        await JsonAsync(await SwitchAsync(true), HttpStatusCode.OK);
        await JsonAsync(await MarkAsync(_product, true), HttpStatusCode.OK);
        var refused = await RefusedAsync(
            await _company.PostAsync(draft.GetProperty("id").GetGuid()),
            "inventory.characteristic_required",
            HttpStatusCode.BadRequest);

        Assert.Equal("/lines/1/characteristicId", Assert.Single(refused.GetProperty("errors").EnumerateObject()).Name);
    }

    private static object Line(Guid product, string quantity, Guid? series) =>
        new { productId = product, quantity, unitPrice = "10", discountPercent = "0", characteristicId = series };

    private async Task<JsonElement> OrderAsync(params object[] lines) =>
        await JsonAsync(
            await _company.PostJsonAsync(
                Orders,
                new { customerId = _customer, orderDate = _company.Today, warehouseId = _warehouse, lines }),
            HttpStatusCode.Created);

    private async Task<HttpResponseMessage> LoadAsync(string csv)
    {
        using var request = new HttpRequestMessage(
            HttpMethod.Post, $"/api/inventory/opening-stock/import/apply?asOf={_company.TodayPlus(0)}")
        {
            Content = new StringContent(csv, Encoding.UTF8, "text/csv"),
        };
        request.Headers.Add("X-XSRF-TOKEN", await BffHarness.XsrfTokenAsync(_company.Client));
        return await _company.Client.SendAsync(request, Ct);
    }

    private static string Tracking(Guid product) => $"/api/catalog/products/{product}/characteristic-tracking";

    private Task<HttpResponseMessage> MarkAsync(Guid product, bool isTracked) =>
        _company.PutJsonAsync(Tracking(product), new { isTracked });

    private Task<HttpResponseMessage> SwitchAsync(bool useCharacteristics) =>
        _company.PutJsonAsync(Settings, new { allowNegativeStock = false, useCharacteristics });

    private async Task<(bool Tracked, bool SwitchedOn)> TrackingAsync(Guid product)
    {
        var read = await ReadAsync(Tracking(product));
        return (read.GetProperty("isTracked").GetBoolean(), read.GetProperty("isSwitchedOn").GetBoolean());
    }

    private async Task<int> VersionAsync(Guid product) =>
        (await ReadAsync($"/api/metadata/records/product/{product}")).GetProperty("version").GetInt32();

    private async Task<Guid> ValueAsync(Guid product, string value)
    {
        var created = await _company.PostJsonAsync($"/api/catalog/products/{product}/characteristics", new { value });
        return (await JsonAsync(created, HttpStatusCode.Created)).GetProperty("id").GetGuid();
    }

    private object Stock(Guid product, string quantity, Guid? value, string? unitCost = null) =>
        new { warehouseId = _warehouse, lines = new[] { new { productId = product, quantity, unitCost, characteristicId = value } } };

    private Task<HttpResponseMessage[]> BehindAsync(string lockStatement, Func<Task<HttpResponseMessage>> write) =>
        TableLockRace.RunBehindAsync(postgres.MigrationsConnectionString, lockStatement, Ct, write);

    private async Task ReceiveAsync(Guid product, string quantity, Guid value) =>
        await JsonAsync(await _company.PostJsonAsync(Receipts, Stock(product, quantity, value, "4")), HttpStatusCode.Created);

    private async Task IssueAsync(Guid product, string quantity, Guid value) =>
        await JsonAsync(await _company.PostJsonAsync(Issues, Stock(product, quantity, value)), HttpStatusCode.Created);

    private static string[] Texts(JsonElement problem, string name) =>
        [.. problem.GetProperty(name).EnumerateArray().Select(item => item.GetString()!)];

    private async Task<JsonElement> ReadAsync(string path) =>
        await JsonAsync(await _company.Client.GetAsync(path, Ct), HttpStatusCode.OK);

    private static async Task SucceedsAsync(HttpResponseMessage response) =>
        Assert.True(response.IsSuccessStatusCode, $"{(int)response.StatusCode} {await response.Content.ReadAsStringAsync(Ct)}");

    private static async Task<JsonElement> JsonAsync(HttpResponseMessage response, HttpStatusCode status)
    {
        var answer = await response.Content.ReadAsStringAsync(Ct);
        Assert.True(response.StatusCode == status, $"{response.RequestMessage!.RequestUri!.AbsolutePath}: {(int)response.StatusCode} {answer}");
        return JsonDocument.Parse(answer).RootElement.Clone();
    }

    private static async Task<JsonElement> RefusedAsync(
        HttpResponseMessage response,
        string code,
        HttpStatusCode status = HttpStatusCode.Conflict)
    {
        var problem = await JsonAsync(response, status);
        Assert.Equal(code, problem.GetProperty("code").GetString());
        return problem;
    }

    private async Task OwnerExecuteAsync(string sql)
    {
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        await TestDatabase.ExecuteAsync(owner, sql, Ct);
    }
}
