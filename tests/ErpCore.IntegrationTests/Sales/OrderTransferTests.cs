using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ErpCore.IntegrationTests.Auth;
using Npgsql;
using static ErpCore.IntegrationTests.Auth.LocationScopeSetup;

namespace ErpCore.IntegrationTests.Sales;

/// <summary>
/// Goods of a customer order sent to the order's shop (plan 60, H1a): what may be sent, who may send it, and that the order and its
/// transfer name each other. The switch for two-step transfers is not in the settings API, so the tests set it.
///
/// The host is shared by the class; every Fact opens its own company.
/// </summary>
public sealed class OrderTransferTests(PostgresFixture postgres, SharedHost host) : IAsyncLifetime, IClassFixture<SharedHost>, IClassFixture<PostgresFixture>
{
    private SalesHarness _company = null!;

    private Guid _depot;

    private Guid _shop;

    private Guid _customer;

    private Guid _product;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _company = SalesHarness.OnHost(await host.EnsureStartedAsync(postgres), "order-transfer");
        await _company.InitializeAsync();
        _depot = await _company.CreateWarehouseAsync("DEPOT");
        _shop = await _company.CreateWarehouseAsync("SHOP");
        _customer = await _company.CreateCustomerAsync();
        _product = await _company.CreateProductAsync();
        await StockAsync(_depot, 100m);
    }

    public async ValueTask DisposeAsync() => await _company.DisposeAsync();

    [Fact]
    public async Task A_depot_keeper_sends_to_a_shop_and_the_order_and_the_transfer_name_each_other()
    {
        var (order, _) = await OrderAsync(10m);
        var keeper = await MemberAsync(_company.Handler, _company.Client, "Warehouse");
        await RestrictAsync(_company.Handler, keeper.Email, _depot);
        var key = Guid.NewGuid().ToString();

        var sent = await SendAsync(keeper.Browser, order, _depot, 4m, key);

        var answer = await sent.Content.ReadAsStringAsync(Ct);
        Assert.True(sent.StatusCode == HttpStatusCode.Created, answer);
        var body = JsonDocument.Parse(answer).RootElement;
        Assert.Equal(["documentId", "number"], body.EnumerateObject().Select(field => field.Name));
        var document = body.GetProperty("documentId").GetGuid();
        Assert.Equal($"/api/inventory/documents/{document}", sent.Headers.Location?.ToString());

        var replay = await SendAsync(keeper.Browser, order, _depot, 4m, key);
        Assert.Equal("true", Assert.Single(replay.Headers.GetValues("Idempotent-Replay")));
        Assert.Equal(answer, await replay.Content.ReadAsStringAsync(Ct));

        // The switch is off, so the goods are in the shop at once, and were sent once.
        await AssertStockAsync(depot: 96m, shop: 4m);
        var shown = Assert.Single((await ReadAsync($"/api/sales/orders/{order}")).GetProperty("transfers").EnumerateArray());
        Assert.Equal(
            (document, body.GetProperty("number").GetString(), _company.Today),
            (shown.GetProperty("documentId").GetGuid(), shown.GetProperty("number").GetString(), shown.GetProperty("documentDate").GetString()));
        // Taken in at once: a refused mark for deletion does not name it (GH #1440).
        Assert.False(shown.GetProperty("onTheWay").GetBoolean());
        var listed = Assert.Single((await ReadAsync("/api/sales/orders")).EnumerateArray());
        Assert.Single(listed.GetProperty("transfers").EnumerateArray());
        var transfer = await ReadAsync($"/api/inventory/documents/{document}");
        Assert.Equal(order, transfer.GetProperty("salesOrder").GetProperty("id").GetGuid());
    }

    [Fact]
    public async Task The_cap_counts_what_the_shop_sold_and_what_is_on_the_way()
    {
        var (order, line) = await OrderAsync(10m);
        await StockAsync(_shop, 4m);
        await SellAsync(order, line, 4m);
        await SwitchAsync(on: true);

        await RefusedAsync(await SendAsync(order, 7m), HttpStatusCode.Conflict, "sales.order_quantity_exceeded");
        var first = await SentAsync(order, 5m);
        await RefusedAsync(await SendAsync(order, 2m), HttpStatusCode.Conflict, "sales.order_quantity_exceeded");

        // Once the five are in, they and the four sold count as the same goods: 10 - max(5, 4) is left, not 10 - 5 - 4.
        await TakeInAsync(first, "5");
        await RefusedAsync(await SendAsync(order, 6m), HttpStatusCode.Conflict, "sales.order_quantity_exceeded");
        await SentAsync(order, 5m);
        await RefusedAsync(await SendAsync(order, 1m), HttpStatusCode.Conflict, "sales.order_nothing_left");

        // Switched off again, a send moves at once and the cap still holds.
        await SwitchAsync(on: false);
        await RefusedAsync(await SendAsync(order, 1m), HttpStatusCode.Conflict, "sales.order_nothing_left");
    }

    [Fact]
    public async Task What_was_written_off_may_be_sent_again()
    {
        var (order, _) = await OrderAsync(10m);
        await SwitchAsync(on: true);
        var document = await SentAsync(order, 10m);
        await RefusedAsync(await SendAsync(order, 1m), HttpStatusCode.Conflict, "sales.order_nothing_left");

        await WriteOffAsync(document, 3m);

        await RefusedAsync(await SendAsync(order, 4m), HttpStatusCode.Conflict, "sales.order_quantity_exceeded");
        await SentAsync(order, 3m);
    }

    [Fact]
    public async Task Damaged_goods_count_as_on_the_way_until_the_sender_has_them_back()
    {
        var (order, _) = await OrderAsync(10m);
        await SwitchAsync(on: true);
        var document = await SentAsync(order, 10m);
        async Task<bool> OnTheWayAsync() =>
            (await ReadAsync($"/api/sales/orders/{order}")).GetProperty("transfers")[0].GetProperty("onTheWay").GetBoolean();
        Assert.True(await OnTheWayAsync());

        await ReceivingAsync(document, "receipts", new { lineNo = 1, good = "6", damagedBack = "4" });
        await RefusedAsync(await SendAsync(order, 1m), HttpStatusCode.Conflict, "sales.order_nothing_left");

        await ReceivingAsync(document, "return-confirmations", new { lineNo = 1, quantity = "4" });
        Assert.False(await OnTheWayAsync());
        await RefusedAsync(await SendAsync(order, 5m), HttpStatusCode.Conflict, "sales.order_quantity_exceeded");
        await SentAsync(order, 4m);
    }

    [Fact]
    public async Task A_send_that_fails_after_the_movements_leaves_nothing()
    {
        var (order, _) = await OrderAsync(10m);
        await using var owner = await OwnerAsync();
        var function = $"sales.refuse_link_{Guid.NewGuid():N}";
        await TestDatabase.ExecuteAsync(
            owner,
            $"""
            CREATE FUNCTION {function}() RETURNS trigger LANGUAGE plpgsql AS $$
            BEGIN
                IF NEW.tenant_id = '{_company.Tenant.Value}' THEN RAISE EXCEPTION 'refused by the test'; END IF;
                RETURN NEW;
            END $$;
            CREATE TRIGGER refuse_link BEFORE INSERT ON sales.order_transfers FOR EACH ROW EXECUTE FUNCTION {function}();
            """,
            Ct);
        try
        {
            var failed = await SendAsync(order, 4m);

            Assert.Equal(HttpStatusCode.InternalServerError, failed.StatusCode);
        }
        finally
        {
            await TestDatabase.ExecuteAsync(owner, $"DROP TRIGGER refuse_link ON sales.order_transfers; DROP FUNCTION {function}();", Ct);
        }

        await AssertNothingSentAsync();

        // The number was given back with the rest: the next send is the company's first transfer.
        var number = (await (await SendAsync(order, 4m)).Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("number").GetString();
        Assert.Equal($"YR/{_company.Today[..4]}/0001", number);
    }

    [Fact]
    public async Task A_send_that_may_not_happen_writes_nothing()
    {
        var (order, line) = await OrderAsync(10m);
        var other = await _company.CreateProductAsync("P-2");
        var spare = await _company.CreateWarehouseAsync("SPARE");

        var without = await BffHarness.PostJsonAsync(_company.Client, Path(order), Body(_depot, _product, 1m));
        await RefusedAsync(without, HttpStatusCode.BadRequest, "sales.idempotency_key_required");
        await RefusedAsync(await SendAsync(order, 11m), HttpStatusCode.Conflict, "sales.order_quantity_exceeded");
        await RefusedAsync(await SendAsync(order, 0m), HttpStatusCode.BadRequest, "sales.lines_invalid");
        await RefusedAsync(
            await KeyedAsync(_company.Client, order, new { fromWarehouseId = _depot, lines = Array.Empty<object>() }),
            HttpStatusCode.BadRequest,
            "sales.lines_invalid");
        await RefusedAsync(
            await KeyedAsync(_company.Client, order, Body(_depot, other, 1m)), HttpStatusCode.BadRequest, "sales.lines_invalid");
        // Two quantities that cannot even be added are refused like any other that is too large.
        var huge = new { productId = _product, quantity = "70000000000000000000000000000" };
        await RefusedAsync(
            await KeyedAsync(_company.Client, order, new { fromWarehouseId = _depot, lines = new[] { huge, huge } }),
            HttpStatusCode.Conflict,
            "sales.order_quantity_exceeded");
        // Two lines of one product are added up.
        await RefusedAsync(
            await KeyedAsync(
                _company.Client,
                order,
                new { fromWarehouseId = _depot, lines = new[] { new { productId = _product, quantity = "6" }, new { productId = _product, quantity = "5" } } }),
            HttpStatusCode.Conflict,
            "sales.order_quantity_exceeded");

        // The source is the order's own shop.
        await RefusedAsync(await SendAsync(_company.Client, order, _shop, 1m), HttpStatusCode.BadRequest, "inventory.posting_invalid");

        await OwnerAsync($"UPDATE inventory.warehouses SET is_active = false WHERE id = '{spare}'");
        await RefusedAsync(await SendAsync(_company.Client, order, spare, 1m), HttpStatusCode.NotFound, "inventory.warehouse_not_found");

        var seller = await MemberAsync(_company.Handler, _company.Client, "Sales");
        Assert.Equal(HttpStatusCode.Forbidden, (await SendAsync(seller.Browser, order, _depot, 1m)).StatusCode);

        // The target is in the member's locations and the source is not.
        var keeper = await MemberAsync(_company.Handler, _company.Client, "Warehouse");
        await RestrictAsync(_company.Handler, keeper.Email, _shop);
        await RefusedAsync(await SendAsync(keeper.Browser, order, _depot, 1m), HttpStatusCode.Forbidden, "access.out_of_scope");

        await using (var stranger = SalesHarness.OnHost(_company.Handler, "order-transfer-stranger"))
        {
            await stranger.InitializeAsync();
            var theirs = await stranger.CreateWarehouseAsync("MAIN");
            await RefusedAsync(
                await SendAsync(stranger.Client, order, theirs, 1m), HttpStatusCode.NotFound, "sales.order_not_found");
        }

        await MarkAsync(order, "mark-for-deletion");
        await RefusedAsync(await SendAsync(order, 1m), HttpStatusCode.Conflict, "sales.order_marked");
        await MarkAsync(order, "unmark-for-deletion");

        await OwnerAsync($"UPDATE identity.tenants SET closed_until = DATE '{_company.Today}' WHERE id = '{_company.Tenant.Value}'");
        Assert.Equal("identity.period_closed", await SalesHarness.CodeOf(await SendAsync(order, 1m)));
        await OwnerAsync($"UPDATE identity.tenants SET closed_until = NULL WHERE id = '{_company.Tenant.Value}'");

        await OwnerAsync($"UPDATE sales.orders SET warehouse_id = NULL WHERE id = '{order}'");
        await RefusedAsync(await SendAsync(order, 1m), HttpStatusCode.Conflict, "sales.order_no_warehouse");
        await OwnerAsync($"UPDATE sales.orders SET warehouse_id = '{_shop}' WHERE id = '{order}'");

        await AssertNothingSentAsync();

        // A draft invoice does not stop it, even one that names everything.
        await DraftSaleAsync(order, line, 10m);
        await SentAsync(order, 10m);
    }

    [Fact]
    public async Task An_order_with_a_transfer_is_neither_edited_nor_deleted_nor_marked_while_its_goods_are_on_the_way()
    {
        var (order, _) = await OrderAsync(10m);
        await SwitchAsync(on: true);
        var document = await SentAsync(order, 4m);

        var version = (await ReadAsync($"/api/sales/orders/{order}")).GetProperty("version");
        await RefusedAsync(
            await _company.PutJsonAsync($"/api/sales/orders/{order}", OrderBody(12m, version)),
            HttpStatusCode.Conflict,
            "sales.order_has_documents");
        await RefusedAsync(await DeleteAsync(order), HttpStatusCode.Conflict, "sales.order_has_documents");
        await RefusedAsync(
            await BffHarness.PostJsonAsync(_company.Client, $"/api/sales/orders/{order}/mark-for-deletion", new { }),
            HttpStatusCode.Conflict,
            "sales.order_has_documents");

        await TakeInAsync(document, "4");

        await MarkAsync(order, "mark-for-deletion");
        await RefusedAsync(await DeleteAsync(order), HttpStatusCode.Conflict, "sales.order_has_documents");
    }

    [Fact]
    public async Task A_series_is_sent_and_counted_by_its_own_value()
    {
        var product = await _company.CreateProductAsync("P-S");
        await SwitchAsync(on: true);
        await OwnerAsync($"UPDATE inventory.settings SET use_characteristics = true WHERE tenant_id = '{_company.Tenant.Value}'");
        await OwnerAsync($"UPDATE catalog.products SET has_characteristics = true WHERE id = '{product}'");
        var silver = await SeriesAsync(product, "Ag");
        var black = await SeriesAsync(product, "Qara");
        var response = await _company.PostJsonAsync(
            "/api/sales/orders",
            new
            {
                customerId = _customer,
                orderDate = _company.Today,
                warehouseId = _shop,
                lines = new[]
                {
                    new { productId = product, quantity = "3", unitPrice = "10", discountPercent = "0", characteristicId = silver },
                    new { productId = product, quantity = "2", unitPrice = "10", discountPercent = "0", characteristicId = black },
                },
            });
        Assert.True(response.StatusCode == HttpStatusCode.Created, await response.Content.ReadAsStringAsync(Ct));
        var order = (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();
        Task<HttpResponseMessage> Send(Guid? series, string quantity) => KeyedAsync(
            _company.Client,
            order,
            new { fromWarehouseId = _depot, lines = new[] { new { productId = product, quantity, characteristicId = series } } });

        await RefusedAsync(await Send(null, "1"), HttpStatusCode.BadRequest, "inventory.characteristic_required");
        await RefusedAsync(await Send(silver, "4"), HttpStatusCode.Conflict, "sales.order_quantity_exceeded");
        var sent = await Send(silver, "3");
        Assert.True(sent.StatusCode == HttpStatusCode.Created, await sent.Content.ReadAsStringAsync(Ct));
        await TakeInAsync((await sent.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("documentId").GetGuid(), "3");

        // The list the warehouse reads tells the values apart and names them.
        var lines = Assert.Single(await TransferableAsync()).GetProperty("lines");
        Assert.Equal(
            [(silver, "Ag", 0m), (black, "Qara", 2m)],
            lines.EnumerateArray().Select(line => (
                line.GetProperty("characteristicId").GetGuid(),
                line.GetProperty("characteristic").GetString()!,
                Number(line, "leftToSend"))));

        // What is taken in counts for its own value only.
        await RefusedAsync(await Send(silver, "1"), HttpStatusCode.Conflict, "sales.order_quantity_exceeded");
        Assert.Equal(HttpStatusCode.Created, (await Send(black, "2")).StatusCode);
        await RefusedAsync(await Send(black, "1"), HttpStatusCode.Conflict, "sales.order_nothing_left");
    }

    [Fact]
    public async Task The_warehouse_reads_what_is_left_to_send_with_no_price_and_no_customer()
    {
        var (order, _) = await OrderAsync(10m);
        await SwitchAsync(on: true);
        var keeper = await MemberAsync(_company.Handler, _company.Client, "Warehouse");
        // Limited to the depot: the shop that waits for the goods is not theirs, and its order is still shown.
        await RestrictAsync(_company.Handler, keeper.Email, _depot);
        var document = await SentAsync(order, 4m);
        await TakeInAsync(document, "1");

        var answer = await keeper.Browser.GetAsync("/api/sales/orders/transferable", Ct);

        var body = await answer.Content.ReadAsStringAsync(Ct);
        Assert.True(answer.StatusCode == HttpStatusCode.OK, body);
        var shown = Assert.Single(JsonDocument.Parse(body).RootElement.EnumerateArray());
        Assert.Equal(["id", "number", "warehouseId", "orderDate", "lines"], shown.EnumerateObject().Select(field => field.Name));
        var line = Assert.Single(shown.GetProperty("lines").EnumerateArray());
        Assert.Equal(
            ["productId", "productName", "characteristicId", "characteristic", "quantity", "moved", "inTransit", "leftToSend"],
            line.EnumerateObject().Select(field => field.Name));
        var number = (await ReadAsync($"/api/sales/orders/{order}")).GetProperty("number").GetString();
        Assert.Equal(
            (order, number, _shop, _company.Today),
            (shown.GetProperty("id").GetGuid(), shown.GetProperty("number").GetString(), shown.GetProperty("warehouseId").GetGuid(), shown.GetProperty("orderDate").GetString()));
        Assert.Equal((_product, "Widget"), (line.GetProperty("productId").GetGuid(), line.GetProperty("productName").GetString()));
        Assert.Equal((10m, 1m, 3m, 6m), Numbers(line));

        // The order itself, with its prices and its customer, stays closed to them.
        Assert.Equal(HttpStatusCode.Forbidden, (await keeper.Browser.GetAsync("/api/sales/orders", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await keeper.Browser.GetAsync($"/api/sales/orders/{order}", Ct)).StatusCode);

        var seller = await MemberAsync(_company.Handler, _company.Client, "Sales");
        Assert.Equal(HttpStatusCode.Forbidden, (await seller.Browser.GetAsync("/api/sales/orders/transferable", Ct)).StatusCode);

        await using var stranger = SalesHarness.OnHost(_company.Handler, "order-transfer-reader");
        await stranger.InitializeAsync();
        Assert.Equal("[]", await stranger.Client.GetStringAsync("/api/sales/orders/transferable", Ct));
    }

    [Fact]
    public async Task Only_orders_with_goods_left_to_send_are_listed()
    {
        var service = await _company.CreateProductAsync("S-1", "service");
        await StockAsync(_shop, 10m);

        var (open, _) = await OrderAsync(3m);
        var (drafted, draftedLine) = await OrderAsync(2m);
        await DraftSaleAsync(drafted, draftedLine, 2m);
        var (sent, _) = await OrderAsync(2m);
        await SentAsync(sent, 2m);
        var (sold, soldLine) = await OrderAsync(2m);
        await SellAsync(sold, soldLine, 2m);
        var (marked, _) = await OrderAsync(2m);
        await MarkAsync(marked, "mark-for-deletion");
        var (shopless, _) = await OrderAsync(2m);
        await OwnerAsync($"UPDATE sales.orders SET warehouse_id = NULL WHERE id = '{shopless}'");

        // Goods and a service: once the goods are sent, the service that nothing can send does not keep it here.
        var response = await _company.PostJsonAsync(
            "/api/sales/orders",
            new
            {
                customerId = _customer,
                orderDate = _company.Today,
                warehouseId = _shop,
                lines = new[]
                {
                    new { productId = _product, quantity = "1", unitPrice = "10", discountPercent = "0" },
                    new { productId = service, quantity = "1", unitPrice = "10", discountPercent = "0" },
                },
            });
        Assert.True(response.StatusCode == HttpStatusCode.Created, await response.Content.ReadAsStringAsync(Ct));
        var mixed = (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();
        var before = Assert.Single(await TransferableAsync(), order => order.GetProperty("id").GetGuid() == mixed);
        Assert.Equal(_product, Assert.Single(before.GetProperty("lines").EnumerateArray()).GetProperty("productId").GetGuid());
        await SentAsync(mixed, 1m);

        // Newest first; a draft invoice sells nothing yet, so its goods may still be sent.
        Assert.Equal([drafted, open], (await TransferableAsync()).Select(order => order.GetProperty("id").GetGuid()));

        // A page is filled past the orders that have nothing left, and the next one starts after its last.
        var first = Assert.Single(await TransferableAsync("?limit=1"));
        Assert.Equal(drafted, first.GetProperty("id").GetGuid());
        var second = Assert.Single(await TransferableAsync($"?limit=1&cursor={drafted}"));
        Assert.Equal(open, second.GetProperty("id").GetGuid());
        Assert.Empty(await TransferableAsync($"?limit=1&cursor={open}"));
    }

    [Fact]
    public async Task A_page_is_filled_from_behind_more_orders_than_one_batch_reads()
    {
        var service = await _company.CreateProductAsync("S-2", "service");
        var (open, _) = await OrderAsync(3m);

        // As many newer orders as one batch reads (200), none with anything to send.
        for (var i = 0; i < 200; i++)
        {
            var response = await _company.PostJsonAsync(
                "/api/sales/orders",
                new
                {
                    customerId = _customer,
                    orderDate = _company.Today,
                    warehouseId = _shop,
                    lines = new[] { new { productId = service, quantity = "1", unitPrice = "10", discountPercent = "0" } },
                });
            Assert.True(response.StatusCode == HttpStatusCode.Created, await response.Content.ReadAsStringAsync(Ct));
        }

        Assert.Equal(open, Assert.Single(await TransferableAsync("?limit=1")).GetProperty("id").GetGuid());
    }

    private async Task<IReadOnlyList<JsonElement>> TransferableAsync(string query = "") =>
        [.. (await ReadAsync($"/api/sales/orders/transferable{query}")).EnumerateArray()];

    private static (decimal, decimal, decimal, decimal) Numbers(JsonElement line) =>
        (Number(line, "quantity"), Number(line, "moved"), Number(line, "inTransit"), Number(line, "leftToSend"));

    /// <summary>A quantity on the wire: a string, with as many decimals as it was stored with.</summary>
    private static decimal Number(JsonElement line, string field) =>
        decimal.Parse(line.GetProperty(field).GetString()!, CultureInfo.InvariantCulture);

    private async Task<Guid> SeriesAsync(Guid product, string value)
    {
        var created = await _company.PostJsonAsync($"/api/catalog/products/{product}/characteristics", new { value });
        Assert.True(created.StatusCode == HttpStatusCode.Created, await created.Content.ReadAsStringAsync(Ct));
        var series = (await created.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();
        await _company.TrackedAsync(async () =>
        {
            var received = await _company.PostJsonAsync(
                "/api/inventory/receipts",
                new
                {
                    warehouseId = _depot,
                    lines = new[] { new { productId = product, quantity = "5", unitCost = "4", characteristicId = series } },
                });
            Assert.True(received.StatusCode == HttpStatusCode.Created, await received.Content.ReadAsStringAsync(Ct));
        });
        return series;
    }

    private static string Path(Guid order) => $"/api/sales/orders/{order}/transfer";

    private static object Body(Guid from, Guid product, decimal quantity) =>
        new { fromWarehouseId = from, lines = new[] { new { productId = product, quantity = SalesHarness.Text(quantity) } } };

    private static Task<HttpResponseMessage> KeyedAsync(HttpClient client, Guid order, object body, string? key = null) =>
        BffHarness.PostJsonAsync(
            client, Path(order), body, new Dictionary<string, string> { ["Idempotency-Key"] = key ?? Guid.NewGuid().ToString() });

    private Task<HttpResponseMessage> SendAsync(HttpClient client, Guid order, Guid from, decimal quantity, string? key = null) =>
        KeyedAsync(client, order, Body(from, _product, quantity), key);

    private Task<HttpResponseMessage> SendAsync(Guid order, decimal quantity) => SendAsync(_company.Client, order, _depot, quantity);

    private async Task<Guid> SentAsync(Guid order, decimal quantity)
    {
        var response = await SendAsync(order, quantity);
        var body = await response.Content.ReadAsStringAsync(Ct);
        Assert.True(response.StatusCode == HttpStatusCode.Created, $"{(int)response.StatusCode} {body}");
        return JsonDocument.Parse(body).RootElement.GetProperty("documentId").GetGuid();
    }

    private Task TakeInAsync(Guid document, string quantity) =>
        ReceivingAsync(document, "receipts", new { lineNo = 1, good = quantity });

    private Task WriteOffAsync(Guid document, decimal quantity) =>
        ReceivingAsync(document, "write-offs", new { lineNo = 1, neverArrived = SalesHarness.Text(quantity) });

    /// <summary>One of the receiving routes of a transfer, for its first line.</summary>
    private async Task ReceivingAsync(Guid document, string route, object line) =>
        await _company.TrackedAsync(async () =>
        {
            var response = await BffHarness.PostJsonAsync(
                _company.Client,
                $"/api/inventory/documents/{document}/{route}",
                new { lines = new[] { line } },
                new Dictionary<string, string> { ["Idempotency-Key"] = Guid.NewGuid().ToString() });
            Assert.True(response.StatusCode == HttpStatusCode.OK, await response.Content.ReadAsStringAsync(Ct));
        });

    private object OrderBody(decimal quantity, JsonElement? version = null) => new
    {
        customerId = _customer,
        orderDate = _company.Today,
        warehouseId = _shop,
        lines = new[] { new { productId = _product, quantity = SalesHarness.Text(quantity), unitPrice = "100.00", discountPercent = "0" } },
        version,
    };

    private async Task<(Guid Order, Guid Line)> OrderAsync(decimal quantity)
    {
        var response = await _company.PostJsonAsync("/api/sales/orders", OrderBody(quantity));
        Assert.True(response.StatusCode == HttpStatusCode.Created, await response.Content.ReadAsStringAsync(Ct));
        var order = await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
        return (order.GetProperty("id").GetGuid(), order.GetProperty("lines")[0].GetProperty("id").GetGuid());
    }

    private async Task<Guid> DraftSaleAsync(Guid order, Guid line, decimal quantity)
    {
        var response = await _company.PostJsonAsync(
            $"/api/sales/orders/{order}/invoice",
            new
            {
                issueDate = _company.Today,
                warehouseId = _shop,
                lines = new[] { new { orderLineId = line, quantity = SalesHarness.Text(quantity) } },
            });
        Assert.True(response.StatusCode == HttpStatusCode.Created, await response.Content.ReadAsStringAsync(Ct));
        return (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();
    }

    private async Task SellAsync(Guid order, Guid line, decimal quantity)
    {
        var invoice = await DraftSaleAsync(order, line, quantity);
        await _company.TrackedAsync(() => _company.PostAndReadAsync(invoice));
    }

    private async Task StockAsync(Guid warehouse, decimal quantity) =>
        await _company.TrackedAsync(() => _company.ReceiveAsync(warehouse, _product, quantity, 10.00m));

    private async Task SwitchAsync(bool on)
    {
        Assert.Equal(HttpStatusCode.OK, (await _company.PutJsonAsync("/api/inventory/settings", new { allowNegativeStock = false })).StatusCode);
        await OwnerAsync(
            $"UPDATE inventory.settings SET require_transfer_receipt = {(on ? "true" : "false")} WHERE tenant_id = '{_company.Tenant.Value}'");
    }

    private async Task MarkAsync(Guid order, string action)
    {
        var response = await BffHarness.PostJsonAsync(_company.Client, $"/api/sales/orders/{order}/{action}", new { });
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync(Ct));
    }

    private async Task<HttpResponseMessage> DeleteAsync(Guid order)
    {
        using var request = new HttpRequestMessage(HttpMethod.Delete, $"/api/sales/orders/{order}");
        request.Headers.Add("X-XSRF-TOKEN", await BffHarness.XsrfTokenAsync(_company.Client));
        return await _company.Client.SendAsync(request, Ct);
    }

    private static async Task RefusedAsync(HttpResponseMessage response, HttpStatusCode status, string code)
    {
        var body = await response.Content.ReadAsStringAsync(Ct);
        Assert.True(response.StatusCode == status && body.Contains($"\"{code}\"", StringComparison.Ordinal), $"{(int)response.StatusCode} {body}");
    }

    private async Task AssertStockAsync(decimal depot, decimal shop)
    {
        Assert.Equal(depot, await _company.StockAsync(_depot, _product));
        Assert.Equal(shop, await _company.StockAsync(_shop, _product));
    }

    /// <summary>No transfer document, movement or link of this company.</summary>
    private async Task AssertNothingSentAsync()
    {
        await using var owner = await OwnerAsync();
        foreach (var sql in new[]
                 {
                     "SELECT count(*) FROM inventory.stock_documents WHERE kind = 'transfer' AND",
                     "SELECT count(*) FROM inventory.stock_movements WHERE kind = 'transfer' AND",
                     "SELECT count(*) FROM sales.order_transfers WHERE",
                 })
        {
            Assert.Equal(0L, await TestDatabase.CountAsync(owner, $"{sql} tenant_id = '{_company.Tenant.Value}'", Ct));
        }
    }

    private async Task<JsonElement> ReadAsync(string path)
    {
        var response = await _company.Client.GetAsync(path, Ct);
        Assert.True(response.IsSuccessStatusCode, $"{path} answered {(int)response.StatusCode}: {await response.Content.ReadAsStringAsync(Ct)}");
        return await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
    }

    private Task<NpgsqlConnection> OwnerAsync() => TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);

    private async Task OwnerAsync(string sql)
    {
        await using var owner = await OwnerAsync();
        await TestDatabase.ExecuteAsync(owner, sql, Ct);
    }
}
