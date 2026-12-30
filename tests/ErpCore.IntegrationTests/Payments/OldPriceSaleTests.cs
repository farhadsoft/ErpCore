using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ErpCore.IntegrationTests.Auth;
using ErpCore.IntegrationTests.Sales;
using ErpCore.SharedKernel;
using Npgsql;
using static ErpCore.IntegrationTests.Auth.LocationScopeSetup;
using static ErpCore.IntegrationTests.Payments.RefundCompany;

namespace ErpCore.IntegrationTests.Payments;

/// <summary>
/// Money taken on an order keeps the order's prices (decision 85): what it opens, what it does not, and the list of what was sold that way.
/// The list price is 100, the seller may go down to 90, and the administrator wrote the order five days ago at 80.
/// </summary>
public sealed class OldPriceSaleTests(PostgresFixture postgres, RefundHost host)
    : IAsyncLifetime, IClassFixture<PostgresFixture>, IClassFixture<RefundHost>
{
    private const string TooLow = "sales.price_below_minimum";

    private const string NotLower = "sales.today_price_not_lower";

    private const string ListPath = "/api/sales/old-price-sales";

    private SalesHarness _sales = null!;

    private Guid _shop;

    private Guid _customer;

    private Guid _product;

    private Member _seller = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        await host.EnsureStartedAsync(postgres);
        _sales = SalesHarness.OnHost(host.Harness, "old-price", "AZ", "AZN");
        await _sales.InitializeAsync();
        _shop = await _sales.CreateWarehouseAsync();
        _customer = await _sales.CreateCustomerAsync();
        _product = await _sales.CreateProductAsync(vatRate: "18");
        await _sales.TrackedAsync(() => _sales.ReceiveAsync(_shop, _product, 100m, 10m));
        await _sales.StopVatAsync("2026-01-01");
        Assert.Equal(HttpStatusCode.OK, (await _sales.PutJsonAsync("/api/catalog/price-settings", new { allowPastDates = true })).StatusCode);
        await PriceAsync(await StandardListAsync(), "100", "2026-01-01");
        _seller = await MemberAsync(host.Harness, _sales.Client, "Sales");
        await LimitAsync(new { maxDiscountPercent = "10" });
    }

    public async ValueTask DisposeAsync() => await _sales.DisposeAsync();

    [Fact]
    public async Task A_deposit_of_one_opens_the_orders_own_price_and_no_other()
    {
        var order = await OldOrderAsync();
        await RefusedAsync(SellAsync(order), HttpStatusCode.Conflict, TooLow);
        await _sales.TakenAsync(order, "1.00");

        foreach (var price in new[] { "0.00", "79.99", "85.00" })
        {
            await RefusedAsync(_sales.SellAsync(_seller.Browser, order, "1", price), HttpStatusCode.Conflict, TooLow);
        }

        await CreatedAsync(SellAsync(order));
    }

    [Fact]
    public async Task A_sale_at_the_older_price_is_listed_once_and_its_deposit_only_to_those_who_see_payments()
    {
        var order = await OldOrderAsync();
        await _sales.TakenAsync(order, "1.37");
        var invoice = await DraftAsync(order, "2");

        await PostedAsync(_seller.Browser, invoice);

        var row = Assert.Single(await ListAsync(_sales.Client));
        Assert.Equal(
            (order, invoice, _shop, _product, _sales.Today, 1),
            (Id(row, "orderId"), Id(row, "invoiceId"), Id(row, "warehouseId"), Id(row, "productId"), Text(row, "date"), row.GetProperty("lineNo").GetInt32()));
        Assert.Equal((2m, 80m, 0m, 90m, 1.37m), Prices(row));
        var seller = Id(await InvoiceAsync(invoice), "createdBy");
        Assert.Equal((seller, seller), (Id(row, "createdBy"), Id(row, "postedBy")));
        Assert.False(string.IsNullOrEmpty(Text(row, "invoiceNumber")));
        Assert.Equal((await InvoiceAsync(invoice)).GetProperty("postedAt").GetDateTimeOffset(), row.GetProperty("recordedAt").GetDateTimeOffset());

        Assert.Equal(HttpStatusCode.Forbidden, (await _seller.Browser.GetAsync(ListPath, Ct)).StatusCode);
        var hidden = Assert.Single(await ListAsync(await ControllerAsync()));
        Assert.Equal((90m, null), (Number(hidden, "lowestPrice"), Text(hidden, "deposit")));

        await using var owner = await OwnerAsync();
        var changes = Assert.Single(await TestDatabase.StringsAsync(
            owner, $"SELECT changes::text FROM audit.entries WHERE tenant_id = '{_sales.Tenant.Value}' AND entity_type = 'OldPriceSale'", Ct));
        Assert.DoesNotContain("1.37", changes, StringComparison.Ordinal);
        Assert.Contains("***", changes, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Once_the_money_is_given_back_only_someone_without_a_limit_posts_and_it_is_listed_by_the_sellers_limit()
    {
        var order = await OldOrderAsync();
        await _sales.TakenAsync(order, "1.00");
        var invoice = await DraftAsync(order, "1");
        await SavedAsync(EditAsync(invoice, Line("1", "80.00")));
        await _sales.GivenBackAsync(order, "1.00");

        await _sales.TrackedAsync(() => RefusedAsync(PostAsync(_seller.Browser, invoice), HttpStatusCode.Conflict, TooLow));
        Assert.Empty(await ListAsync(_sales.Client));

        await PostedAsync(_sales.Client, invoice);
        var row = Assert.Single(await ListAsync(_sales.Client));
        Assert.Equal((1m, 80m, 0m, 90m, 0m), Prices(row));
        Assert.Equal(Id(await OrderReadAsync(_sales.Client, order), "createdBy"), Id(row, "postedBy"));
        Assert.NotEqual(Id(row, "createdBy"), Id(row, "postedBy"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_draft_of_yesterday_is_dated_today_and_posted_at_the_orders_price_while_money_is_on_the_order(bool givenBack)
    {
        var order = await OldOrderAsync();
        await _sales.TakenAsync(order, "1.00");
        var invoice = await DraftAsync(order, "1");
        await AgeAsync(invoice, "updated_at = updated_at - interval '1 day', issue_date = issue_date - 1, sale_date = sale_date - 1");

        await RefusedAsync(EditAsync(invoice, Line("1", "79.00")), HttpStatusCode.Conflict, TooLow);
        await RefusedAsync(EditAsync(invoice, Line("5", "80.00")), HttpStatusCode.Conflict, TooLow);
        await SavedAsync(EditAsync(invoice, Line("1", "80.00")));

        if (givenBack)
        {
            await _sales.GivenBackAsync(order, "1.00");
            await _sales.TrackedAsync(() => RefusedAsync(PostAsync(_seller.Browser, invoice), HttpStatusCode.Conflict, TooLow));
        }
        else
        {
            await PostedAsync(_seller.Browser, invoice);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_draft_written_ahead_for_today_is_posted_at_the_orders_price_while_money_is_on_the_order(bool givenBack)
    {
        var order = await OldOrderAsync();
        await _sales.TakenAsync(order, "1.00");
        var invoice = await DraftAsync(order, "1");
        await AgeAsync(invoice, "updated_at = updated_at - interval '1 day'");

        if (givenBack)
        {
            await _sales.GivenBackAsync(order, "1.00");
            await _sales.TrackedAsync(() => RefusedAsync(PostAsync(_seller.Browser, invoice), HttpStatusCode.Conflict, TooLow));
        }
        else
        {
            await PostedAsync(_seller.Browser, invoice);
        }
    }

    [Fact]
    public async Task A_changed_draft_sells_no_more_at_the_orders_price_than_was_ordered()
    {
        var order = await OldOrderAsync();
        await _sales.TakenAsync(order, "1.00");
        var invoice = await DraftAsync(order, "3");

        await RefusedAsync(EditAsync(invoice, Line("3", "80.00"), Line("2", "80.00")), HttpStatusCode.Conflict, TooLow);
        await SavedAsync(EditAsync(invoice, Line("3", "80.00"), Line("1", "80.00")));
    }

    [Fact]
    public async Task A_price_the_administrator_gave_without_a_deposit_is_posted_by_a_seller_as_before()
    {
        var invoice = await _sales.SoldAsync(await OldOrderAsync(), "1");

        await PostedAsync(_seller.Browser, invoice);

        // Nothing limits its creator, so the list's own price is the measure.
        Assert.Equal((1m, 80m, 0m, 100m, 0m), Prices(Assert.Single(await ListAsync(_sales.Client))));
    }

    [Fact]
    public async Task An_order_of_today_and_a_price_that_is_not_the_orders_are_not_listed()
    {
        var today = await _sales.AdvanceOrderAsync(_customer, _shop, _product, "4", "80.00");
        await PostedAsync(_sales.Client, await _sales.SoldAsync(today, "1"));
        await PostedAsync(_sales.Client, await _sales.SoldAsync(await OldOrderAsync(), "1", "70.00"));

        Assert.Empty(await ListAsync(_sales.Client));
    }

    [Fact]
    public async Task A_posting_refused_for_lack_of_goods_leaves_no_row()
    {
        var order = await OldOrderAsync(quantity: "101");
        await _sales.TakenAsync(order, "1.00");
        var invoice = await DraftAsync(order, "101");

        await _sales.TrackedAsync(() => RefusedAsync(PostAsync(_seller.Browser, invoice), HttpStatusCode.Conflict, "inventory.insufficient_stock"));

        Assert.Empty(await ListAsync(_sales.Client));
    }

    [Fact]
    public async Task A_posting_that_fails_when_it_is_saved_leaves_no_row()
    {
        var invoice = await _sales.SoldAsync(await OldOrderAsync(), "1");
        await using var owner = await OwnerAsync();
        await TestDatabase.ExecuteAsync(
            owner,
            "CREATE FUNCTION sales.test_fail_posting() RETURNS trigger LANGUAGE plpgsql AS $$ BEGIN RAISE EXCEPTION 'test'; END $$; "
            + "CREATE CONSTRAINT TRIGGER test_fail_posting AFTER UPDATE ON sales.invoices DEFERRABLE INITIALLY DEFERRED FOR EACH ROW "
            + $"WHEN (NEW.id = '{invoice}') EXECUTE FUNCTION sales.test_fail_posting()",
            Ct);
        try
        {
            Assert.Equal(HttpStatusCode.InternalServerError, (await PostAsync(_sales.Client, invoice)).StatusCode);
            Assert.Empty(await ListAsync(_sales.Client));
        }
        finally
        {
            await TestDatabase.ExecuteAsync(owner, "DROP FUNCTION sales.test_fail_posting() CASCADE", Ct);
        }

        await PostedAsync(_sales.Client, invoice);
        Assert.Single(await ListAsync(_sales.Client));
    }

    [Fact]
    public async Task A_line_only_the_orders_money_let_through_is_listed_by_the_lowest_price_of_whoever_posts()
    {
        var senior = await MemberAsync(host.Harness, _sales.Client, "Sales");
        await LimitAsync(new { maxDiscountPercent = "25" }, senior);
        var order = await OldOrderAsync();
        await _sales.TakenAsync(order, "1.00");

        // The senior may give 75, so their own sale at the order's 80 is not listed.
        await PostedAsync(senior.Browser, Id(await CreatedAsync(_sales.SellAsync(senior.Browser, order, "1")), "id"));
        Assert.Empty(await ListAsync(_sales.Client));

        var invoice = Id(await CreatedAsync(_sales.SellAsync(senior.Browser, order, "1")), "id");
        await SavedAsync(EditAsync(invoice, Line("3", "80.00")));
        await PostedAsync(_seller.Browser, invoice);

        var row = Assert.Single(await ListAsync(_sales.Client));
        Assert.Equal((3m, 80m, 0m, 90m, 1m), Prices(row));
        Assert.NotEqual(Id(row, "createdBy"), Id(row, "postedBy"));
    }

    [Fact]
    public async Task The_customer_takes_todays_lower_price_and_the_rest_of_the_money_stays_held()
    {
        var order = await OldOrderAsync("100.00", discount: "1");
        await _sales.TakenAsync(order, "390.00");
        Assert.Null(await TodayPriceAsync(_seller.Browser, order));
        await RefusedAsync(AtTodayPriceAsync(order, "4"), HttpStatusCode.Conflict, NotLower);

        await PriceAsync(await StandardListAsync(), "95", _sales.Today);
        Assert.Equal(95m, await TodayPriceAsync(_seller.Browser, order));
        await RefusedAsync(AtTodayPriceAsync(order, "4", "95.00"), HttpStatusCode.BadRequest, "sales.lines_invalid");

        var invoice = await CreatedAsync(AtTodayPriceAsync(order, "4"));
        var line = Assert.Single(invoice.GetProperty("lines").EnumerateArray());
        Assert.Equal((95m, 0m), (Number(line, "unitPrice"), Number(line, "discountPercent")));
        Assert.Null(await TodayPriceAsync(_seller.Browser, order));

        await PostedAsync(_seller.Browser, Id(invoice, "id"));
        Assert.Equal("10.00", Text(await _sales.AdvancesAsync(order), "held"));
        Assert.Empty(await ListAsync(_sales.Client));
    }

    [Fact]
    public async Task Goods_sold_at_todays_price_keep_the_price_document_that_set_it_from_being_unposted()
    {
        const string Documents = "/api/catalog/price-setting/documents";
        var order = await OldOrderAsync("100.00");
        await _sales.TakenAsync(order, "1.00");
        var list = await StandardListAsync();
        var document = Id(
            await CreatedAsync(_sales.PostJsonAsync(Documents, new
            {
                documentDate = _sales.Today,
                zeroPricesOff = true,
                priceListIds = new[] { list },
                lines = new[] { new { productId = _product, cells = new[] { new { priceListId = list, newUnitPrice = "90" } } } },
            })),
            "id");
        await SavedAsync(_sales.PostJsonAsync($"{Documents}/{document}/post", new { }));

        // Raised to the seller's lowest price it is no price of the document.
        var own = Id(await CreatedAsync(_sales.PostJsonAsync("/api/catalog/price-lists", new { name = "Own", isDefault = false })), "id");
        await PriceAsync(own, "95", "2026-01-01");
        await LimitAsync(new { priceListId = own, maxDiscountPercent = "0" });
        var raised = Id(await CreatedAsync(AtTodayPriceAsync(order, "1")), "id");
        await using (var owner = await OwnerAsync())
        {
            Assert.Equal(1, await TestDatabase.CountAsync(
                owner, $"SELECT count(*) FROM sales.invoice_lines WHERE invoice_id = '{raised}' AND unit_price = 95 AND price_document_id IS NULL", Ct));
        }

        await LimitAsync(new { maxDiscountPercent = "10" });
        var invoice = Id(await CreatedAsync(AtTodayPriceAsync(order, "1")), "id");
        await PostedAsync(_seller.Browser, invoice);

        await RefusedAsync(
            _sales.PostJsonAsync($"{Documents}/{document}/unpost", new { }), HttpStatusCode.Conflict, "catalog.price_setting.in_use");
    }

    [Fact]
    public async Task A_seller_held_to_the_list_sells_at_the_orders_price_or_todays_and_at_no_typed_one()
    {
        var order = await OldOrderAsync("110.00");
        await _sales.TakenAsync(order, "1.00");
        _seller = await MemberAsync(host.Harness, _sales.Client, "Sales");

        await RefusedAsync(
            _sales.SellAsync(_seller.Browser, order, "1", "105.00"), HttpStatusCode.Conflict, "sales.price_change_not_allowed");
        var asOrdered = await CreatedAsync(SellAsync(order));
        var atToday = await CreatedAsync(AtTodayPriceAsync(order, "1"));

        Assert.Equal((110m, 100m), (PriceOf(asOrdered), PriceOf(atToday)));

        static decimal PriceOf(JsonElement invoice) => SalesHarness.Amount(invoice.GetProperty("lines")[0].GetProperty("unitPrice"));
    }

    [Fact]
    public async Task A_seller_held_to_the_list_moves_an_orders_invoice_to_no_other_list()
    {
        var order = await OldOrderAsync("110.00");
        await _sales.TakenAsync(order, "1.00");
        _seller = await MemberAsync(host.Harness, _sales.Client, "Sales");
        var invoice = await DraftAsync(order, "1");
        var cheap = Id(await CreatedAsync(_sales.PostJsonAsync("/api/catalog/price-lists", new { name = "Cheap", isDefault = false })), "id");
        await PriceAsync(cheap, "1", "2026-01-01");

        // Every line stays at the order's price, so there is no line to refuse: the list itself is.
        await RefusedAsync(
            EditAsync(invoice, cheap, Line("1", "110.00")), HttpStatusCode.Conflict, "sales.price_list_change_not_allowed");
        await SavedAsync(EditAsync(invoice, Line("1", "110.00")));
    }

    [Fact]
    public async Task Todays_price_is_offered_only_while_money_is_on_the_order()
    {
        var order = await OldOrderAsync("110.00");
        Assert.Null(await TodayPriceAsync(_sales.Client, order));
        await RefusedAsync(AtTodayPriceAsync(order, "1"), HttpStatusCode.Conflict, NotLower);

        await _sales.TakenAsync(order, "1.00");
        Assert.Equal(100m, await TodayPriceAsync(_sales.Client, order));

        await _sales.GivenBackAsync(order, "1.00");
        Assert.Null(await TodayPriceAsync(_sales.Client, order));
    }

    [Fact]
    public async Task The_orders_discount_counts_when_the_prices_are_compared()
    {
        // 110 less 10 % is 99, so the list's 100 is no better.
        var order = await OldOrderAsync("110.00", discount: "10");
        await _sales.TakenAsync(order, "1.00");

        Assert.Null(await TodayPriceAsync(_sales.Client, order));
    }

    [Fact]
    public async Task A_seller_is_offered_no_less_than_their_lowest_price()
    {
        var order = await OldOrderAsync("110.00");
        await _sales.TakenAsync(order, "1.00");
        var own = Id(await CreatedAsync(_sales.PostJsonAsync("/api/catalog/price-lists", new { name = "Own", isDefault = false })), "id");
        await PriceAsync(own, "105", "2026-01-01");
        await LimitAsync(new { priceListId = own, maxDiscountPercent = "0" });

        Assert.Equal(100m, await TodayPriceAsync(_sales.Client, order));
        Assert.Equal(105m, await TodayPriceAsync(_seller.Browser, order));
        var invoice = await CreatedAsync(AtTodayPriceAsync(order, "1"));
        Assert.Equal(105m, Number(invoice.GetProperty("lines")[0], "unitPrice"));
    }

    [Fact]
    public async Task The_orders_own_price_list_gives_todays_price()
    {
        var own = Id(await CreatedAsync(_sales.PostJsonAsync("/api/catalog/price-lists", new { name = "Wholesale", isDefault = false })), "id");
        await PriceAsync(own, "70", "2026-01-01");
        var order = await OldOrderAsync("110.00", list: own);
        await _sales.TakenAsync(order, "1.00");

        Assert.Equal(70m, await TodayPriceAsync(_sales.Client, order));
        Assert.Equal(90m, await TodayPriceAsync(_seller.Browser, order));
    }

    [Fact]
    public async Task The_list_is_bounded_by_date_page_and_the_members_shops()
    {
        var order = await OldOrderAsync();
        await PostedAsync(_sales.Client, await _sales.SoldAsync(order, "1", date: _sales.TodayPlus(-1)));
        await PostedAsync(_sales.Client, await _sales.SoldAsync(order, "2"));

        var rows = await ListAsync(_sales.Client);
        Assert.Equal([2m, 1m], rows.Select(row => Number(row, "quantity")));
        Assert.Equal(2m, Number(Assert.Single(await ListAsync(_sales.Client, $"?from={_sales.Today}")), "quantity"));
        Assert.Equal(1m, Number(Assert.Single(await ListAsync(_sales.Client, $"?to={_sales.TodayPlus(-1)}")), "quantity"));
        Assert.Equal(2m, Number(Assert.Single(await ListAsync(_sales.Client, "?limit=1")), "quantity"));
        Assert.Equal(1m, Number(Assert.Single(await ListAsync(_sales.Client, $"?cursor={Id(rows[0], "id")}")), "quantity"));

        Assert.Equal(2, (await ListAsync(await ControllerAsync(_shop))).Count);
        Assert.Empty(await ListAsync(await ControllerAsync(await _sales.CreateWarehouseAsync("SECOND"))));
    }

    [Fact]
    public async Task The_rows_are_append_only_and_another_company_sees_none()
    {
        await PostedAsync(_sales.Client, await _sales.SoldAsync(await OldOrderAsync(), "1"));

        await using (var app = await TestDatabase.OpenAppConnectionAsync(postgres.AppConnectionString, _sales.Tenant, Ct))
        {
            Assert.Equal(1, await TestDatabase.CountAsync(app, "SELECT count(*) FROM sales.old_price_sales", Ct));
            foreach (var statement in new[] { "UPDATE sales.old_price_sales SET deposit = 0", "DELETE FROM sales.old_price_sales" })
            {
                var failure = await Assert.ThrowsAsync<PostgresException>(() => TestDatabase.ExecuteAsync(app, statement, Ct));
                Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, failure.SqlState);
            }
        }

        await using (var owner = await OwnerAsync())
        {
            foreach (var statement in new[]
                     {
                         "UPDATE sales.old_price_sales SET deposit = 0",
                         "DELETE FROM sales.old_price_sales",
                         "TRUNCATE sales.old_price_sales",
                     })
            {
                var failure = await Assert.ThrowsAsync<PostgresException>(() => TestDatabase.ExecuteAsync(owner, statement, Ct));
                Assert.Equal(PostgresErrorCodes.RestrictViolation, failure.SqlState);
            }
        }

        await using var other = await TestDatabase.OpenAppConnectionAsync(postgres.AppConnectionString, TenantId.New(), Ct);
        Assert.Equal(0, await TestDatabase.CountAsync(other, "SELECT count(*) FROM sales.old_price_sales", Ct));
    }

    private async Task<Guid> OldOrderAsync(string unitPrice = "80.00", string quantity = "4", string discount = "0", Guid? list = null) =>
        Id(
            await CreatedAsync(_sales.PostJsonAsync("/api/sales/orders", new
            {
                customerId = _customer,
                orderDate = _sales.TodayPlus(-5),
                warehouseId = _shop,
                priceListId = list,
                lines = new[] { new { productId = _product, quantity, unitPrice, discountPercent = discount } },
            })),
            "id");

    private Task<HttpResponseMessage> SellAsync(Guid order) => _sales.SellAsync(_seller.Browser, order, "1");

    /// <summary>A member who may override prices but not read payments, limited to the shop when one is given.</summary>
    private async Task<HttpClient> ControllerAsync(Guid? shop = null)
    {
        var controller = await MemberAsync(host.Harness, _sales.Client, "Warehouse");
        await GrantAsync(host.Harness, _sales.Client, controller.Email, ["sales.price.override"]);
        if (shop is { } only)
        {
            await RestrictAsync(host.Harness, controller.Email, only);
        }

        return controller.Browser;
    }

    /// <summary>The seller's draft of the order at its own price.</summary>
    private async Task<Guid> DraftAsync(Guid order, string quantity) =>
        Id(await CreatedAsync(_sales.SellAsync(_seller.Browser, order, quantity)), "id");

    /// <summary>Makes a draft of today one of yesterday.</summary>
    private async Task AgeAsync(Guid invoice, string changes)
    {
        await using var owner = await OwnerAsync();
        Assert.Equal(1, await TestDatabase.ExecuteAsync(owner, $"UPDATE sales.invoices SET {changes} WHERE id = '{invoice}'", Ct));
    }

    /// <summary>The seller sells at today's price, naming a price as well when <paramref name="unitPrice"/> is given.</summary>
    private async Task<HttpResponseMessage> AtTodayPriceAsync(Guid order, string quantity, string? unitPrice = null)
    {
        var line = Id((await OrderReadAsync(_sales.Client, order)).GetProperty("lines")[0], "id");
        return await BffHarness.PostJsonAsync(
            _seller.Browser,
            $"/api/sales/orders/{order}/invoice",
            new { issueDate = _sales.Today, warehouseId = _shop, lines = new[] { new { orderLineId = line, quantity, unitPrice, useTodayPrice = true } } });
    }

    private object Line(string quantity, string unitPrice) => new { productId = _product, quantity, unitPrice, discountPercent = "0" };

    /// <summary>The seller saves their draft with today's date and these lines.</summary>
    private Task<HttpResponseMessage> EditAsync(Guid invoice, params object[] lines) => EditAsync(invoice, null, lines);

    private async Task<HttpResponseMessage> EditAsync(Guid invoice, Guid? list, params object[] lines) =>
        await BffHarness.PutJsonAsync(_seller.Browser, $"/api/sales/invoices/{invoice}", new
        {
            customerId = _customer,
            issueDate = _sales.Today,
            warehouseId = _shop,
            priceListId = list,
            version = (await InvoiceAsync(invoice)).GetProperty("version").GetInt32(),
            lines,
        });

    private static async Task SavedAsync(Task<HttpResponseMessage> request)
    {
        var response = await request;
        Assert.True(response.StatusCode == HttpStatusCode.OK, await response.Content.ReadAsStringAsync(Ct));
    }

    private static Task<HttpResponseMessage> PostAsync(HttpClient browser, Guid invoice) =>
        BffHarness.PostJsonAsync(browser, $"/api/sales/invoices/{invoice}/post", new { });

    private async Task PostedAsync(HttpClient browser, Guid invoice) =>
        await _sales.TrackedAsync(() => SavedAsync(PostAsync(browser, invoice)));

    private Task<JsonElement> InvoiceAsync(Guid invoice) => ReadAsync(_sales.Client, $"/api/sales/invoices/{invoice}");

    private static Task<JsonElement> OrderReadAsync(HttpClient browser, Guid order) => ReadAsync(browser, $"/api/sales/orders/{order}");

    private static async Task<decimal?> TodayPriceAsync(HttpClient browser, Guid order) =>
        Number((await OrderReadAsync(browser, order)).GetProperty("lines")[0], "todayPrice");

    private static async Task<List<JsonElement>> ListAsync(HttpClient browser, string query = "") =>
        [.. (await ReadAsync(browser, ListPath + query)).EnumerateArray()];

    private static async Task<JsonElement> ReadAsync(HttpClient browser, string path)
    {
        var response = await browser.GetAsync(path, Ct);
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync(Ct));
        return await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
    }

    private async Task LimitAsync(object limit, Member? member = null)
    {
        var saved = await _sales.PutJsonAsync(
            $"/api/identity/members/{await MembershipAsync(_sales.Client, (member ?? _seller).Email)}/selling-limit", limit);
        Assert.Equal(HttpStatusCode.NoContent, saved.StatusCode);
    }

    private async Task<Guid> StandardListAsync() => Id(
        (await ReadAsync(_sales.Client, "/api/catalog/price-lists")).EnumerateArray().Single(list => list.GetProperty("isDefault").GetBoolean()), "id");

    private async Task PriceAsync(Guid list, string unitPrice, string validFrom)
    {
        var priced = await _sales.PutJsonAsync($"/api/catalog/price-lists/{list}/items", new { productId = _product, unitPrice, validFrom });
        Assert.True(priced.IsSuccessStatusCode, await priced.Content.ReadAsStringAsync(Ct));
    }

    private Task<NpgsqlConnection> OwnerAsync() => TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);

    /// <summary>Quantity, price, discount, lowest price and deposit of a row.</summary>
    private static (decimal?, decimal?, decimal?, decimal?, decimal?) Prices(JsonElement row) =>
        (Number(row, "quantity"), Number(row, "unitPrice"), Number(row, "discountPercent"), Number(row, "lowestPrice"), Number(row, "deposit"));

    private static decimal? Number(JsonElement element, string name) =>
        Text(element, name) is { } text ? decimal.Parse(text, CultureInfo.InvariantCulture) : null;

    private static Guid Id(JsonElement element, string name) => element.GetProperty(name).GetGuid();

    private static string? Text(JsonElement element, string name) => element.TryGetProperty(name, out var value) ? value.GetString() : null;
}
