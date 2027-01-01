using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ErpCore.IntegrationTests.Auth;
using ErpCore.IntegrationTests.Sales;
using Npgsql;
using static ErpCore.IntegrationTests.Auth.LocationScopeSetup;
using static ErpCore.IntegrationTests.Payments.RefundCompany;

namespace ErpCore.IntegrationTests.Payments;

/// <summary>
/// Money taken in advance on a customer order (decisions 80, 85, 94 and 95): how much may be taken, given back and undone, when, and what
/// it then keeps from changing in the order. An Azerbaijani company that pays no VAT sells 4 pieces at 25.00, so an order is worth 100.00.
/// </summary>
public sealed class OrderAdvanceTests(PostgresFixture postgres, RefundHost host)
    : IAsyncLifetime, IClassFixture<PostgresFixture>, IClassFixture<RefundHost>
{
    private const string AboveOpen = "payments.advance_above_open";

    private const string AboveHeld = "payments.exceeds_held";

    private const string Marked = "sales.order_marked";

    private const string Held = "sales.order_money_held";

    private const string Recorded = "sales.order_money_recorded";

    private SalesHarness _sales = null!;

    private Guid _shop;

    private Guid _customer;

    private Guid _product;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        await host.EnsureStartedAsync(postgres);
        _sales = SalesHarness.OnHost(host.Harness, "order-advance", "AZ", "AZN");
        await _sales.InitializeAsync();
        _shop = await _sales.CreateWarehouseAsync();
        _customer = await _sales.CreateCustomerAsync();
        _product = await _sales.CreateProductAsync(vatRate: "18");
        await _sales.TrackedAsync(() => _sales.ReceiveAsync(_shop, _product, 100m, 10m));
        await _sales.StopVatAsync("2026-01-01");
    }

    public async ValueTask DisposeAsync() => await _sales.DisposeAsync();

    [Fact]
    public async Task Money_is_taken_given_back_and_undone_and_each_row_is_booked_and_audited()
    {
        var order = await OrderAsync();
        Guid taken = default, givenBack = default, undoneGiveBack = default, undoneTake = default;

        await _sales.TrackedAsync(async () => taken = await _sales.TakenAsync(order, "60.00", "cash"));
        await AssertMoneyAsync(order, "60.00", "40.00");

        await _sales.TrackedAsync(async () => givenBack = await _sales.GivenBackAsync(order, "20.00", "card"));
        await AssertMoneyAsync(order, "40.00", "60.00");
        await RefusedAsync(_sales.UndoAdvanceAsync(taken), HttpStatusCode.Conflict, "payments.advance_in_use");

        await _sales.TrackedAsync(async () => undoneGiveBack = await UndoneAsync(givenBack));
        await _sales.TrackedAsync(async () => undoneTake = await UndoneAsync(taken));

        var money = await AssertMoneyAsync(order, "0.00", "100.00");
        Assert.Equal("AZN", Text(money, "currency"));
        Assert.Empty(money.GetProperty("applications").EnumerateArray());
        var rows = money.GetProperty("rows").EnumerateArray().ToList();
        Assert.Equal(
            [
                (undoneTake, "received", "cash", "-60.00", (Guid?)taken, null, "Typed twice"),
                (undoneGiveBack, "refund", "card", "20.00", givenBack, null, "Typed twice"),
                (givenBack, "refund", "card", "-20.00", null, undoneGiveBack, "Order cancelled"),
                (taken, "received", "cash", "60.00", null, (Guid?)undoneTake, (string?)null),
            ],
            rows.Select(row => (
                Id(row), Text(row, "kind")!, Text(row, "method")!, Text(row, "amount")!, IdOrNull(row, "reversesId"), IdOrNull(row, "reversedById"), Text(row, "reason"))));
        Assert.All(rows, row =>
        {
            Assert.Equal((order, _sales.Today), (row.GetProperty("orderId").GetGuid(), Text(row, "date")));
            Assert.False(string.IsNullOrEmpty(Text(row, "employeeName")));
        });
        Assert.All(rows, row => Assert.Equal(_shop, IdOrNull(row, "warehouseId")));

        foreach (var (source, id) in new[]
                 {
                     ("payments.advance", taken),
                     ("payments.advance_refund", givenBack),
                     ("payments.advance_reversal", undoneGiveBack),
                     ("payments.advance_reversal", undoneTake),
                 })
        {
            Assert.Equal(1, await CountAsync("ledger.journal_entries", $"source_type = '{source}' AND source_event_id = '{id}'"));
        }

        foreach (var (action, id) in new[]
                 {
                     ("advance.take", taken), ("advance.giveback", givenBack), ("advance.undo", undoneGiveBack), ("advance.undo", undoneTake),
                 })
        {
            var changes = Assert.Single(await StringsAsync(
                $"SELECT changes::text FROM audit.entries WHERE tenant_id = '{_sales.Tenant.Value}' AND entity_type = 'OrderAdvance' AND entity_id = '{id}' AND action = '{action}'"));
            Assert.Contains(order.ToString(), changes, StringComparison.Ordinal);
            Assert.DoesNotContain("Typed twice", changes, StringComparison.Ordinal);
            Assert.DoesNotContain("Order cancelled", changes, StringComparison.Ordinal);
        }

        await RefusedAsync(_sales.UndoAdvanceAsync(taken), HttpStatusCode.Conflict, "payments.already_reversed");
        await RefusedAsync(_sales.UndoAdvanceAsync(undoneTake), HttpStatusCode.UnprocessableEntity, "payments.not_reversible");
        await RefusedAsync(_sales.UndoAdvanceAsync(Guid.NewGuid()), HttpStatusCode.NotFound, "payments.advance_not_found");
        await RefusedAsync(_sales.UndoAdvanceAsync(taken, " "), HttpStatusCode.BadRequest, "payments.reason_invalid");
    }

    [Fact]
    public async Task No_more_is_taken_than_the_order_is_worth_nor_given_back_than_is_held_and_no_refusal_says_how_much()
    {
        var order = await OrderAsync();

        await RefusedWithoutAmountsAsync(_sales.TakeAsync(order, "100.01"), AboveOpen);
        await _sales.TakenAsync(order, "99.99");
        await RefusedWithoutAmountsAsync(_sales.TakeAsync(order, "0.02"), AboveOpen);
        await _sales.TakenAsync(order, "0.01");
        await AssertMoneyAsync(order, "100.00", "0.00");

        await RefusedWithoutAmountsAsync(_sales.GiveBackAsync(order, "100.01"), AboveHeld);
        await RefusedAsync(_sales.GiveBackAsync(order, "10.00", reason: null), HttpStatusCode.BadRequest, "payments.reason_invalid");
        await _sales.GivenBackAsync(order, "100.00");
        await RefusedWithoutAmountsAsync(_sales.GiveBackAsync(order, "0.01"), AboveHeld);

        static async Task RefusedWithoutAmountsAsync(Task<HttpResponseMessage> call, string code)
        {
            await RefusedAsync(call, HttpStatusCode.Conflict, code);
            var problem = await (await call).Content.ReadFromJsonAsync<JsonElement>(Ct);
            Assert.Equal("/amount", Assert.Single(problem.GetProperty("errors").EnumerateObject()).Name);
            Assert.DoesNotMatch("[0-9]", Text(problem, "detail")!);
            Assert.DoesNotMatch("[0-9]", problem.GetProperty("errors").GetProperty("/amount")[0].GetString()!);
        }
    }

    [Theory]
    [InlineData("cash")]
    [InlineData("card")]
    [InlineData("bank")]
    public async Task Money_on_an_order_is_dated_today_whatever_the_method(string method)
    {
        var order = await OrderAsync();

        await RefusedAsync(_sales.TakeAsync(order, "10.00", method, _sales.TodayPlus(-1)), HttpStatusCode.BadRequest, "payments.advance_date_today");
        await RefusedAsync(_sales.TakeAsync(order, "10.00", method, _sales.TodayPlus(1)), HttpStatusCode.BadRequest, "payments.date_future");
        var row = await CreatedAsync(_sales.TakeAsync(order, "10.00", method, _sales.Today));
        Assert.Equal(_sales.Today, Text(row, "date"));
    }

    [Fact]
    public async Task An_amount_with_one_mark_and_three_digits_is_refused_with_what_to_write_and_records_nothing()
    {
        var order = await OrderAsync();

        var taken = await SupplierPaymentCalls.ProblemAsync(_sales.TakeAsync(order, "1.250"), HttpStatusCode.BadRequest, "payments.amount_mark");
        Assert.Equal(("1.250", "1250", "1.25"), (Text(taken, "typed"), Text(taken, "whole"), Text(taken, "fraction")));

        // A fraction of three decimals is no amount of money, so only the whole one is offered.
        var given = await SupplierPaymentCalls.ProblemAsync(_sales.GiveBackAsync(order, "10,005"), HttpStatusCode.BadRequest, "payments.amount_mark");
        Assert.Equal(("10,005", "10005"), (Text(given, "typed"), Text(given, "whole")));
        Assert.False(given.TryGetProperty("fraction", out _));

        // The whole order is still open: neither refusal took anything.
        await _sales.TakenAsync(order, "100.00");
    }

    [Fact]
    public async Task Nothing_is_recorded_on_a_closed_day()
    {
        var order = await OrderAsync();
        var taken = await _sales.TakenAsync(order, "10.00");
        await OwnerAsync($"UPDATE identity.tenants SET closed_until = '{_sales.Today}' WHERE id = '{_sales.Tenant.Value}'");

        await RefusedAsync(_sales.TakeAsync(order, "10.00"), HttpStatusCode.BadRequest, "identity.period_closed");
        await RefusedAsync(_sales.TakeAsync(order, "10.00", date: _sales.TodayPlus(-1)), HttpStatusCode.BadRequest, "identity.period_closed");
        await RefusedAsync(_sales.GiveBackAsync(order, "10.00"), HttpStatusCode.BadRequest, "identity.period_closed");
        await RefusedAsync(_sales.UndoAdvanceAsync(taken), HttpStatusCode.BadRequest, "identity.period_closed");
        await AssertMoneyAsync(order, "10.00", "90.00");
    }

    [Fact]
    public async Task Goods_on_a_draft_invoice_still_allow_money_and_goods_on_a_posted_one_do_not()
    {
        var full = await OrderAsync();
        var draft = await _sales.SoldAsync(full, "4");
        await _sales.TakenAsync(full, "10.00");
        await _sales.TrackedAsync(() => _sales.PostAndReadAsync(draft));
        await RefusedAsync(_sales.TakeAsync(full, "0.01"), HttpStatusCode.Conflict, AboveOpen);

        // Half of the goods sold cheaper than ordered: the other half is still worth what the order says.
        var part = await OrderAsync();
        var cheaper = await _sales.SoldAsync(part, "2", "20.00");
        await _sales.TrackedAsync(() => _sales.PostAndReadAsync(cheaper));
        await AssertMoneyAsync(part, "0.00", "50.00");
        await RefusedAsync(_sales.TakeAsync(part, "50.01"), HttpStatusCode.Conflict, AboveOpen);
        await _sales.TakenAsync(part, "50.00");

        // An undone give-back raises what is held just as taking money does.
        var givenBack = await _sales.GivenBackAsync(part, "50.00");
        await _sales.TakenAsync(part, "0.01");
        await RefusedAsync(_sales.UndoAdvanceAsync(givenBack), HttpStatusCode.Conflict, AboveOpen);
    }

    [Fact]
    public async Task A_marked_order_takes_no_money_in_either_way()
    {
        var order = await OrderAsync();
        await _sales.TakenAsync(order, "10.00");
        var givenBack = await _sales.GivenBackAsync(order, "10.00");
        Assert.Equal(HttpStatusCode.OK, (await MarkAsync(order)).StatusCode);

        await RefusedAsync(_sales.TakeAsync(order, "10.00"), HttpStatusCode.Conflict, Marked);
        await RefusedAsync(_sales.UndoAdvanceAsync(givenBack), HttpStatusCode.Conflict, Marked);
        await AssertMoneyAsync(order, "0.00", "0.00");
    }

    [Fact]
    public async Task A_vat_payer_takes_no_money_and_still_gives_it_back()
    {
        var order = await OrderAsync();
        await _sales.TakenAsync(order, "30.00");
        await AssertMoneyAsync(order, "30.00", "70.00");
        await _sales.VatStatusAsync(_sales.Today, isPayer: true);

        // The screen offers the button on this figure alone.
        await AssertMoneyAsync(order, "30.00", "0.00");
        await RefusedAsync(_sales.TakeAsync(order, "10.00"), HttpStatusCode.Conflict, "payments.advance_vat_not_supported");
        var givenBack = await _sales.GivenBackAsync(order, "20.00");
        await RefusedAsync(_sales.UndoAdvanceAsync(givenBack), HttpStatusCode.Conflict, "payments.advance_vat_not_supported");
        await AssertMoneyAsync(order, "10.00", "0.00");
    }

    [Fact]
    public async Task Without_an_account_for_advances_no_money_comes_in_and_what_is_held_goes_back()
    {
        await using var polish = await OpenAsync(host, "advance-account");
        await polish.Sales.StopVatAsync("2026-01-01");
        var order = await polish.Sales.AdvanceOrderAsync(polish.Customer, polish.Shop, polish.Product, "4", "25.00");
        await RefusedAsync(polish.Sales.TakeAsync(order, "50.00"), HttpStatusCode.Conflict, "ledger.role_unmapped");

        await polish.Sales.MapAdvancesAsync();
        await polish.Sales.TrackedAsync(() => polish.Sales.TakenAsync(order, "50.00"));
        await OwnerAsync($"DELETE FROM ledger.account_roles WHERE role = 'customer_advances' AND tenant_id = '{polish.Sales.Tenant.Value}'");

        await RefusedAsync(polish.Sales.TakeAsync(order, "10.00"), HttpStatusCode.Conflict, "ledger.role_unmapped");
        var givenBack = Guid.Empty;
        await polish.Sales.TrackedAsync(async () => givenBack = await polish.Sales.GivenBackAsync(order, "20.00"));
        await RefusedAsync(polish.Sales.UndoAdvanceAsync(givenBack), HttpStatusCode.Conflict, "ledger.role_unmapped");
        Assert.Equal("30.00", Text(await polish.Sales.AdvancesAsync(order), "held"));
    }

    [Fact]
    public async Task An_order_without_a_warehouse_or_of_another_company_takes_no_money()
    {
        var unplaced = await _sales.AdvanceOrderAsync(_customer, null, _product);
        await RefusedAsync(_sales.TakeAsync(unplaced, "10.00"), HttpStatusCode.Conflict, "payments.order_warehouse_required");
        await AssertMoneyAsync(unplaced, "0.00", "0.00");

        var order = await OrderAsync();
        var taken = await _sales.TakenAsync(order, "10.00");
        await using var stranger = SalesHarness.OnHost(host.Harness, "advance-stranger", "AZ", "AZN");
        await stranger.InitializeAsync();
        await stranger.StopVatAsync("2026-01-01");
        foreach (var unknown in new[] { order, Guid.NewGuid() })
        {
            await RefusedAsync(stranger.TakeAsync(unknown, "10.00"), HttpStatusCode.NotFound, "payments.order_not_found");
            await RefusedAsync(stranger.GiveBackAsync(unknown, "10.00"), HttpStatusCode.NotFound, "payments.order_not_found");
            await RefusedAsync(stranger.Client.GetAsync(AdvanceCalls.PathOf(unknown), Ct), HttpStatusCode.NotFound, "payments.order_not_found");
        }

        await RefusedAsync(stranger.UndoAdvanceAsync(taken), HttpStatusCode.NotFound, "payments.advance_not_found");
    }

    [Fact]
    public async Task While_money_is_held_the_order_keeps_its_goods_and_from_the_first_row_its_customer_and_shop()
    {
        var (secondCustomer, secondShop) = (await _sales.CreateCustomerAsync("Beta", "2222222222"), await _sales.CreateWarehouseAsync("SECOND"));
        var order = await OrderAsync();
        await _sales.TakenAsync(order, "10.00");

        object Line(Guid product, string quantity = "4", string unitPrice = "25.00", string discountPercent = "0") =>
            new { productId = product, quantity, unitPrice, discountPercent };
        var service = await _sales.CreateProductAsync("S-1", "service", "18");
        foreach (var lines in new object[][]
                 {
                     [Line(_product), Line(service, "1")],
                     [Line(_product, quantity: "5")],
                     [Line(_product, quantity: "3")],
                     [Line(_product, unitPrice: "24.00")],
                     [Line(_product, discountPercent: "1")],
                     [Line(service)],
                 })
        {
            await RefusedAsync(EditAsync(order, ("lines", lines)), HttpStatusCode.Conflict, Held);
        }

        await RefusedAsync(EditAsync(order, ("customerId", secondCustomer)), HttpStatusCode.Conflict, Recorded);
        await RefusedAsync(EditAsync(order, ("warehouseId", secondShop)), HttpStatusCode.Conflict, Recorded);
        await RefusedAsync(DeleteAsync(order), HttpStatusCode.Conflict, Recorded);
        await RefusedAsync(MarkAsync(order), HttpStatusCode.Conflict, Held);
        Assert.Equal(HttpStatusCode.OK, (await EditAsync(order, ("comment", "Calls on Friday"))).StatusCode);

        // Given back, the goods are free again; the rows still name the customer and the shop.
        await _sales.GivenBackAsync(order, "10.00");
        Assert.Equal(HttpStatusCode.OK, (await EditAsync(order, ("lines", new[] { Line(_product, quantity: "5") }))).StatusCode);
        await RefusedAsync(EditAsync(order, ("customerId", secondCustomer)), HttpStatusCode.Conflict, Recorded);
        await RefusedAsync(EditAsync(order, ("warehouseId", secondShop)), HttpStatusCode.Conflict, Recorded);
        await RefusedAsync(DeleteAsync(order), HttpStatusCode.Conflict, Recorded);
        Assert.Equal(HttpStatusCode.OK, (await MarkAsync(order)).StatusCode);
    }

    [Fact]
    public async Task An_order_by_series_is_worth_the_series_still_open_and_keeps_them_while_money_is_held()
    {
        // No route ticks a product or switches the company on yet.
        var product = await _sales.CreateProductAsync("P-SERIES", vatRate: "18");
        await OwnerAsync(
            "INSERT INTO inventory.settings (id, tenant_id, allow_negative_stock, use_characteristics) "
            + $"VALUES ('{Guid.CreateVersion7()}', '{_sales.Tenant.Value}', false, true) ON CONFLICT (tenant_id) DO UPDATE SET use_characteristics = true");
        await OwnerAsync($"UPDATE catalog.products SET has_characteristics = true WHERE id = '{product}'");
        var (silver, black) = (await SeriesAsync("Silver"), await SeriesAsync("Black"));
        await CreatedAsync(_sales.PostJsonAsync(
            "/api/inventory/receipts",
            new { warehouseId = _shop, lines = new[] { new { productId = product, quantity = "2", unitCost = "4", characteristicId = black } } }));
        object Line(Guid series, string unitPrice) =>
            new { productId = product, quantity = "2", unitPrice, discountPercent = "0", characteristicId = series };
        var order = Id(await CreatedAsync(_sales.PostJsonAsync(
            "/api/sales/orders",
            new { customerId = _customer, orderDate = _sales.Today, warehouseId = _shop, lines = new[] { Line(silver, "10.00"), Line(black, "30.00") } })));
        await _sales.TakenAsync(order, "5.00");
        await AssertMoneyAsync(order, "5.00", "75.00");

        await RefusedAsync(
            EditAsync(order, ("lines", new[] { Line(black, "10.00"), Line(silver, "30.00") })), HttpStatusCode.Conflict, Held);
        Assert.Equal(
            HttpStatusCode.OK, (await EditAsync(order, ("lines", new[] { Line(silver, "10.00"), Line(black, "30.00") }))).StatusCode);

        // Black was sold at a price of neither line and used the 5.00: what is open is the silver one's 20.00.
        await _sales.PostAndReadAsync(Id(await CreatedAsync(_sales.SellAsync(_sales.Client, order, "2", "20.00", line: 1))));
        await AssertMoneyAsync(order, "0.00", "20.00");
        await RefusedAsync(_sales.TakeAsync(order, "20.01"), HttpStatusCode.Conflict, AboveOpen);

        async Task<Guid> SeriesAsync(string value) =>
            Id(await CreatedAsync(_sales.PostJsonAsync($"/api/catalog/products/{product}/characteristics", new { value })));
    }

    [Fact]
    public async Task Two_takes_at_once_never_hold_more_than_the_order_is_worth()
    {
        var order = await OrderAsync();

        var answers = await _sales.QueuedAsync(order, () => _sales.TakeAsync(order, "60.00"), () => _sales.TakeAsync(order, "60.00"));

        Assert.Equal(HttpStatusCode.Created, answers[0].StatusCode);
        await RefusedAsync(Task.FromResult(answers[1]), HttpStatusCode.Conflict, AboveOpen);
        await AssertMoneyAsync(order, "60.00", "40.00");
    }

    [Fact]
    public async Task Money_leaves_an_order_once_when_it_is_given_back_and_undone_at_once()
    {
        foreach (var undoFirst in new[] { false, true })
        {
            var order = await OrderAsync();
            var taken = await _sales.TakenAsync(order, "60.00");
            Func<Task<HttpResponseMessage>> giveBack = () => _sales.GiveBackAsync(order, "60.00");
            Func<Task<HttpResponseMessage>> undo = () => _sales.UndoAdvanceAsync(taken);

            var answers = undoFirst ? await _sales.QueuedAsync(order, undo, giveBack) : await _sales.QueuedAsync(order, giveBack, undo);

            Assert.Equal(HttpStatusCode.Created, answers[0].StatusCode);
            await RefusedAsync(Task.FromResult(answers[1]), HttpStatusCode.Conflict, undoFirst ? AboveHeld : "payments.advance_in_use");
            await AssertMoneyAsync(order, "0.00", "100.00");
        }
    }

    [Theory]
    [InlineData("delete", Recorded, "payments.order_not_found")]
    [InlineData("customer", Recorded, null)]
    [InlineData("lines", Held, AboveOpen)]
    [InlineData("mark", Held, Marked)]
    public async Task Money_taken_while_the_order_changes_never_ends_on_an_order_it_was_not_taken_for(string change, string changeRefusal, string? takeRefusal)
    {
        var other = await _sales.CreateCustomerAsync("Beta", "2222222222");
        foreach (var moneyFirst in new[] { true, false })
        {
            var order = await OrderAsync();
            var body = await BodyAsync(order);
            Func<Task<HttpResponseMessage>> take = () => _sales.TakeAsync(order, "60.00");
            Func<Task<HttpResponseMessage>> write = change switch
            {
                "delete" => () => DeleteAsync(order),
                "mark" => () => MarkAsync(order),
                "customer" => () => EditAsync(order, body, ("customerId", other)),
                _ => () => EditAsync(order, body, ("lines", new[] { new { productId = _product, quantity = "1", unitPrice = "25.00", discountPercent = "0" } })),
            };

            var answers = moneyFirst ? await _sales.QueuedAsync(order, take, write) : await _sales.QueuedAsync(order, write, take);

            Assert.True(answers[0].IsSuccessStatusCode, await answers[0].Content.ReadAsStringAsync(Ct));
            if ((moneyFirst ? changeRefusal : takeRefusal) is { } code)
            {
                Assert.Equal(code, await CodeAsync(answers[1]));
            }
            else
            {
                // The order had changed hands when the money came, so the row names its new customer.
                Assert.Equal(HttpStatusCode.Created, answers[1].StatusCode);
                Assert.Equal(1, await CountAsync("payments.order_advances", $"order_id = '{order}' AND customer_id = '{other}'"));
            }
        }
    }

    [Fact]
    public async Task An_order_that_moves_to_another_shop_while_a_limited_member_takes_money_is_not_found()
    {
        var secondShop = await _sales.CreateWarehouseAsync("SECOND");
        var order = await OrderAsync();
        var body = await BodyAsync(order);
        var seller = await MemberAsync(host.Harness, _sales.Client, "Sales");
        await RestrictAsync(host.Harness, seller.Email, _shop);

        var answers = await _sales.QueuedAsync(
            order, () => EditAsync(order, body, ("warehouseId", secondShop)), () => AdvanceCalls.TakeAsync(seller.Browser, order, "10.00"));

        Assert.Equal(HttpStatusCode.OK, answers[0].StatusCode);
        await RefusedAsync(Task.FromResult(answers[1]), HttpStatusCode.NotFound, "payments.order_not_found");
        await AssertMoneyAsync(order, "0.00", "100.00");
    }

    /// <summary>The till nobody named is the shop the order is in when the money is recorded, not the one it was in when the request came.</summary>
    [Theory]
    [InlineData("cash")]
    [InlineData("bank")]
    public async Task Money_of_an_order_that_moves_to_another_shop_meanwhile_goes_through_the_new_shop(string method)
    {
        var secondShop = await _sales.CreateWarehouseAsync("SECOND");
        var order = await OrderAsync();
        var body = await BodyAsync(order);

        var answers = await _sales.QueuedAsync(
            order,
            () => EditAsync(order, body, ("warehouseId", secondShop)),
            () => _sales.TakeAsync(order, "30.00", method),
            () => _sales.TakeAsync(order, "20.00", method, till: method == "cash" ? _shop : null),
            () => _sales.GiveBackAsync(order, "10.00", method));

        Assert.Equal(HttpStatusCode.OK, answers[0].StatusCode);
        Assert.All(answers[1..], answer => Assert.Equal(HttpStatusCode.Created, answer.StatusCode));
        var named = method == "cash" ? _shop : secondShop;
        Assert.Equal(
            [$"10.00 {secondShop} {secondShop}", $"20.00 {named} {secondShop}", $"30.00 {secondShop} {secondShop}"],
            await StringsAsync(
                "SELECT to_char(amount, 'FM990.00') || ' ' || warehouse_id || ' ' || order_warehouse_id "
                + $"FROM payments.order_advances WHERE order_id = '{order}' ORDER BY amount"));
    }

    /// <summary>The first money fixes the prices, so what passes only by the override is recorded then, once and without an amount.</summary>
    [Fact]
    public async Task The_first_money_an_override_holder_takes_below_the_lowest_price_leaves_one_entry()
    {
        // At 80 the order was allowed when it was saved: no list had a price. Then the list says 100.
        var order = await _sales.AdvanceOrderAsync(_customer, _shop, _product, "4", "80.00");
        await ListPriceAsync("100");
        Assert.Empty(await PriceEntriesAsync(order));

        await RefusedAsync(_sales.TakeAsync(order, "320.01"), HttpStatusCode.Conflict, AboveOpen);
        Assert.Empty(await PriceEntriesAsync(order));

        await _sales.TakenAsync(order, "10.00");
        var entry = Assert.Single(await PriceEntriesAsync(order));
        Assert.StartsWith("true below_floor ", entry, StringComparison.Ordinal);
        Assert.Contains("sales.price_below_minimum", entry, StringComparison.Ordinal);
        Assert.Contains("line 1", entry, StringComparison.Ordinal);
        Assert.Contains(_product.ToString(), entry, StringComparison.Ordinal);
        Assert.DoesNotContain("80", entry.Replace(_product.ToString(), string.Empty, StringComparison.Ordinal), StringComparison.Ordinal);

        // More money fixes nothing new. Once all of it went back, undoing that is a first money again.
        await _sales.TakenAsync(order, "10.00");
        var givenBack = await _sales.GivenBackAsync(order, "20.00");
        Assert.Single(await PriceEntriesAsync(order));
        await UndoneAsync(givenBack);
        Assert.Equal(2, (await PriceEntriesAsync(order)).Count);
    }

    /// <summary>As on a save, an override is measured against the limit of whoever wrote the order.</summary>
    [Fact]
    public async Task The_first_money_on_an_order_its_seller_could_write_at_that_price_leaves_no_entry()
    {
        await ListPriceAsync("100");
        var seller = await MemberAsync(host.Harness, _sales.Client, "Sales");
        var limited = await _sales.PutJsonAsync(
            $"/api/identity/members/{await MembershipAsync(_sales.Client, seller.Email)}/selling-limit", new { maxDiscountPercent = "10" });
        Assert.Equal(HttpStatusCode.NoContent, limited.StatusCode);
        var order = Id(await CreatedAsync(BffHarness.PostJsonAsync(
            seller.Browser,
            "/api/sales/orders",
            new
            {
                customerId = _customer,
                orderDate = _sales.Today,
                warehouseId = _shop,
                lines = new[] { new { productId = _product, quantity = "4", unitPrice = "95.00", discountPercent = "0" } },
            })));

        await _sales.TakenAsync(order, "10.00");

        Assert.Empty(await PriceEntriesAsync(order));
    }

    [Fact]
    public async Task The_first_money_checks_the_sellers_limit_and_the_order_then_keeps_its_prices()
    {
        // Written by the administrator five days ago at 80; the list says 100, and this seller may go down to 90.
        var order = await _sales.AdvanceOrderAsync(_customer, _shop, _product, "4", "80.00", _sales.TodayPlus(-5));
        var seller = await MemberAsync(host.Harness, _sales.Client, "Sales");
        var limited = await _sales.PutJsonAsync(
            $"/api/identity/members/{await MembershipAsync(_sales.Client, seller.Email)}/selling-limit", new { maxDiscountPercent = "10" });
        Assert.Equal(HttpStatusCode.NoContent, limited.StatusCode);

        await RefusedAsync(TakeAsync("10.00"), HttpStatusCode.Conflict, "sales.price_not_in_list");
        await ListPriceAsync("100");
        var refused = TakeAsync("10.00");
        await RefusedAsync(refused, HttpStatusCode.Conflict, "sales.price_below_minimum");
        var problem = await (await refused).Content.ReadFromJsonAsync<JsonElement>(Ct);
        Assert.Equal("/amount", Assert.Single(problem.GetProperty("errors").EnumerateObject()).Name);
        await RefusedAsync(_sales.SellAsync(seller.Browser, order, "1"), HttpStatusCode.Conflict, "sales.price_below_minimum");

        await _sales.TakenAsync(order, "10.00");
        await CreatedAsync(TakeAsync("10.00"));
        await CreatedAsync(_sales.SellAsync(seller.Browser, order, "1"));
        await RefusedAsync(_sales.SellAsync(seller.Browser, order, "1", "85.00"), HttpStatusCode.Conflict, "sales.price_below_minimum");

        Task<HttpResponseMessage> TakeAsync(string amount) => AdvanceCalls.TakeAsync(seller.Browser, order, amount);
    }

    [Fact]
    public async Task The_first_money_names_every_low_line_of_the_order_under_the_amount()
    {
        var other = await _sales.CreateProductAsync("P-2", vatRate: "18");
        await ListPriceAsync("100");
        await ListPriceAsync("50", other);
        var order = Id(await CreatedAsync(_sales.PostJsonAsync("/api/sales/orders", new
        {
            customerId = _customer,
            orderDate = _sales.Today,
            warehouseId = _shop,
            lines = new[]
            {
                new { productId = _product, quantity = "1", unitPrice = "80.00", discountPercent = "0" },
                new { productId = other, quantity = "1", unitPrice = "40.00", discountPercent = "0" },
            },
        })));
        var seller = await MemberAsync(host.Harness, _sales.Client, "Sales");
        var limited = await _sales.PutJsonAsync(
            $"/api/identity/members/{await MembershipAsync(_sales.Client, seller.Email)}/selling-limit", new { maxDiscountPercent = "10" });
        Assert.Equal(HttpStatusCode.NoContent, limited.StatusCode);

        var refused = AdvanceCalls.TakeAsync(seller.Browser, order, "10.00");

        await RefusedAsync(refused, HttpStatusCode.Conflict, "sales.price_below_minimum");
        var problem = await (await refused).Content.ReadFromJsonAsync<JsonElement>(Ct);
        Assert.Equal("/amount", Assert.Single(problem.GetProperty("errors").EnumerateObject()).Name);
        Assert.Equal(
            [(0, "P-1", "90"), (1, "P-2", "45")],
            problem.GetProperty("priceLines").EnumerateArray()
                .Select(line => (line.GetProperty("line").GetInt32(), Text(line, "productCode")!, Text(line, "lowestPrice")!)));
    }

    [Fact]
    public async Task Undoing_the_last_give_back_checks_the_limit_of_the_one_who_undoes_it()
    {
        // The order says 80 and the list 100; the accountant may undo money, but as a seller may go down to 90 only.
        await ListPriceAsync("100");
        var order = await _sales.AdvanceOrderAsync(_customer, _shop, _product, "4", "80.00");
        var accountant = await MemberAsync(host.Harness, _sales.Client, "Accountant");
        var limited = await _sales.PutJsonAsync(
            $"/api/identity/members/{await MembershipAsync(_sales.Client, accountant.Email)}/selling-limit", new { maxDiscountPercent = "10" });
        Assert.Equal(HttpStatusCode.NoContent, limited.StatusCode);
        await _sales.TakenAsync(order, "10.00");
        var givenBack = await _sales.GivenBackAsync(order, "10.00");

        await RefusedAsync(AdvanceCalls.UndoAdvanceAsync(accountant.Browser, givenBack), HttpStatusCode.Conflict, "sales.price_below_minimum");
        await UndoneAsync(givenBack);
    }

    /// <summary>The money is in the till whoever's order it is (decision 183 limits the cashier to that till, not to the order's shop).</summary>
    [Fact]
    public async Task A_tills_day_names_no_order_of_a_shop_the_member_is_not_limited_to()
    {
        var secondShop = await _sales.CreateWarehouseAsync("SECOND");
        var mine = await OrderAsync();
        var theirs = await _sales.AdvanceOrderAsync(_customer, secondShop, _product, "4", "25.00");
        Guid own = default, other = default;
        await _sales.TrackedAsync(async () => own = await _sales.TakenAsync(mine, "30.00", "cash", till: _shop));
        await _sales.TrackedAsync(async () => other = await _sales.TakenAsync(theirs, "20.00", "cash", till: _shop));
        var seller = await MemberAsync(host.Harness, _sales.Client, "Sales");
        await RestrictAsync(host.Harness, seller.Email, _shop);
        var path = $"/api/payments/day-totals?warehouseId={_shop}";

        var limited = await seller.Browser.GetFromJsonAsync<JsonElement>(path, Ct);
        var whole = await _sales.Client.GetFromJsonAsync<JsonElement>(path, Ct);

        Assert.Equal("50.00", limited.GetProperty("cash").GetProperty("in").GetString());
        Assert.Equal("20.00", Row(limited, other).GetProperty("amount").GetString());
        foreach (var name in new[] { "orderId", "orderNumber", "customerId" })
        {
            Assert.Equal(JsonValueKind.Null, Row(limited, other).GetProperty(name).ValueKind);
            Assert.Equal(Row(whole, own).GetProperty(name).GetString(), Row(limited, own).GetProperty(name).GetString());
        }

        Assert.Equal(theirs, Row(whole, other).GetProperty("orderId").GetGuid());
        Assert.NotNull(Row(whole, other).GetProperty("orderNumber").GetString());
        Assert.Equal(_customer, Row(whole, other).GetProperty("customerId").GetGuid());

        static JsonElement Row(JsonElement day, Guid id) =>
            Assert.Single(day.GetProperty("rows").EnumerateArray(), row => row.GetProperty("id").GetGuid() == id);
    }

    private Task<Guid> OrderAsync() => _sales.AdvanceOrderAsync(_customer, _shop, _product, "4", "25.00");

    private async Task<Guid> UndoneAsync(Guid row) => Id(await CreatedAsync(_sales.UndoAdvanceAsync(row)));

    private async Task<JsonElement> AssertMoneyAsync(Guid order, string held, string canTake)
    {
        var money = await _sales.AdvancesAsync(order);
        Assert.Equal((held, canTake), (Text(money, "held"), Text(money, "canTake")));
        return money;
    }

    private Task<HttpResponseMessage> MarkAsync(Guid order) => _sales.PostJsonAsync($"/api/sales/orders/{order}/mark-for-deletion", new { });

    private async Task<HttpResponseMessage> DeleteAsync(Guid order)
    {
        using var request = new HttpRequestMessage(HttpMethod.Delete, $"/api/sales/orders/{order}");
        request.Headers.Add("X-XSRF-TOKEN", await BffHarness.XsrfTokenAsync(_sales.Client));
        return await _sales.Client.SendAsync(request, Ct);
    }

    /// <summary>The order as the screen would send it back unchanged.</summary>
    private async Task<Dictionary<string, object?>> BodyAsync(Guid order)
    {
        var read = await _sales.Client.GetFromJsonAsync<JsonElement>($"/api/sales/orders/{order}", Ct);
        return new Dictionary<string, object?>
        {
            ["customerId"] = read.GetProperty("customerId").GetGuid(),
            ["orderDate"] = Text(read, "orderDate"),
            ["warehouseId"] = read.GetProperty("warehouseId").GetGuid(),
            ["version"] = read.GetProperty("version").GetInt32(),
            ["comment"] = Text(read, "comment"),
            ["lines"] = read.GetProperty("lines").EnumerateArray().Select(line => new
            {
                productId = line.GetProperty("productId").GetGuid(),
                quantity = Text(line, "quantity"),
                unitPrice = Text(line, "unitPrice"),
                discountPercent = Text(line, "discountPercent"),
            }).ToArray(),
        };
    }

    private async Task<HttpResponseMessage> EditAsync(Guid order, (string Field, object Value) change) =>
        await EditAsync(order, await BodyAsync(order), change);

    private Task<HttpResponseMessage> EditAsync(Guid order, Dictionary<string, object?> body, (string Field, object Value) change) =>
        _sales.PutJsonAsync($"/api/sales/orders/{order}", new Dictionary<string, object?>(body) { [change.Field] = change.Value });

    private async Task ListPriceAsync(string unitPrice, Guid? product = null)
    {
        var lists = await _sales.Client.GetFromJsonAsync<JsonElement>("/api/catalog/price-lists", Ct);
        var standard = Id(lists.EnumerateArray().Single(list => list.GetProperty("isDefault").GetBoolean()));
        var priced = await _sales.PutJsonAsync(
            $"/api/catalog/price-lists/{standard}/items", new { productId = product ?? _product, unitPrice, validFrom = _sales.Today });
        Assert.True(priced.IsSuccessStatusCode, await priced.Content.ReadAsStringAsync(Ct));
    }

    private Task<List<string>> PriceEntriesAsync(Guid order) => StringsAsync(
        "SELECT (user_id IS NOT NULL)::text || ' ' || action || ' ' || changes::text FROM audit.entries "
        + $"WHERE entity_type = 'sales.price_limit' AND entity_id = '{order}' AND tenant_id = '{_sales.Tenant.Value}' ORDER BY occurred_at, id");

    private static Guid Id(JsonElement element) => element.GetProperty("id").GetGuid();

    private static Guid? IdOrNull(JsonElement element, string name) =>
        element.GetProperty(name) is { ValueKind: JsonValueKind.String } value ? value.GetGuid() : null;

    private static string? Text(JsonElement element, string name) => element.TryGetProperty(name, out var value) ? value.GetString() : null;

    private Task<NpgsqlConnection> OpenOwnerAsync() => TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);

    private async Task OwnerAsync(string sql)
    {
        await using var owner = await OpenOwnerAsync();
        Assert.Equal(1, await TestDatabase.ExecuteAsync(owner, sql, Ct));
    }

    private async Task<long> CountAsync(string table, string where)
    {
        await using var owner = await OpenOwnerAsync();
        return await TestDatabase.CountAsync(owner, $"SELECT count(*) FROM {table} WHERE tenant_id = '{_sales.Tenant.Value}' AND {where}", Ct);
    }

    private async Task<List<string>> StringsAsync(string sql)
    {
        await using var owner = await OpenOwnerAsync();
        return await TestDatabase.StringsAsync(owner, sql, Ct);
    }
}
