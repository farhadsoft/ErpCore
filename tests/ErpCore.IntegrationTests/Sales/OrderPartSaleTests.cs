using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ErpCore.Infrastructure.Persistence;
using ErpCore.IntegrationTests.Auth;
using ErpCore.Modules.Sales.Contracts;
using ErpCore.Modules.Sales.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql;
using static ErpCore.IntegrationTests.Auth.LocationScopeSetup;

namespace ErpCore.IntegrationTests.Sales;

/// <summary>
/// An order is sold in parts: each sale makes one draft invoice of what the caller names, and what is left is worked out from the
/// order's live invoices. Every command that writes the order or one of its invoices takes the order's lock first.
/// </summary>
public sealed class OrderPartSaleTests(PostgresFixture postgres) : IAsyncLifetime, IClassFixture<PostgresFixture>
{
    private SalesHarness _sales = null!;

    private Guid _warehouse;

    private Guid _customer;

    private Guid _product;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _sales = new SalesHarness(postgres, "part-sale");
        await _sales.InitializeAsync();
        _warehouse = await _sales.CreateWarehouseAsync();
        _customer = await _sales.CreateCustomerAsync();
        _product = await _sales.CreateProductAsync();
        await _sales.TrackedAsync(() => _sales.ReceiveAsync(_warehouse, _product, 100m, 10.00m));
    }

    public async ValueTask DisposeAsync() => await _sales.DisposeAsync();

    [Fact]
    public async Task Two_part_sales_add_up_to_the_order_and_then_nothing_is_left()
    {
        var (order, line) = await OrderAsync(10m);

        var first = await SoldAsync(order, line, 4m);
        var part = await ReadOrderAsync(order);
        Assert.Equal("draft", part.GetProperty("status").GetString());
        Assert.Equal(6m, OpenOf(part));
        Assert.Equal(first, part.GetProperty("invoiceId").GetGuid());
        Assert.Equal(10m, await ReservedAsync(_warehouse));

        var second = await SoldAsync(order, line, 6m);
        var whole = await ReadOrderAsync(order);
        Assert.Equal("invoiced", whole.GetProperty("status").GetString());
        Assert.Equal(0m, OpenOf(whole));
        Assert.Equal(first, whole.GetProperty("invoiceId").GetGuid());
        Assert.Equal([first, second], InvoiceIdsOf(whole));

        await RefusedAsync(await SellAsync(order, line, 1m), HttpStatusCode.Conflict, "sales.order_already_invoiced");
        Assert.Equal(2, await InvoiceCountAsync(order));
    }

    [Fact]
    public async Task Without_lines_a_sale_takes_everything_still_open()
    {
        var (order, line) = await OrderAsync(10m);
        await SoldAsync(order, line, 4m);

        var response = await _sales.PostJsonAsync($"/api/sales/orders/{order}/invoice", new { issueDate = _sales.Today });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var invoice = await response.Content.ReadFromJsonAsync<JsonElement>(Ct);

        Assert.Equal(6m, SalesHarness.Amount(Assert.Single(invoice.GetProperty("lines").EnumerateArray()).GetProperty("quantity")));
        Assert.Equal("invoiced", (await ReadOrderAsync(order)).GetProperty("status").GetString());
    }

    [Fact]
    public async Task A_line_that_does_not_fit_the_order_makes_no_invoice()
    {
        var (order, line) = await OrderAsync(10m);
        var (_, foreign) = await OrderAsync(1m);

        object[] One(Guid orderLineId, string quantity) => [new { orderLineId, quantity }];

        foreach (var (lines, status, code) in new (object[], HttpStatusCode, string)[]
                 {
                     (One(foreign, "1"), HttpStatusCode.BadRequest, "sales.lines_invalid"),
                     // Beside a good line, so that dropping it silently would still make an invoice.
                     ([.. One(line, "1"), .. One(foreign, "1")], HttpStatusCode.BadRequest, "sales.lines_invalid"),
                     ([.. One(line, "1"), .. One(line, "1")], HttpStatusCode.BadRequest, "sales.lines_invalid"),
                     (One(line, "0"), HttpStatusCode.BadRequest, "sales.lines_invalid"),
                     (One(line, "-1"), HttpStatusCode.BadRequest, "sales.lines_invalid"),
                     ([], HttpStatusCode.BadRequest, "sales.lines_invalid"),
                     (One(line, "10.0001"), HttpStatusCode.Conflict, "sales.order_quantity_exceeded"),
                 })
        {
            await RefusedAsync(
                await _sales.PostJsonAsync($"/api/sales/orders/{order}/invoice", new { issueDate = _sales.Today, lines }),
                status,
                code);
        }

        var zero = await _sales.PostJsonAsync($"/api/sales/orders/{order}/invoice", new { issueDate = _sales.Today, lines = One(line, "0") });
        Assert.Contains("0 is typed, a quantity above 0 is needed.", await zero.Content.ReadAsStringAsync(Ct));

        Assert.Equal(0, await InvoiceCountAsync(order));
        Assert.Equal(10m, OpenOf(await ReadOrderAsync(order)));
    }

    [Fact]
    public async Task A_refused_sell_line_is_named_by_its_place_in_the_request()
    {
        var (order, first, second) = await TwoLineOrderAsync(await _sales.CreateProductAsync("P-2"), 2m, 1m);

        // Named backwards, so the request's place differs from the order's.
        var response = await _sales.PostJsonAsync($"/api/sales/orders/{order}/invoice", new
        {
            issueDate = _sales.Today,
            lines = new[] { new { orderLineId = second, quantity = "1" }, new { orderLineId = first, quantity = "0" } },
        });

        await RefusedAsync(response, HttpStatusCode.BadRequest, "sales.lines_invalid");
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
        Assert.True(problem.GetProperty("errors").TryGetProperty("/lines/1/quantity", out _), problem.ToString());
        Assert.Equal(0, await InvoiceCountAsync(order));
    }

    [Fact]
    public async Task A_sell_line_may_carry_its_own_price_and_discount_and_the_order_keeps_its_own()
    {
        var (order, line) = await OrderAsync(10m);

        var response = await _sales.PostJsonAsync(
            $"/api/sales/orders/{order}/invoice",
            new { issueDate = _sales.Today, lines = new[] { new { orderLineId = line, quantity = "2", unitPrice = "90.00", discountPercent = "5" } } });
        Assert.True(response.StatusCode == HttpStatusCode.Created, await response.Content.ReadAsStringAsync(Ct));
        var sold = Assert.Single((await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("lines").EnumerateArray());

        Assert.Equal(90m, SalesHarness.Amount(sold.GetProperty("unitPrice")));
        Assert.Equal(5m, SalesHarness.Amount(sold.GetProperty("discountPercent")));
        var kept = await ReadOrderAsync(order);
        Assert.Equal(100m, SalesHarness.Amount(kept.GetProperty("lines")[0].GetProperty("unitPrice")));
        Assert.Equal(8m, OpenOf(kept));
    }

    [Fact]
    public async Task A_screen_read_before_a_part_sale_sells_nothing_and_a_repeated_press_makes_one_draft()
    {
        var (order, line) = await OrderAsync(10m);
        var read = (await ReadOrderAsync(order)).GetProperty("version").GetInt32();
        await SoldAsync(order, line, 4m);

        await RefusedAsync(
            await _sales.PostJsonAsync($"/api/sales/orders/{order}/invoice", new { issueDate = _sales.Today, version = read }),
            HttpStatusCode.Conflict,
            "sales.stale_version");
        Assert.Equal(1, await InvoiceCountAsync(order));

        // The present screen's call: a date, a warehouse, the version it read and a key.
        var key = new Dictionary<string, string> { ["Idempotency-Key"] = Guid.NewGuid().ToString("N") };
        var now = (await ReadOrderAsync(order)).GetProperty("version").GetInt32();
        var body = new { issueDate = _sales.Today, warehouseId = _warehouse, version = now };
        var made = await BffHarness.PostJsonAsync(_sales.Client, $"/api/sales/orders/{order}/invoice", body, key);
        var again = await BffHarness.PostJsonAsync(_sales.Client, $"/api/sales/orders/{order}/invoice", body, key);

        Assert.Equal(HttpStatusCode.Created, made.StatusCode);
        Assert.Equal(HttpStatusCode.Created, again.StatusCode);
        Assert.Equal(await IdOfAsync(made), await IdOfAsync(again));
        Assert.Equal(2, await InvoiceCountAsync(order));
    }

    [Fact]
    public async Task Two_sales_at_once_never_sell_more_than_was_ordered()
    {
        var (order, line) = await OrderAsync(10m);

        HttpResponseMessage[] answers;
        await using (var holder = await HoldAsync(order))
        {
            var sales = new[] { SellAsync(order, line, 6m), SellAsync(order, line, 6m) };
            var waiting = await Eventually.UntilAsync(
                token => WaitingAsync(holder, order, token),
                count => count >= 2 || sales.Any(sale => sale.IsCompleted),
                "both sales waiting for the order's lock",
                Ct);
            Assert.Equal(2, waiting);
            await ReleaseAsync(holder, order);
            answers = await Task.WhenAll(sales);
        }

        Assert.Single(answers, answer => answer.StatusCode == HttpStatusCode.Created);
        await RefusedAsync(
            answers.Single(answer => answer.StatusCode != HttpStatusCode.Created),
            HttpStatusCode.Conflict,
            "sales.order_quantity_exceeded");
        Assert.Equal(1, await InvoiceCountAsync(order));
        Assert.Equal(4m, OpenOf(await ReadOrderAsync(order)));
    }

    [Fact]
    public async Task Every_writer_of_an_order_waits_for_its_lock()
    {
        var (sold, soldLine) = await OrderAsync(2m);
        await WaitsAsync(sold, () => SellAsync(sold, soldLine, 1m));

        var (edited, _) = await OrderAsync(2m);
        var version = (await ReadOrderAsync(edited)).GetProperty("version").GetInt32();
        await WaitsAsync(edited, () => _sales.PutJsonAsync($"/api/sales/orders/{edited}", OrderBody(3m, _warehouse, _customer, version)));

        var (deleted, _) = await OrderAsync(2m);
        await WaitsAsync(deleted, () => DeleteOrderAsync(deleted));

        var (marked, _) = await OrderAsync(2m);
        await WaitsAsync(marked, () => _sales.PostJsonAsync($"/api/sales/orders/{marked}/mark-for-deletion", new { }));
        await WaitsAsync(marked, () => _sales.PostJsonAsync($"/api/sales/orders/{marked}/unmark-for-deletion", new { }));

        var (invoiced, invoicedLine) = await OrderAsync(2m);
        var invoice = await SoldAsync(invoiced, invoicedLine, 2m);
        var body = await InvoiceBodyAsync(invoice, 1m, _customer);
        await WaitsAsync(invoiced, () => _sales.PutJsonAsync($"/api/sales/invoices/{invoice}", body));
        await WaitsAsync(invoiced, () => _sales.PostJsonAsync($"/api/sales/invoices/{invoice}/mark-for-deletion", new { }));
        await WaitsAsync(invoiced, () => _sales.PostJsonAsync($"/api/sales/invoices/{invoice}/unmark-for-deletion", new { }));
        await WaitsAsync(invoiced, () => _sales.PostAsync(invoice));
    }

    [Fact]
    public async Task A_sale_against_an_edit_or_a_delete_of_the_order_leaves_one_winner()
    {
        var (edited, editedLine) = await OrderAsync(10m);
        var version = (await ReadOrderAsync(edited)).GetProperty("version").GetInt32();
        var first = await Task.WhenAll(
            SellAsync(edited, editedLine, 6m),
            _sales.PutJsonAsync($"/api/sales/orders/{edited}", OrderBody(3m, _warehouse, _customer, version)));
        Assert.Single(first, answer => answer.IsSuccessStatusCode);

        var (deleted, deletedLine) = await OrderAsync(10m);
        var second = await Task.WhenAll(
            SellAsync(deleted, deletedLine, 6m),
            DeleteOrderAsync(deleted));
        Assert.Single(second, answer => answer.IsSuccessStatusCode);
    }

    [Fact]
    public async Task A_draft_lowered_after_the_order_was_invoiced_opens_it_again()
    {
        var (order, line) = await OrderAsync(10m);
        var invoice = await SoldAsync(order, line, 10m);
        Assert.Equal("invoiced", (await ReadOrderAsync(order)).GetProperty("status").GetString());

        await SaveInvoiceAsync(invoice, 7m);
        var opened = await ReadOrderAsync(order);
        Assert.Equal("draft", opened.GetProperty("status").GetString());
        Assert.Equal(3m, OpenOf(opened));
        Assert.Equal(10m, await ReservedAsync(_warehouse));

        await SaveInvoiceAsync(invoice, 10m);
        Assert.Equal("invoiced", (await ReadOrderAsync(order)).GetProperty("status").GetString());

        await SaveInvoiceAsync(invoice, 7m);
        await SoldAsync(order, line, 3m);
        Assert.Equal("invoiced", (await ReadOrderAsync(order)).GetProperty("status").GetString());
    }

    [Fact]
    public async Task An_order_invoice_keeps_the_orders_customer_and_a_marked_one_gives_its_goods_back()
    {
        var other = await _sales.CreateCustomerAsync("Other Ltd", "5260250274");
        var (order, line) = await OrderAsync(10m);
        var invoice = await SoldAsync(order, line, 10m);

        await RefusedAsync(
            await _sales.PutJsonAsync($"/api/sales/invoices/{invoice}", await InvoiceBodyAsync(invoice, 10m, other)),
            HttpStatusCode.Conflict,
            "sales.order_invoice_customer_fixed");

        await OkAsync($"/api/sales/invoices/{invoice}/mark-for-deletion");
        var reopened = await ReadOrderAsync(order);
        Assert.Equal("draft", reopened.GetProperty("status").GetString());
        Assert.Equal(10m, OpenOf(reopened));
        Assert.Equal(JsonValueKind.Null, reopened.GetProperty("invoiceId").ValueKind);
        await OkAsync($"/api/sales/invoices/{invoice}/mark-for-deletion");
        Assert.Equal(reopened.GetProperty("version").GetInt32(), await VersionAsync(order));

        var replacement = await SoldAsync(order, line, 10m);
        var taken = await _sales.PostJsonAsync($"/api/sales/invoices/{invoice}/unmark-for-deletion", new { });
        Assert.Equal(HttpStatusCode.Conflict, taken.StatusCode);
        var facts = await taken.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken);
        Assert.Equal("sales.order_quantity_exceeded", facts.GetProperty("code").GetString());
        Assert.Equal("10", facts.GetProperty("holds").GetString());
        Assert.Equal("0", facts.GetProperty("left").GetString());
        Assert.Contains("Line 1, ", facts.GetProperty("title").GetString(), StringComparison.Ordinal);

        // With the order marked, its invoice stays away; the message names the order.
        await OkAsync($"/api/sales/invoices/{replacement}/mark-for-deletion");
        await OkAsync($"/api/sales/orders/{order}/mark-for-deletion");
        await RefusedAsync(
            await _sales.PostJsonAsync($"/api/sales/invoices/{invoice}/unmark-for-deletion", new { }),
            HttpStatusCode.Conflict,
            "sales.order_marked");
        await OkAsync($"/api/sales/orders/{order}/unmark-for-deletion");

        // With no live invoice the order may name another customer; the marked invoices keep theirs and stay away.
        var version = (await ReadOrderAsync(order)).GetProperty("version").GetInt32();
        var changed = await _sales.PutJsonAsync($"/api/sales/orders/{order}", OrderBody(10m, _warehouse, other, version));
        Assert.True(changed.StatusCode == HttpStatusCode.OK, await changed.Content.ReadAsStringAsync(Ct));
        await RefusedAsync(
            await _sales.PostJsonAsync($"/api/sales/invoices/{invoice}/unmark-for-deletion", new { }),
            HttpStatusCode.Conflict,
            "sales.order_invoice_customer_fixed");
    }

    [Fact]
    public async Task An_order_with_a_draft_invoice_cannot_be_marked_and_marking_a_part_sold_one_closes_the_rest()
    {
        var (order, line) = await OrderAsync(10m);
        var invoice = await SoldAsync(order, line, 4m);

        await RefusedAsync(
            await _sales.PostJsonAsync($"/api/sales/orders/{order}/mark-for-deletion", new { }),
            HttpStatusCode.Conflict,
            "sales.order_has_documents");

        await _sales.TrackedAsync(async () => Assert.Equal(HttpStatusCode.OK, (await _sales.PostAsync(invoice)).StatusCode));
        Assert.Equal(6m, await ReservedAsync(_warehouse));
        await OkAsync($"/api/sales/orders/{order}/mark-for-deletion");
        Assert.Equal(0m, await ReservedAsync(_warehouse));

        await RefusedAsync(await SellAsync(order, line, 1m), HttpStatusCode.Conflict, "sales.document_marked");
        await RefusedAsync(await SellAsync(order, line, 6m), HttpStatusCode.Conflict, "sales.document_marked");
        Assert.Equal(1, await InvoiceCountAsync(order));
        Assert.Equal("draft", (await ReadOrderAsync(order)).GetProperty("status").GetString());
    }

    [Fact]
    public async Task The_order_reserves_what_no_invoice_holds_and_a_draft_reserves_in_its_own_warehouse()
    {
        var branch = await _sales.CreateWarehouseAsync("BRANCH");
        await _sales.TrackedAsync(() => _sales.ReceiveAsync(branch, _product, 20m, 10.00m));
        var (order, line) = await OrderAsync(10m);

        var invoice = await SoldAsync(order, line, 4m, branch);
        Assert.Equal(6m, await ReservedAsync(_warehouse));
        Assert.Equal(4m, await ReservedAsync(branch));

        await _sales.TrackedAsync(async () => Assert.Equal(HttpStatusCode.OK, (await _sales.PostAsync(invoice)).StatusCode));
        Assert.Equal(6m, await ReservedAsync(_warehouse));
        Assert.Equal(0m, await ReservedAsync(branch));

        // A draft edited beyond the order takes nothing below zero from the order's warehouse.
        var (small, smallLine) = await OrderAsync(3m);
        var larger = await SoldAsync(small, smallLine, 3m, branch);
        await SaveInvoiceAsync(larger, 5m);
        Assert.Equal(6m, await ReservedAsync(_warehouse));
        Assert.Equal(5m, await ReservedAsync(branch));

        // The same on an order still open for another product: the oversold one takes nothing from what other orders hold of it.
        var spare = await _sales.CreateProductAsync("P-2");
        var (two, first, _) = await TwoLineOrderAsync(spare, 3m, 1m);
        var oversold = await SoldAsync(two, first, 3m, branch);
        await SaveInvoiceAsync(oversold, 5m);
        Assert.Equal(6m, await ReservedAsync(_warehouse));
        Assert.Equal(10m, await ReservedAsync(branch));
    }

    [Fact]
    public async Task An_order_with_documents_is_neither_edited_nor_deleted_and_another_company_finds_nothing()
    {
        var (order, line) = await OrderAsync(10m);
        var invoice = await SoldAsync(order, line, 4m);
        var version = (await ReadOrderAsync(order)).GetProperty("version").GetInt32();

        await RefusedAsync(
            await _sales.PutJsonAsync($"/api/sales/orders/{order}", OrderBody(10m, _warehouse, _customer, version)),
            HttpStatusCode.Conflict,
            "sales.order_has_documents");
        await RefusedAsync(
            await DeleteOrderAsync(order),
            HttpStatusCode.Conflict,
            "sales.order_has_documents");

        // A marked invoice no longer freezes the lines, but it still names the order, so the order stays.
        await OkAsync($"/api/sales/invoices/{invoice}/mark-for-deletion");
        await RefusedAsync(
            await DeleteOrderAsync(order),
            HttpStatusCode.Conflict,
            "sales.order_has_documents");

        await using var other = new SalesHarness(postgres, "part-sale-other");
        await other.InitializeAsync();
        Assert.Equal(HttpStatusCode.NotFound, (await other.Client.GetAsync($"/api/sales/orders/{order}", Ct)).StatusCode);
        await RefusedAsync(
            await other.PostJsonAsync(
                $"/api/sales/orders/{order}/invoice",
                new { issueDate = other.Today, lines = new[] { new { orderLineId = line, quantity = "1" } } }),
            HttpStatusCode.NotFound,
            "sales.order_not_found");
        Assert.Equal(1, await InvoiceCountAsync(order));
    }

    [Fact]
    public async Task A_member_of_one_shop_sees_only_its_invoices_of_the_order_and_what_is_left_after_every_shops()
    {
        var branch = await _sales.CreateWarehouseAsync("BRANCH");
        var (order, line) = await OrderAsync(10m);
        var elsewhere = await SoldAsync(order, line, 4m, branch);
        var here = await SoldAsync(order, line, 1m);

        var seller = await MemberAsync(_sales.Handler, _sales.Client, "Sales");
        await RestrictAsync(_sales.Handler, seller.Email, _warehouse);
        var seen = await seller.Browser.GetFromJsonAsync<JsonElement>($"/api/sales/orders/{order}", Ct);

        Assert.Equal([here], InvoiceIdsOf(seen));
        Assert.Equal(here, seen.GetProperty("invoiceId").GetGuid());
        Assert.Equal(5m, OpenOf(seen));
        Assert.Equal([elsewhere, here], InvoiceIdsOf(await ReadOrderAsync(order)));
    }

    [Fact]
    public async Task A_sellers_limit_holds_for_a_price_sent_with_a_sale_and_not_for_the_orders_own()
    {
        await ListPriceAsync(100m);

        // Written today by the administrator below what the seller may sell at: 80 against a lowest price of 90.
        var written = await _sales.PostJsonAsync("/api/sales/orders", new
        {
            customerId = _customer,
            orderDate = _sales.Today,
            warehouseId = _warehouse,
            lines = new[] { new { productId = _product, quantity = "10", unitPrice = "80.00", discountPercent = "0" } },
        });
        Assert.True(written.StatusCode == HttpStatusCode.Created, await written.Content.ReadAsStringAsync(Ct));
        var order = await written.Content.ReadFromJsonAsync<JsonElement>(Ct);
        var (id, line) = (order.GetProperty("id").GetGuid(), order.GetProperty("lines")[0].GetProperty("id").GetGuid());

        var seller = await LimitedSellerAsync("10");
        Task<HttpResponseMessage> SendAsync(object[] lines) => SellByAsync(seller, id, lines);

        var kept = await SendAsync([new { orderLineId = line, quantity = "2" }]);
        Assert.True(kept.StatusCode == HttpStatusCode.Created, await kept.Content.ReadAsStringAsync(Ct));
        await RefusedAsync(
            await SendAsync([new { orderLineId = line, quantity = "2", unitPrice = "85.00" }]),
            HttpStatusCode.Conflict,
            "sales.price_below_minimum");
        Assert.Equal(1, await InvoiceCountAsync(id));
        var atLimit = await SendAsync([new { orderLineId = line, quantity = "2", unitPrice = "90.00" }]);
        Assert.True(atLimit.StatusCode == HttpStatusCode.Created, await atLimit.Content.ReadAsStringAsync(Ct));
    }

    [Fact]
    public async Task One_lines_low_price_does_not_pass_for_another_line_of_the_same_product()
    {
        await ListPriceAsync(100m);

        // Written today by the administrator: 5 at 80, below the seller's lowest price of 90, and 100 at the list's 100.
        var written = await _sales.PostJsonAsync("/api/sales/orders", new
        {
            customerId = _customer,
            orderDate = _sales.Today,
            warehouseId = _warehouse,
            lines = new[]
            {
                new { productId = _product, quantity = "5", unitPrice = "80.00", discountPercent = "0" },
                new { productId = _product, quantity = "100", unitPrice = "100.00", discountPercent = "0" },
            },
        });
        Assert.True(written.StatusCode == HttpStatusCode.Created, await written.Content.ReadAsStringAsync(Ct));
        var order = await written.Content.ReadFromJsonAsync<JsonElement>(Ct);
        var id = order.GetProperty("id").GetGuid();
        var cheap = order.GetProperty("lines")[0].GetProperty("id").GetGuid();
        var dear = order.GetProperty("lines")[1].GetProperty("id").GetGuid();
        var seller = await LimitedSellerAsync("10");

        // The second line below the seller's lowest price: at the first line's price with that line left out, as ordered beside it, and
        // sent at another price; and at a price of its own named before the first line, so that the error follows the request's order.
        foreach (var (lines, field) in new (object[], string)[]
                 {
                     ([new { orderLineId = dear, quantity = "5", unitPrice = "80" }], "/lines/0/unitPrice"),
                     ([new { orderLineId = cheap, quantity = "5" }, new { orderLineId = dear, quantity = "5", unitPrice = "80" }], "/lines/1/unitPrice"),
                     ([new { orderLineId = dear, quantity = "5", unitPrice = "85" }, new { orderLineId = cheap, quantity = "5" }], "/lines/0/unitPrice"),
                     ([new { orderLineId = cheap, quantity = "5", unitPrice = "100" }, new { orderLineId = dear, quantity = "5", unitPrice = "80" }], "/lines/1/unitPrice"),
                 })
        {
            var refused = await SellByAsync(seller, id, lines);
            await RefusedAsync(refused, HttpStatusCode.Conflict, "sales.price_below_minimum");
            var problem = await refused.Content.ReadFromJsonAsync<JsonElement>(Ct);
            Assert.True(problem.GetProperty("errors").TryGetProperty(field, out _), problem.ToString());
        }

        Assert.Equal(0, await InvoiceCountAsync(id));

        // The first line at its own price, written with more decimals than are stored, is still the order's own.
        var asOrdered = await SellByAsync(seller, id, [new { orderLineId = cheap, quantity = "5", unitPrice = "80.00000" }]);
        Assert.True(asOrdered.StatusCode == HttpStatusCode.Created, await asOrdered.Content.ReadAsStringAsync(Ct));
    }

    [Fact]
    public async Task Every_low_line_is_named_by_its_place_in_the_sale_not_in_the_order()
    {
        var other = await _sales.CreateProductAsync("P-2");
        await ListPriceAsync(100m);
        await ListPriceAsync(50m, other);
        var (order, first, second) = await TwoLineOrderAsync(other, 5m, 5m);
        var seller = await LimitedSellerAsync("10");

        // The order's second line is sent first.
        var refused = await SellByAsync(
            seller, order, [new { orderLineId = second, quantity = "1", unitPrice = "44" }, new { orderLineId = first, quantity = "1", unitPrice = "85" }]);

        await RefusedAsync(refused, HttpStatusCode.Conflict, "sales.price_below_minimum");
        var problem = await refused.Content.ReadFromJsonAsync<JsonElement>(Ct);
        Assert.Equal(
            ["/lines/0/unitPrice", "/lines/1/unitPrice"],
            problem.GetProperty("errors").EnumerateObject().Select(field => field.Name).Order(StringComparer.Ordinal));
        Assert.Equal(
            [(0, "P-2", "45"), (1, "P-1", "90")],
            problem.GetProperty("priceLines").EnumerateArray().Select(line => (
                line.GetProperty("line").GetInt32(), line.GetProperty("productCode").GetString()!, line.GetProperty("lowestPrice").GetString()!)));
        Assert.Equal(0, await InvoiceCountAsync(order));
    }

    [Fact]
    public async Task Upgrading_reopens_an_invoiced_order_that_its_invoices_no_longer_cover()
    {
        var (lowered, loweredLine) = await OrderAsync(10m);
        var kept = await SoldAsync(lowered, loweredLine, 10m);
        await SaveInvoiceAsync(kept, 7m);
        var (givenBack, givenBackLine) = await OrderAsync(10m);
        var off = await SoldAsync(givenBack, givenBackLine, 10m);
        await OkAsync($"/api/sales/invoices/{off}/mark-for-deletion");
        var (whole, wholeLine) = await OrderAsync(10m);
        await SoldAsync(whole, wholeLine, 10m);

        // As they stand before the upgrade: an order was invoiced once, and nothing on its invoice changed that.
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(_sales.Handler.OwnerConnectionString, Ct);
        await TestDatabase.ExecuteAsync(
            owner, $"UPDATE sales.orders SET status = 'invoiced', invoice_id = '{kept}' WHERE id = '{lowered}'", Ct);
        await TestDatabase.ExecuteAsync(
            owner, $"UPDATE sales.orders SET status = 'invoiced', invoice_id = '{off}' WHERE id = '{givenBack}'", Ct);
        var (loweredVersion, wholeVersion) = (await VersionAsync(lowered), await VersionAsync(whole));
        Assert.Equal(17m, await ReservedAsync(_warehouse));

        await MigrateSalesAsync("20261225065010_AddIdempotencyKeyUser");
        await MigrateSalesAsync(target: null);

        var opened = await ReadOrderAsync(lowered);
        Assert.Equal("draft", opened.GetProperty("status").GetString());
        Assert.Equal(kept, opened.GetProperty("invoiceId").GetGuid());
        Assert.Equal(3m, OpenOf(opened));
        Assert.Equal(loweredVersion + 1, opened.GetProperty("version").GetInt32());

        var empty = await ReadOrderAsync(givenBack);
        Assert.Equal("draft", empty.GetProperty("status").GetString());
        Assert.Equal(JsonValueKind.Null, empty.GetProperty("invoiceId").ValueKind);

        Assert.Equal("invoiced", (await ReadOrderAsync(whole)).GetProperty("status").GetString());
        Assert.Equal(wholeVersion, await VersionAsync(whole));
        Assert.Equal(30m, await ReservedAsync(_warehouse));
    }

    private async Task MigrateSalesAsync(string? target)
    {
        var options = new DbContextOptionsBuilder<SalesDbContext>();
        options.UseErpPostgres(_sales.Handler.OwnerConnectionString, typeof(SalesDbContext));

        await using var context = new SalesDbContext(options.Options);
        await context.Database.GetService<IMigrator>().MigrateAsync(target, Ct);
    }

    private async Task<int> VersionAsync(Guid order) => (await ReadOrderAsync(order)).GetProperty("version").GetInt32();

    private async Task ListPriceAsync(decimal price, Guid? product = null)
    {
        var standard = (await ReadAsync("/api/catalog/price-lists")).EnumerateArray()
            .Single(list => list.GetProperty("isDefault").GetBoolean()).GetProperty("id").GetGuid();
        var priced = await _sales.PutJsonAsync(
            $"/api/catalog/price-lists/{standard}/items",
            new { productId = product ?? _product, unitPrice = SalesHarness.Text(price), validFrom = _sales.Today });
        Assert.True(priced.IsSuccessStatusCode, await priced.Content.ReadAsStringAsync(Ct));
    }

    private async Task<HttpClient> LimitedSellerAsync(string maxDiscountPercent)
    {
        var seller = await MemberAsync(_sales.Handler, _sales.Client, "Sales");
        var membership = await MembershipAsync(_sales.Client, seller.Email);
        var limited = await _sales.PutJsonAsync($"/api/identity/members/{membership}/selling-limit", new { maxDiscountPercent });
        Assert.Equal(HttpStatusCode.NoContent, limited.StatusCode);
        return seller.Browser;
    }

    private Task<HttpResponseMessage> SellByAsync(HttpClient seller, Guid order, object[] lines) =>
        BffHarness.PostJsonAsync(seller, $"/api/sales/orders/{order}/invoice", new { issueDate = _sales.Today, warehouseId = _warehouse, lines });

    private object OrderBody(decimal quantity, Guid warehouse, Guid customer, int? version = null) => new
    {
        customerId = customer,
        orderDate = _sales.Today,
        warehouseId = warehouse,
        version,
        lines = new[] { new { productId = _product, quantity = SalesHarness.Text(quantity), unitPrice = "100.00", discountPercent = "0" } },
    };

    private async Task<(Guid Order, Guid Line)> OrderAsync(decimal quantity)
    {
        var response = await _sales.PostJsonAsync("/api/sales/orders", OrderBody(quantity, _warehouse, _customer));
        Assert.True(response.StatusCode == HttpStatusCode.Created, await response.Content.ReadAsStringAsync(Ct));
        var order = await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
        return (order.GetProperty("id").GetGuid(), order.GetProperty("lines")[0].GetProperty("id").GetGuid());
    }

    /// <summary>An order of the test's product and then <paramref name="other"/>.</summary>
    private async Task<(Guid Order, Guid First, Guid Second)> TwoLineOrderAsync(Guid other, decimal first, decimal second)
    {
        var response = await _sales.PostJsonAsync("/api/sales/orders", new
        {
            customerId = _customer,
            orderDate = _sales.Today,
            warehouseId = _warehouse,
            lines = new[]
            {
                new { productId = _product, quantity = SalesHarness.Text(first), unitPrice = "100.00", discountPercent = "0" },
                new { productId = other, quantity = SalesHarness.Text(second), unitPrice = "100.00", discountPercent = "0" },
            },
        });
        Assert.True(response.StatusCode == HttpStatusCode.Created, await response.Content.ReadAsStringAsync(Ct));
        var order = await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
        var lines = order.GetProperty("lines");
        return (order.GetProperty("id").GetGuid(), lines[0].GetProperty("id").GetGuid(), lines[1].GetProperty("id").GetGuid());
    }

    private async Task<HttpResponseMessage> DeleteOrderAsync(Guid order)
    {
        using var request = new HttpRequestMessage(HttpMethod.Delete, $"/api/sales/orders/{order}");
        request.Headers.Add("X-XSRF-TOKEN", await BffHarness.XsrfTokenAsync(_sales.Client));
        return await _sales.Client.SendAsync(request, Ct);
    }

    private Task<HttpResponseMessage> SellAsync(Guid order, Guid line, decimal quantity, Guid? warehouse = null) =>
        _sales.PostJsonAsync(
            $"/api/sales/orders/{order}/invoice",
            new { issueDate = _sales.Today, warehouseId = warehouse, lines = new[] { new { orderLineId = line, quantity = SalesHarness.Text(quantity) } } });

    private async Task<Guid> SoldAsync(Guid order, Guid line, decimal quantity, Guid? warehouse = null)
    {
        var response = await SellAsync(order, line, quantity, warehouse);
        Assert.True(response.StatusCode == HttpStatusCode.Created, await response.Content.ReadAsStringAsync(Ct));
        return await IdOfAsync(response);
    }

    private async Task<object> InvoiceBodyAsync(Guid invoice, decimal quantity, Guid customer)
    {
        var read = await ReadAsync($"/api/sales/invoices/{invoice}");
        return new
        {
            customerId = customer,
            issueDate = read.GetProperty("issueDate").GetString(),
            warehouseId = read.GetProperty("warehouseId").GetGuid(),
            version = read.GetProperty("version").GetInt32(),
            lines = new[] { new { productId = _product, quantity = SalesHarness.Text(quantity), unitPrice = "100.00", discountPercent = "0" } },
        };
    }

    private async Task SaveInvoiceAsync(Guid invoice, decimal quantity)
    {
        var response = await _sales.PutJsonAsync($"/api/sales/invoices/{invoice}", await InvoiceBodyAsync(invoice, quantity, _customer));
        Assert.True(response.StatusCode == HttpStatusCode.OK, await response.Content.ReadAsStringAsync(Ct));
    }

    private Task<JsonElement> ReadOrderAsync(Guid order) => ReadAsync($"/api/sales/orders/{order}");

    private static decimal OpenOf(JsonElement order) => SalesHarness.Amount(order.GetProperty("lines")[0].GetProperty("openQuantity"));

    private static List<Guid> InvoiceIdsOf(JsonElement order) =>
        [.. order.GetProperty("invoices").EnumerateArray().Select(invoice => invoice.GetProperty("id").GetGuid())];

    private static async Task<Guid> IdOfAsync(HttpResponseMessage response) =>
        (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();

    private async Task<decimal> ReservedAsync(Guid warehouse)
    {
        var report = await ReadAsync($"/api/reporting/stock?asOf={_sales.Today}&warehouseId={warehouse}");
        var row = Assert.Single(report.GetProperty("rows").EnumerateArray(), row => row.GetProperty("productId").GetGuid() == _product);
        return SalesHarness.Amount(row.GetProperty("reserved"));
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

    private static async Task RefusedAsync(HttpResponseMessage response, HttpStatusCode status, string code)
    {
        var body = await response.Content.ReadAsStringAsync(Ct);
        Assert.True(response.StatusCode == status, $"expected {(int) status} {code}, got {(int) response.StatusCode}: {body}");
        Assert.Equal(code, await SalesHarness.CodeOf(response));
    }

    private async Task<long> InvoiceCountAsync(Guid order)
    {
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(_sales.Handler.OwnerConnectionString, Ct);
        return await TestDatabase.CountAsync(owner, $"SELECT count(*) FROM sales.invoices WHERE order_id = '{order}'", Ct);
    }

    /// <summary>The order's lock, held by the test on a connection of its own.</summary>
    private async Task<NpgsqlConnection> HoldAsync(Guid order)
    {
        var holder = await TestDatabase.OpenOwnerConnectionAsync(_sales.Handler.OwnerConnectionString, Ct);
        await TestDatabase.ExecuteAsync(holder, $"SELECT pg_advisory_lock(hashtext('{OrderLock.Key(order)}'))", Ct);
        return holder;
    }

    private static Task<int> ReleaseAsync(NpgsqlConnection holder, Guid order) =>
        TestDatabase.ExecuteAsync(holder, $"SELECT pg_advisory_unlock(hashtext('{OrderLock.Key(order)}'))", Ct);

    private static Task<long> WaitingAsync(NpgsqlConnection holder, Guid order, CancellationToken cancellationToken) =>
        TestDatabase.CountAsync(
            holder,
            $"SELECT count(*) FROM pg_locks WHERE locktype = 'advisory' AND objsubid = 1 AND objid = hashtext('{OrderLock.Key(order)}')::oid " +
            $"AND NOT granted AND {TestDatabase.InThisDatabase}",
            cancellationToken);

    /// <summary>The command waits while another holds the order's lock, and succeeds once it is free.</summary>
    private async Task WaitsAsync(Guid order, Func<Task<HttpResponseMessage>> send)
    {
        Task<HttpResponseMessage> request;
        await using (var holder = await HoldAsync(order))
        {
            request = send();
            var waiting = await Eventually.UntilAsync(
                token => WaitingAsync(holder, order, token),
                count => count > 0 || request.IsCompleted,
                "the command waiting for the order's lock",
                Ct);
            Assert.True(waiting > 0, "the command did not take the order's lock");
            await ReleaseAsync(holder, order);
        }

        var response = await request;
        Assert.True(response.IsSuccessStatusCode, $"{(int) response.StatusCode}: {await response.Content.ReadAsStringAsync(Ct)}");
    }
}
