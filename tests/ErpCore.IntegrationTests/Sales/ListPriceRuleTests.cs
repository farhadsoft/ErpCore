using System.Net;
using System.Text.Json;
using ErpCore.IntegrationTests.Auth;

namespace ErpCore.IntegrationTests.Sales;

/// <summary>
/// A member without the right to change prices, and without a selling limit, sells at the price of the document's list and without a
/// discount (decision 36). One host per class, one company per case; the product costs 100 in the default list "Standard".
/// </summary>
public sealed class ListPriceRuleTests(PostgresFixture postgres, SharedHost host)
    : IAsyncLifetime, IClassFixture<PostgresFixture>, IClassFixture<SharedHost>
{
    private const string PriceChanged = "sales.price_change_not_allowed";

    private const string DiscountChanged = "sales.discount_change_not_allowed";

    private const string WrongDate = "sales.price_date_not_allowed";

    private const string NoPrice = "sales.price_not_in_list";

    private const string ListChanged = "sales.price_list_change_not_allowed";

    private const string NoList = "sales.price_list_missing";

    private SalesHarness _sales = null!;

    private HttpClient _seller = null!;

    private Guid _warehouse;

    private Guid _customer;

    private Guid _product;

    private Guid _standard;

    private string _standardName = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private HttpClient Admin => _sales.Client;

    private string Yesterday => _sales.TodayPlus(-1);

    public async ValueTask InitializeAsync()
    {
        _sales = SalesHarness.OnHost(await host.EnsureStartedAsync(postgres), "list-price");
        await _sales.InitializeAsync();
        _warehouse = await _sales.CreateWarehouseAsync();
        _customer = await _sales.CreateCustomerAsync();
        _product = await _sales.CreateProductAsync();
        Assert.Equal(HttpStatusCode.OK, (await _sales.PutJsonAsync("/api/catalog/price-settings", new { allowPastDates = true })).StatusCode);
        var standard = (await GetAsync("/api/catalog/price-lists")).EnumerateArray().Single(list => list.GetProperty("isDefault").GetBoolean());
        (_standard, _standardName) = (Id(standard), Text(standard, "name")!);
        await SetPriceAsync(_standard, _product, "100");
        _seller = await MemberAsync("Sales");
    }

    public async ValueTask DisposeAsync() => await _sales.DisposeAsync();

    [Theory]
    [InlineData("orders", false)]
    [InlineData("orders", true)]
    [InlineData("invoices", false)]
    [InlineData("invoices", true)]
    public async Task A_seller_sells_at_the_lists_price_and_without_a_discount(string kind, bool update)
    {
        foreach (var (unitPrice, discount, code) in new[]
                 {
                     ("100", "0", null),
                     ("99.99", "0", PriceChanged),
                     ("100.01", "0", PriceChanged),
                     ("0", "0", PriceChanged),
                     ("100", "0.01", DiscountChanged),
                 })
        {
            var id = update ? Id(await SavedAsync(Admin, kind, Body(kind, "500", list: _standard))) : (Guid?)null;
            var response = await SaveAsync(_seller, kind, id, Body(kind, unitPrice, discount, list: _standard));
            if (code is null)
            {
                await ReadAsync(response);
                continue;
            }

            var problem = await RefusedAsync(response, code);
            Assert.Equal([code == PriceChanged ? "/lines/0/unitPrice" : "/lines/0/discountPercent"], Fields(problem));
            Assert.Equal(("P-1", "Widget"), (Text(problem, "productCode"), Text(problem, "productName")));
            if (code == PriceChanged)
            {
                Assert.Equal((_standardName, "100"), (Text(problem, "listName"), Text(problem, "listPrice")));
            }

            if (id is { } unchanged)
            {
                Assert.Equal(500m, SalesHarness.Amount((await GetAsync($"/api/sales/{kind}/{unchanged}")).GetProperty("lines")[0].GetProperty("unitPrice")));
            }
        }
    }

    [Theory]
    [InlineData("orders")]
    [InlineData("invoices")]
    public async Task The_administrator_and_a_price_editor_set_any_price(string kind)
    {
        var editor = await MemberAsync("Sales", "Price editor");
        var other = await CreateListAsync("Other");
        foreach (var member in new[] { Admin, editor })
        {
            await SavedAsync(member, kind, Body(kind, "1", "50", date: Yesterday, list: other));
        }
    }

    [Theory]
    [InlineData("Accountant")]
    [InlineData("Cashier")]
    [InlineData("Shop manager")]
    public async Task No_other_starter_role_may_change_a_price(string role)
    {
        var member = await MemberAsync(role);

        await RefusedAsync(await SaveAsync(member, "invoices", null, Body("invoices", "99")), PriceChanged);
        await SavedAsync(member, "invoices", Body("invoices", "100"));
    }

    [Fact]
    public async Task A_selling_limit_decides_instead_of_the_right()
    {
        var limited = await MemberAsync("Sales");
        var limitedEditor = await MemberAsync("Sales", "Price editor");
        foreach (var member in new[] { limited, limitedEditor })
        {
            await LimitAsync(member, "10");
            await SavedAsync(member, "orders", Body("orders", "90"));
            await SavedAsync(member, "orders", Body("orders", "120"));
            await RefusedAsync(await SaveAsync(member, "orders", null, Body("orders", "89")), "sales.price_below_minimum");
        }
    }

    [Theory]
    [InlineData("orders")]
    [InlineData("invoices")]
    public async Task A_limited_seller_names_their_own_list_the_default_one_or_the_one_on_the_document(string kind)
    {
        var own = await CreateListAsync("Partners");
        var cheap = await CreateListAsync("Cheap");
        var limited = await MemberAsync("Sales");
        await LimitAsync(limited, "0", own);
        var other = await _sales.CreateCustomerAsync("Other", "2222222222");

        var problem = await RefusedAsync(await SaveAsync(limited, kind, null, Body(kind, "100", list: cheap)), ListChanged);
        Assert.Equal(["/priceListId"], Fields(problem));
        Assert.Equal("Partners", Text(problem, "listName"));
        await SavedAsync(limited, kind, Body(kind, "100", list: _standard));
        var mine = Id(await SavedAsync(limited, kind, Body(kind, "100", list: own)));
        await RefusedAsync(await SaveAsync(limited, kind, mine, Body(kind, "100", list: cheap)), ListChanged);

        // The list the administrator chose stands while the customer does.
        var saved = Id(await SavedAsync(Admin, kind, Body(kind, "100", list: cheap)));
        await ReadAsync(await SaveAsync(limited, kind, saved, Body(kind, "100", quantity: "3", list: cheap)));
        await RefusedAsync(await SaveAsync(limited, kind, saved, Body(kind, "100", list: cheap, customer: other)), ListChanged);
    }

    [Fact]
    public async Task A_limited_seller_leaves_no_cheap_list_for_a_colleague_held_to_it()
    {
        var cheap = await CreateListAsync("Cheap");
        await SetPriceAsync(cheap, _product, "1");
        var limited = await MemberAsync("Sales");
        await LimitAsync(limited, "0");

        var problem = await RefusedAsync(await SaveAsync(limited, "orders", null, Body("orders", "1", lines: 0, list: cheap)), ListChanged);
        Assert.Equal(_standardName, Text(problem, "listName"));

        var order = Id(await SavedAsync(limited, "orders", Body("orders", "1", lines: 0, list: _standard)));
        await RefusedAsync(await SaveAsync(limited, "orders", order, Body("orders", "1", lines: 0, list: cheap)), ListChanged);
        await RefusedAsync(await SaveAsync(_seller, "orders", order, Body("orders", "1", quantity: "5", list: cheap)), PriceChanged);
    }

    [Fact]
    public async Task A_limited_price_editor_names_any_list_and_a_limited_seller_without_any_list_to_use_names_none()
    {
        var cheap = await CreateListAsync("Cheap");
        var editor = await MemberAsync("Sales", "Price editor");
        var limited = await MemberAsync("Sales");
        await LimitAsync(editor, "0");
        await LimitAsync(limited, "0");
        await SavedAsync(editor, "orders", Body("orders", "100", list: cheap));

        await RemoveDefaultAsync();

        await RefusedAsync(await SaveAsync(limited, "orders", null, Body("orders", "100", lines: 0, list: cheap)), NoList);
    }

    [Theory]
    [InlineData("orders", "/orderDate")]
    [InlineData("invoices", "/issueDate")]
    public async Task A_new_line_needs_todays_date_and_a_kept_one_does_not(string kind, string field)
    {
        foreach (var date in new[] { Yesterday, _sales.TodayPlus(1) })
        {
            var problem = await RefusedAsync(await SaveAsync(_seller, kind, null, Body(kind, "100", date: date)), WrongDate);
            Assert.Equal([field], Fields(problem));
            Assert.Equal((_sales.Today, _sales.Today, date), (Text(problem, "from"), Text(problem, "to"), Text(problem, "date")));
        }

        var older = Id(await SavedAsync(Admin, kind, Body(kind, "50", date: Yesterday)));
        await ReadAsync(await SaveAsync(_seller, kind, older, Body(kind, "50", date: Yesterday)));
        await RefusedAsync(await SaveAsync(_seller, kind, older, Body(kind, "50", date: Yesterday, lines: 2)), WrongDate);
    }

    [Theory]
    [InlineData("orders")]
    [InlineData("invoices")]
    public async Task The_list_is_the_default_one_or_the_one_already_on_the_document(string kind)
    {
        var wholesale = await CreateListAsync("Partners");
        await SetPriceAsync(wholesale, _product, "70");
        var other = await _sales.CreateCustomerAsync("Other", "2222222222");

        var problem = await RefusedAsync(await SaveAsync(_seller, kind, null, Body(kind, "70", list: wholesale)), PriceChanged);
        Assert.Equal((_standardName, "100"), (Text(problem, "listName"), Text(problem, "listPrice")));

        // Even at the default list's own price: the document would carry a list the member may not choose.
        await RefusedAsync(await SaveAsync(_seller, kind, null, Body(kind, "100", list: wholesale)), PriceChanged);

        var saved = Id(await SavedAsync(Admin, kind, Body(kind, "70", list: wholesale)));
        await ReadAsync(await SaveAsync(_seller, kind, saved, Body(kind, "70", quantity: "3", list: wholesale)));
        await RefusedAsync(await SaveAsync(_seller, kind, saved, Body(kind, "70", quantity: "3", list: wholesale, customer: other)), PriceChanged);
        await ReadAsync(await SaveAsync(_seller, kind, saved, Body(kind, "100", quantity: "3", list: _standard, customer: other)));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task An_order_without_lines_takes_no_other_list(bool update)
    {
        var wholesale = await CreateListAsync("Partners");
        await SetPriceAsync(wholesale, _product, "70");
        var id = update ? Id(await SavedAsync(_seller, "orders", Body("orders", "100", list: _standard))) : (Guid?)null;

        var problem = await RefusedAsync(await SaveAsync(_seller, "orders", id, Body("orders", "70", lines: 0, list: wholesale)), ListChanged);

        Assert.Equal(["/priceListId"], Fields(problem));
        Assert.Equal(_standardName, Text(problem, "listName"));
        await ReadAsync(await SaveAsync(_seller, "orders", id, Body("orders", "100", lines: 0, list: _standard)));

        // The list the administrator put on the order stays usable, also while it has no lines.
        var partners = Id(await SavedAsync(Admin, "orders", Body("orders", "70", list: wholesale)));
        await ReadAsync(await SaveAsync(_seller, "orders", partners, Body("orders", "70", lines: 0, list: wholesale)));
        await ReadAsync(await SaveAsync(_seller, "orders", partners, Body("orders", "70", list: wholesale)));
    }

    [Fact]
    public async Task Without_a_default_list_an_order_without_lines_takes_none()
    {
        var wholesale = await CreateListAsync("Partners");
        await RemoveDefaultAsync();

        var problem = await RefusedAsync(await SaveAsync(_seller, "orders", null, Body("orders", "70", lines: 0, list: wholesale)), NoList);

        Assert.Equal(["/priceListId"], Fields(problem));
    }

    [Theory]
    [InlineData("orders")]
    [InlineData("invoices")]
    public async Task A_document_sent_without_a_list_gets_the_default_one_when_a_line_is_priced(string kind)
    {
        var saved = await SavedAsync(_seller, kind, Body(kind, "100"));
        Assert.Equal(_standard, saved.GetProperty("priceListId").GetGuid());

        // Written before price lists were used: nothing changed, nothing is added; a new line brings the list.
        var old = Id(await SavedAsync(Admin, kind, Body(kind, "50")));
        Assert.Equal(JsonValueKind.Null, (await ReadAsync(await SaveAsync(_seller, kind, old, Body(kind, "50")))).GetProperty("priceListId").ValueKind);
        await RefusedAsync(await SaveAsync(_seller, kind, old, Body(kind, "50", lines: 2)), PriceChanged);
        var changed = await ReadAsync(await SaveAsync(_seller, kind, old, Body(kind, "100", lines: 2)));
        Assert.Equal(_standard, changed.GetProperty("priceListId").GetGuid());
    }

    [Theory]
    [InlineData("orders")]
    [InlineData("invoices")]
    public async Task A_line_already_there_stays_while_nothing_about_its_sale_changes(string kind)
    {
        var other = await _sales.CreateCustomerAsync("Other", "2222222222");
        var saved = Id(await SavedAsync(Admin, kind, Body(kind, "50", "5", "5", list: _standard)));
        Dictionary<string, object?> Changed(string quantity = "5", int lines = 1, Guid? customer = null, string discount = "5") =>
            Body(kind, "50", discount, quantity, lines, list: _standard, customer: customer);

        await ReadAsync(await SaveAsync(_seller, kind, saved, Changed()));
        await RefusedAsync(await SaveAsync(_seller, kind, saved, Changed(quantity: "6")), PriceChanged);
        await RefusedAsync(await SaveAsync(_seller, kind, saved, Changed(customer: other)), PriceChanged);
        await RefusedAsync(await SaveAsync(_seller, kind, saved, Changed(discount: "4")), PriceChanged);
        Assert.Equal(["/lines/1/unitPrice"], Fields(await RefusedAsync(await SaveAsync(_seller, kind, saved, Changed(lines: 2)), PriceChanged)));
        await ReadAsync(await SaveAsync(_seller, kind, saved, Changed(quantity: "4")));

        // Another day is another sale.
        var older = Id(await SavedAsync(Admin, kind, Body(kind, "50", date: Yesterday, list: _standard)));
        await RefusedAsync(await SaveAsync(_seller, kind, older, Body(kind, "50", list: _standard)), PriceChanged);
    }

    [Theory]
    [InlineData("orders")]
    [InlineData("invoices")]
    public async Task Two_lines_of_one_product_at_one_price_are_both_kept(string kind)
    {
        var body = Body(kind, "50", list: _standard);
        body["lines"] = new[] { Line(_product, "50", quantity: "2"), Line(_product, "50", quantity: "5") };
        var saved = Id(await SavedAsync(Admin, kind, body));

        await ReadAsync(await SaveAsync(_seller, kind, saved, body));
        body["lines"] = new[] { Line(_product, "50", quantity: "5"), Line(_product, "50", quantity: "2") };
        await ReadAsync(await SaveAsync(_seller, kind, saved, body));
        body["lines"] = new[] { Line(_product, "50", quantity: "3"), Line(_product, "50", quantity: "5") };
        await RefusedAsync(await SaveAsync(_seller, kind, saved, body), PriceChanged);
    }

    [Theory]
    [InlineData("orders", false)]
    [InlineData("orders", true)]
    [InlineData("invoices", false)]
    [InlineData("invoices", true)]
    public async Task Every_wrong_line_is_named_in_one_answer(string kind, bool update)
    {
        var unpriced = await _sales.CreateProductAsync("P-2");
        var cheap = await _sales.CreateProductAsync("P-3");
        await SetPriceAsync(_standard, cheap, "20");
        var id = update ? Id(await SavedAsync(Admin, kind, Body(kind, "500", list: _standard))) : (Guid?)null;
        var body = Body(kind, "500", list: _standard);
        body["lines"] = new[] { Line(_product, "100"), Line(cheap, "20", "50"), Line(unpriced, "0"), Line(_product, "99.99") };

        var problem = await RefusedAsync(await SaveAsync(_seller, kind, id, body), DiscountChanged);

        Assert.Equal(["/lines/1/discountPercent", "/lines/2/unitPrice", "/lines/3/unitPrice"], Fields(problem));
        var lines = problem.GetProperty("priceLines").EnumerateArray().ToList();
        Assert.Equal(
            [(1, DiscountChanged, "P-3"), (2, NoPrice, "P-2"), (3, PriceChanged, "P-1")],
            lines.Select(line => (line.GetProperty("line").GetInt32(), Text(line, "code")!, Text(line, "productCode")!)));
        Assert.Equal((_standardName, _sales.Today), (Text(lines[1], "listName"), Text(lines[1], "on")));
    }

    [Fact]
    public async Task A_price_of_zero_is_sold_only_where_the_list_says_zero()
    {
        var free = await _sales.CreateProductAsync("P-2");
        var unpriced = await _sales.CreateProductAsync("P-3");
        await SetPriceAsync(_standard, free, "0");
        var body = Body("orders", "0");

        body["lines"] = new[] { Line(free, "0") };
        await SavedAsync(_seller, "orders", body);
        body["lines"] = new[] { Line(unpriced, "0") };
        await RefusedAsync(await SaveAsync(_seller, "orders", null, body), NoPrice);
    }

    [Theory]
    [InlineData("orders")]
    [InlineData("invoices")]
    public async Task A_company_without_a_price_list_leaves_the_seller_nothing_to_sell_at(string kind)
    {
        await RemoveDefaultAsync();

        foreach (var unitPrice in new[] { "100", "0" })
        {
            Assert.Equal(["/lines/0/unitPrice"], Fields(await RefusedAsync(await SaveAsync(_seller, kind, null, Body(kind, unitPrice)), NoList)));
        }

        await SavedAsync(Admin, kind, Body(kind, "50"));
    }

    [Fact]
    public async Task An_order_is_invoiced_at_its_own_price_and_not_at_one_the_seller_sends()
    {
        var order = await SavedAsync(Admin, "orders", Body("orders", "50", "5", "10", date: Yesterday));
        var line = Id(order.GetProperty("lines")[0]);

        await RefusedAsync(await InvoiceOrderAsync(new { orderLineId = line, quantity = "1", unitPrice = "49" }), PriceChanged);
        await RefusedAsync(await InvoiceOrderAsync(new { orderLineId = line, quantity = "1", discountPercent = "6" }), PriceChanged);
        var asOrdered = await ReadAsync(await InvoiceOrderAsync(new { orderLineId = line, quantity = "1" }));
        Assert.Equal(50m, SalesHarness.Amount(asOrdered.GetProperty("lines")[0].GetProperty("unitPrice")));

        // Saved again as it is; raising the quantity is a new sale.
        var draft = Id(asOrdered);
        await ReadAsync(await SaveAsync(_seller, "invoices", draft, Body("invoices", "50", "5")));
        await RefusedAsync(await SaveAsync(_seller, "invoices", draft, Body("invoices", "50", "5", "2")), PriceChanged);

        Task<HttpResponseMessage> InvoiceOrderAsync(object sold) => BffHarness.PostJsonAsync(
            _seller, $"/api/sales/orders/{Id(order)}/invoice", new { issueDate = _sales.Today, warehouseId = _warehouse, lines = new[] { sold } });
    }

    [Fact]
    public async Task The_form_is_told_which_prices_the_member_may_sell_at()
    {
        var editor = await MemberAsync("Sales", "Price editor");
        var limited = await MemberAsync("Sales", "Price editor");
        await LimitAsync(limited, "10");

        var own = await CreateListAsync("Partners");
        var listed = await MemberAsync("Sales");
        await LimitAsync(listed, "10", own);

        foreach (var (browser, rule, list) in new (HttpClient, string, Guid?)[]
                 {
                     (_seller, "list", _standard), (editor, "free", null), (limited, "limit", null), (listed, "limit", own), (Admin, "free", null),
                 })
        {
            var answer = await ReadAsync(await browser.GetAsync("/api/sales/price-rule", Ct));
            Assert.Equal(rule, Text(answer, "rule"));
            Assert.Equal(list?.ToString(), Text(answer, "priceListId"));
        }
    }

    [Fact]
    public async Task A_draft_is_posted_at_its_saved_price_after_the_list_went_up()
    {
        await _sales.TrackedAsync(() => _sales.ReceiveAsync(_warehouse, _product, 20m, 5.00m));
        var invoice = Id(await SavedAsync(_seller, "invoices", Body("invoices", "100")));
        await SetPriceAsync(_standard, _product, "120", _sales.Today);

        JsonElement posted = default;
        await _sales.TrackedAsync(async () => posted = await ReadAsync(await PostAsync(_seller, invoice)));

        Assert.Equal(100m, SalesHarness.Amount((await GetAsync($"/api/sales/invoices/{invoice}")).GetProperty("lines")[0].GetProperty("unitPrice")));
    }

    [Fact]
    public async Task An_accountant_still_lowers_a_price_by_a_credit_note()
    {
        await _sales.TrackedAsync(() => _sales.ReceiveAsync(_warehouse, _product, 20m, 5.00m));
        var invoice = Id(await SavedAsync(Admin, "invoices", Body("invoices", "100")));
        JsonElement posted = default;
        await _sales.TrackedAsync(async () => posted = await _sales.PostAndReadAsync(invoice));
        var accountant = await MemberAsync("Accountant");

        await ReadAsync(await BffHarness.PostJsonAsync(
            accountant,
            $"/api/sales/invoices/{invoice}/credit-notes",
            new { issueDate = _sales.Today, kind = "price", lines = new[] { new { invoiceLineId = Id(posted.GetProperty("lines")[0]), newUnitPrice = "80" } } }));
    }

    private readonly Dictionary<HttpClient, string> _emails = [];

    private async Task<HttpClient> MemberAsync(params string[] roles)
    {
        var email = $"seller-{Guid.NewGuid():N}@example.com";
        Assert.Equal(HttpStatusCode.Created, (await BffHarness.InviteAsync(Admin, email, roles)).StatusCode);
        var member = await LocationScopeSetup.AcceptAsync(_sales.Handler, email);
        _emails[member.Browser] = email;
        return member.Browser;
    }

    private async Task LimitAsync(HttpClient member, string percent, Guid? list = null)
    {
        var membership = await LocationScopeSetup.MembershipAsync(Admin, _emails[member]);
        var saved = await _sales.PutJsonAsync(
            $"/api/identity/members/{membership}/selling-limit", new { priceListId = list, maxDiscountPercent = percent });
        Assert.Equal(HttpStatusCode.NoContent, saved.StatusCode);
    }

    private async Task RemoveDefaultAsync()
    {
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(_sales.Handler.OwnerConnectionString, Ct);
        await TestDatabase.ExecuteAsync(owner, $"SELECT set_config('app.tenant_id', '{_sales.Tenant.Value}', false)", Ct);
        Assert.Equal(1, await TestDatabase.ExecuteAsync(owner, $"UPDATE catalog.price_lists SET is_default = false WHERE id = '{_standard}'", Ct));
    }

    private static string[] Fields(JsonElement problem) =>
        [.. problem.GetProperty("errors").EnumerateObject().Select(field => field.Name).Order(StringComparer.Ordinal)];

    private async Task<Guid> CreateListAsync(string name) =>
        Id(await ReadAsync(await _sales.PostJsonAsync("/api/catalog/price-lists", new { name, isDefault = false })));

    private async Task SetPriceAsync(Guid list, Guid product, string unitPrice, string validFrom = "2026-01-01") =>
        await ReadAsync(await _sales.PutJsonAsync($"/api/catalog/price-lists/{list}/items", new { productId = product, unitPrice, validFrom }));

    private static object Line(Guid product, string unitPrice, string discount = "0", string quantity = "1") =>
        new { productId = product, quantity, unitPrice, discountPercent = discount };

    private Dictionary<string, object?> Body(
        string kind,
        string unitPrice,
        string discount = "0",
        string quantity = "1",
        int lines = 1,
        string? date = null,
        Guid? list = null,
        Guid? customer = null) => new()
        {
            ["customerId"] = customer ?? _customer,
            [kind == "orders" ? "orderDate" : "issueDate"] = date ?? _sales.Today,
            ["warehouseId"] = _warehouse,
            ["priceListId"] = list,
            ["lines"] = Enumerable.Repeat(Line(_product, unitPrice, discount, quantity), lines).ToArray(),
        };

    /// <summary>Creates the document, or changes the one named with the version it has now.</summary>
    private async Task<HttpResponseMessage> SaveAsync(HttpClient browser, string kind, Guid? id, Dictionary<string, object?> body)
    {
        if (id is null)
        {
            return await BffHarness.PostJsonAsync(browser, $"/api/sales/{kind}", body);
        }

        var path = $"/api/sales/{kind}/{id}";
        body["version"] = (await GetAsync(path)).GetProperty("version").GetInt32();
        return await BffHarness.PutJsonAsync(browser, path, body);
    }

    private async Task<JsonElement> SavedAsync(HttpClient browser, string kind, Dictionary<string, object?> body) =>
        await ReadAsync(await SaveAsync(browser, kind, null, body));

    private static Task<HttpResponseMessage> PostAsync(HttpClient browser, Guid invoice) =>
        BffHarness.PostJsonAsync(browser, $"/api/sales/invoices/{invoice}/post", new { });

    private async Task<JsonElement> GetAsync(string path) => await ReadAsync(await Admin.GetAsync(path, Ct));

    private static Guid Id(JsonElement element) => element.GetProperty("id").GetGuid();

    private static string? Text(JsonElement element, string name) => element.GetProperty(name).GetString();

    private static async Task<JsonElement> ReadAsync(HttpResponseMessage response)
    {
        var body = await response.Content.ReadAsStringAsync(Ct);
        Assert.True(response.IsSuccessStatusCode, $"{(int)response.StatusCode} {body}");
        return body.Length == 0 ? default : JsonDocument.Parse(body).RootElement;
    }

    private static async Task<JsonElement> RefusedAsync(HttpResponseMessage response, string code)
    {
        var body = await response.Content.ReadAsStringAsync(Ct);
        Assert.True(response.StatusCode == HttpStatusCode.Conflict, $"expected 409 {code}: {(int)response.StatusCode} {body}");
        var problem = JsonDocument.Parse(body).RootElement;
        Assert.Equal(code, Text(problem, "code"));
        return problem;
    }
}
