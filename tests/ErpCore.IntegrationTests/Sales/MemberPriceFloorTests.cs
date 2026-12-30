using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ErpCore.Infrastructure.Tenancy;
using ErpCore.IntegrationTests.Auth;
using ErpCore.Modules.Sales.Domain;
using ErpCore.Modules.Sales.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace ErpCore.IntegrationTests.Sales;

/// <summary>
/// A member with a selling limit sells no lower than their own price list less their own discount, and only with today's date
/// (decisions 82 to 84). One host per class, one company per Fact; the product costs 100 in the default list and nothing in the others.
/// </summary>
public sealed class MemberPriceFloorTests(PostgresFixture postgres, SharedHost host)
    : IAsyncLifetime, IClassFixture<PostgresFixture>, IClassFixture<SharedHost>
{
    private const string TooLow = "sales.price_below_minimum";

    private const string WrongDate = "sales.price_date_not_allowed";

    private const string NoPrice = "sales.price_not_in_list";

    private SalesHarness _sales = null!;

    private Guid _warehouse;

    private Guid _customer;

    private Guid _product;

    private Guid _standard;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private HttpClient Admin => _sales.Client;

    private string Yesterday => _sales.TodayPlus(-1);

    public async ValueTask InitializeAsync()
    {
        _sales = SalesHarness.OnHost(await host.EnsureStartedAsync(postgres), "price-floor");
        await _sales.InitializeAsync();
        _warehouse = await _sales.CreateWarehouseAsync();
        _customer = await _sales.CreateCustomerAsync();
        _product = await _sales.CreateProductAsync();
        Assert.Equal(HttpStatusCode.OK, (await _sales.PutJsonAsync("/api/catalog/price-settings", new { allowPastDates = true })).StatusCode);
        _standard = Id((await GetAsync("/api/catalog/price-lists")).EnumerateArray().Single(list => list.GetProperty("isDefault").GetBoolean()));
        await SetPriceAsync(_standard, _product, "100");
    }

    public async ValueTask DisposeAsync() => await _sales.DisposeAsync();

    [Theory]
    [InlineData("orders", false)]
    [InlineData("orders", true)]
    [InlineData("invoices", false)]
    [InlineData("invoices", true)]
    public async Task Every_write_of_a_line_is_held_to_the_limit(string kind, bool update)
    {
        var member = await LimitedAsync("10");
        foreach (var (unitPrice, discount, field) in new[]
                 {
                     ("90", "0", null),
                     ("89.99", "0", "unitPrice"),
                     ("200", "55", null),
                     ("200", "55.01", "discountPercent"),
                     ("100", "10.004", null),
                     ("100", "10.005", "discountPercent"),
                 })
        {
            var id = update ? Id(await SavedAsync(Admin, kind, Body(kind, "500"))) : (Guid?)null;
            var response = await SaveAsync(member, kind, id, Body(kind, unitPrice, discount));
            if (field is null)
            {
                await ReadAsync(response);
                continue;
            }

            var problem = await RefusedAsync(response, TooLow);
            Assert.Equal($"/lines/0/{field}", Assert.Single(problem.GetProperty("errors").EnumerateObject()).Name);
            Assert.Equal(("P-1", "Widget", "90"), (Text(problem, "productCode"), Text(problem, "productName"), Text(problem, "lowestPrice")));
            if (id is { } unchanged)
            {
                Assert.Equal(500m, SalesHarness.Amount((await GetAsync($"/api/sales/{kind}/{unchanged}")).GetProperty("lines")[0].GetProperty("unitPrice")));
            }
        }
    }

    [Fact]
    public async Task The_second_line_and_a_service_are_checked_too()
    {
        var member = await LimitedAsync("10");
        var service = await _sales.CreateProductAsync("S-1", "service");
        await SetPriceAsync(_standard, service, "50");

        var problem = await RefusedAsync(
            await SaveAsync(member, "orders", null, Order([Line(_product, "90"), Line(service, "44.99")])),
            TooLow);

        Assert.Equal("/lines/1/unitPrice", Assert.Single(problem.GetProperty("errors").EnumerateObject()).Name);
        Assert.Equal("45", Text(problem, "lowestPrice"));
        Assert.False(problem.TryGetProperty("priceLines", out _));
    }

    [Theory]
    [InlineData("orders", false)]
    [InlineData("orders", true)]
    [InlineData("invoices", false)]
    [InlineData("invoices", true)]
    public async Task Every_wrong_line_is_named_in_one_answer(string kind, bool update)
    {
        var member = await LimitedAsync("10");
        var unpriced = await _sales.CreateProductAsync("P-2");
        var cheap = await _sales.CreateProductAsync("P-3");
        await SetPriceAsync(_standard, cheap, "20");
        var id = update ? Id(await SavedAsync(Admin, kind, Body(kind, "500"))) : (Guid?)null;
        var body = Body(kind, "500");
        body["lines"] = new object[] { Line(_product, "95"), Line(cheap, "20", "50"), Line(unpriced, "7"), Line(_product, "89.99") };

        var problem = await RefusedAsync(await SaveAsync(member, kind, id, body), TooLow);

        Assert.Equal(
            ["/lines/1/discountPercent", "/lines/2/productId", "/lines/3/unitPrice"],
            problem.GetProperty("errors").EnumerateObject().Select(field => field.Name).Order(StringComparer.Ordinal));
        Assert.Equal(("P-3", "18"), (Text(problem, "productCode"), Text(problem, "lowestPrice")));
        var lines = problem.GetProperty("priceLines").EnumerateArray().ToList();
        Assert.Equal(
            [(1, TooLow, "P-3"), (2, NoPrice, "P-2"), (3, TooLow, "P-1")],
            lines.Select(line => (line.GetProperty("line").GetInt32(), Text(line, "code")!, Text(line, "productCode")!)));
        Assert.Equal(("18", "90"), (Text(lines[0], "lowestPrice"), Text(lines[2], "lowestPrice")));
        Assert.Equal((await ListNameAsync(_standard), _sales.Today), (Text(lines[1], "listName"), Text(lines[1], "on")));
    }

    [Fact]
    public async Task The_members_own_list_counts_not_the_documents_and_not_another_members()
    {
        var retail = await CreateListAsync("Retail");
        var cheap = await CreateListAsync("Cheap");
        await SetPriceAsync(retail, _product, "80");
        await SetPriceAsync(cheap, _product, "20");
        var first = await LimitedAsync("10", retail);
        var second = await LimitedAsync("50", retail);

        // The limited members may not choose this list themselves; the administrator put it on the order.
        var order = Id(await SavedAsync(Admin, "orders", Body("orders", "20", list: cheap)));
        await RefusedAsync(await SaveAsync(first, "orders", order, Body("orders", "71.99", list: cheap)), TooLow);
        await ReadAsync(await SaveAsync(first, "orders", order, Body("orders", "72", list: cheap)));
        await RefusedAsync(await SaveAsync(second, "orders", order, Body("orders", "39.99", list: cheap)), TooLow);
        await ReadAsync(await SaveAsync(second, "orders", order, Body("orders", "40", list: cheap)));
    }

    [Theory]
    [InlineData("no discount given")]
    [InlineData("not in the list")]
    [InlineData("priced later")]
    [InlineData("list gone")]
    [InlineData("other currency")]
    public async Task Without_a_price_in_the_members_list_the_default_list_counts(string reason)
    {
        // The other currency's price would pass 60, so only the default list refuses it.
        var list = await CreateListAsync("Retail");
        if (reason == "priced later")
        {
            await SetPriceAsync(list, _product, "10", _sales.TodayPlus(1));
        }
        else if (reason == "other currency")
        {
            await SetPriceAsync(list, _product, "10");
        }

        var none = reason == "no discount given";
        var member = await LimitedAsync(none ? null : "10", none ? null : list);
        if (reason is "list gone" or "other currency")
        {
            await using var owner = await OwnerAsync();
            Assert.Equal(1, await TestDatabase.ExecuteAsync(
                owner,
                reason == "list gone"
                    ? $"UPDATE identity.membership_selling_limits SET price_list_id = gen_random_uuid() WHERE tenant_id = '{_sales.Tenant.Value}'"
                    : $"UPDATE catalog.price_lists SET currency = 'EUR' WHERE id = '{list}'",
                Ct));
        }

        var lowest = none ? "100" : "90";
        Assert.Equal(lowest, Text(await RefusedAsync(await SaveAsync(member, "orders", null, Body("orders", "60", list: _standard)), TooLow), "lowestPrice"));
        await SavedAsync(member, "orders", Body("orders", lowest, list: _standard));
    }

    [Fact]
    public async Task A_product_without_any_price_is_sold_only_by_override_and_a_price_of_zero_allows_zero()
    {
        var member = await LimitedAsync("10");
        var unpriced = await _sales.CreateProductAsync("P-2");
        var free = await _sales.CreateProductAsync("P-3");
        await SetPriceAsync(_standard, free, "0");

        var problem = await RefusedAsync(await SaveAsync(member, "orders", null, Order([Line(unpriced, "1000")])), NoPrice);
        Assert.Equal("P-2", Text(problem, "productCode"));
        Assert.Equal(await ListNameAsync(_standard), Text(problem, "listName"));
        Assert.Equal(_sales.Today, Text(problem, "on"));
        var own = await CreateListAsync("Retail");
        var listed = await RefusedAsync(
            await SaveAsync(await LimitedAsync("10", own), "orders", null, Order([Line(unpriced, "1000")])), NoPrice);
        Assert.Equal("Retail", Text(listed, "listName"));
        Assert.Equal("/lines/0/productId", Assert.Single(problem.GetProperty("errors").EnumerateObject()).Name);
        await SavedAsync(member, "orders", Order([Line(free, "0")]));

        // There is nothing to be below, so the override leaves no entry.
        Assert.Empty(await EntriesAsync(Id(await SavedAsync(Admin, "orders", Order([Line(unpriced, "1")])))));
    }

    [Theory]
    [InlineData("orders", "/orderDate")]
    [InlineData("invoices", "/issueDate")]
    public async Task A_limited_member_sells_only_today(string kind, string field)
    {
        var member = await LimitedAsync("10");
        var drafted = Id(await SavedAsync(Admin, kind, Body(kind, "500")));
        foreach (var id in new Guid?[] { null, drafted })
        {
            foreach (var day in new[] { -1, 1 })
            {
                var problem = await RefusedAsync(await SaveAsync(member, kind, id, Body(kind, "500", date: _sales.TodayPlus(day))), WrongDate);
                Assert.Equal(field, Assert.Single(problem.GetProperty("errors").EnumerateObject()).Name);
                Assert.Equal(_sales.Today, Text(problem, "from"));
                Assert.Equal(_sales.Today, Text(problem, "to"));
                Assert.Equal(_sales.TodayPlus(day), Text(problem, "date"));
            }
        }

        // The date is answered before the price.
        await RefusedAsync(await SaveAsync(member, kind, null, Body(kind, "1", date: Yesterday)), WrongDate);
    }

    [Theory]
    [InlineData("orders")]
    [InlineData("invoices")]
    public async Task A_price_editor_without_a_limit_sells_at_any_price_and_date_and_leaves_no_entry(string kind)
    {
        var email = $"editor-{Guid.NewGuid():N}@example.com";
        Assert.Equal(HttpStatusCode.Created, (await BffHarness.InviteAsync(Admin, email, ["Sales", "Price editor"])).StatusCode);
        var member = (await LocationScopeSetup.AcceptAsync(_sales.Handler, email)).Browser;

        var saved = Id(await SavedAsync(member, kind, Body(kind, "1", date: Yesterday)));
        await ReadAsync(await SaveAsync(member, kind, saved, Body(kind, "2", date: Yesterday)));

        Assert.Empty(await EntriesAsync(saved));
    }

    [Theory]
    [InlineData("orders")]
    [InlineData("invoices")]
    public async Task An_override_passes_and_writes_one_entry_per_save_without_an_amount(string kind)
    {
        Assert.Empty(await EntriesAsync(Id(await SavedAsync(Admin, kind, Body(kind, "100")))));

        var saved = Id(await SavedAsync(Admin, kind, Body(kind, "61.5", quantity: "7", lines: 2)));
        var entry = Assert.Single(await EntriesAsync(saved));
        Assert.StartsWith("true below_floor ", entry, StringComparison.Ordinal);
        Assert.Contains("line 1", entry, StringComparison.Ordinal);
        Assert.Contains("line 2", entry, StringComparison.Ordinal);
        Assert.Contains(_product.ToString(), entry, StringComparison.Ordinal);
        Assert.Contains(TooLow, entry, StringComparison.Ordinal);
        Assert.DoesNotContain("61.5", entry, StringComparison.Ordinal);
        Assert.DoesNotContain("Widget", entry, StringComparison.Ordinal);

        // Saved again unchanged: nothing new was let through. Another low price: a second entry.
        await ReadAsync(await SaveAsync(Admin, kind, saved, Body(kind, "61.5", quantity: "7", lines: 2)));
        Assert.Single(await EntriesAsync(saved));
        await ReadAsync(await SaveAsync(Admin, kind, saved, Body(kind, "60")));
        Assert.Equal(2, (await EntriesAsync(saved)).Count);
    }

    [Fact]
    public async Task An_override_is_measured_against_the_limit_of_the_member_who_wrote_the_document()
    {
        var member = await LimitedAsync("10");
        var first = Id(await SavedAsync(member, "orders", Body("orders", "95")));
        var second = Id(await SavedAsync(member, "orders", Body("orders", "95")));

        await ReadAsync(await SaveAsync(Admin, "orders", first, Body("orders", "90")));
        await ReadAsync(await SaveAsync(Admin, "orders", second, Body("orders", "89.99")));

        Assert.Empty(await EntriesAsync(first));
        Assert.Single(await EntriesAsync(second));
    }

    [Theory]
    [InlineData("orders")]
    [InlineData("invoices")]
    public async Task A_change_of_another_members_document_is_recorded_under_the_one_who_made_it(string kind)
    {
        var member = await LimitedAsync("10");
        var admins = Assert.Single(await ActorsAsync(Id(await SavedAsync(Admin, kind, Body(kind, "100")))));
        var document = Id(await SavedAsync(member, kind, Body(kind, "95")));
        var creator = Assert.Single(await ActorsAsync(document));
        Assert.NotEqual(admins, creator);

        // The creator's access is no longer cached, so this save reads it again.
        _sales.Handler.Clock.Advance(TimeSpan.FromMinutes(2));
        var from = _sales.Handler.Clock.UtcNow;
        await ReadAsync(await SaveAsync(Admin, kind, document, Body(kind, "60")));

        Assert.Single(await EntriesAsync(document));
        Assert.Equal(admins, Assert.Single(await ActorsAsync(document, from)));
    }

    [Fact]
    public async Task A_limit_left_from_before_full_access_neither_hides_a_low_price_nor_names_the_list()
    {
        var member = await LocationScopeSetup.MemberAsync(_sales.Handler, Admin, "Sales");
        var membership = await LocationScopeSetup.MembershipAsync(Admin, member.Email);
        var list = await CreateListAsync("Old");
        var limit = new { priceListId = list, maxDiscountPercent = "50" };
        Assert.Equal(HttpStatusCode.NoContent, (await _sales.PutJsonAsync($"/api/identity/members/{membership}/selling-limit", limit)).StatusCode);
        var before = await SavedAsync(member.Browser, "orders", Body("orders", "95"));
        Assert.Equal(list, before.GetProperty("priceListId").GetGuid());
        var limited = Id(before);
        await ReadAsync(await SaveAsync(Admin, "orders", limited, Body("orders", "60")));
        Assert.Empty(await EntriesAsync(limited));

        var role = "Admin";
        var promoted = await _sales.PutJsonAsync($"/api/identity/members/{membership}/roles", new { roles = new[] { role } });
        Assert.Equal(HttpStatusCode.NoContent, promoted.StatusCode);

        var after = await SavedAsync(member.Browser, "orders", Body("orders", "60"));
        Assert.Equal(JsonValueKind.Null, after.GetProperty("priceListId").ValueKind);
        Assert.Single(await EntriesAsync(Id(after)));
    }

    [Fact]
    public async Task An_order_written_ahead_for_today_meets_todays_price()
    {
        var member = await LimitedAsync("10");
        var low = await WrittenYesterdayAsync("orders", "50");
        var fair = await WrittenYesterdayAsync("orders", "90");

        await RefusedAsync(await InvoiceOrderAsync(member, low, _sales.Today), TooLow);

        // Neither saving it unchanged nor marking and unmarking it makes the price today's.
        await RefusedAsync(await SaveAsync(member, "orders", low, Body("orders", "50")), TooLow);
        await ReadAsync(await BffHarness.PostJsonAsync(member, $"/api/sales/orders/{low}/mark-for-deletion", new { }));
        await ReadAsync(await BffHarness.PostJsonAsync(member, $"/api/sales/orders/{low}/unmark-for-deletion", new { }));

        await RefusedAsync(await InvoiceOrderAsync(member, low, _sales.Today), TooLow);
        await ReadAsync(await InvoiceOrderAsync(member, fair, _sales.Today));

        // Saved again today by somebody who may, it is today's.
        await ReadAsync(await SaveAsync(Admin, "orders", low, Body("orders", "50")));
        await ReadAsync(await InvoiceOrderAsync(member, low, _sales.Today));
    }

    [Fact]
    public async Task A_draft_written_ahead_for_today_meets_todays_price_when_it_is_posted()
    {
        await _sales.TrackedAsync(() => _sales.ReceiveAsync(_warehouse, _product, 20m, 5.00m));
        var member = await LimitedAsync("10");
        var low = await WrittenYesterdayAsync("invoices", "50");
        var fair = await WrittenYesterdayAsync("invoices", "90");
        var free = await WrittenYesterdayAsync("invoices", "50");

        await RefusedAsync(await PostAsync(member, low), TooLow);
        await RefusedAsync(await SaveAsync(member, "invoices", low, Body("invoices", "50")), TooLow);
        Assert.Equal("draft", Text(await GetAsync($"/api/sales/invoices/{low}"), "status"));
        await _sales.TrackedAsync(async () => await ReadAsync(await PostAsync(member, fair)));

        // An administrator is not held to it, and a save of theirs today makes the price today's.
        await _sales.TrackedAsync(async () => await ReadAsync(await PostAsync(Admin, free)));
        await ReadAsync(await SaveAsync(Admin, "invoices", low, Body("invoices", "50")));
        await _sales.TrackedAsync(async () => await ReadAsync(await PostAsync(member, low)));
    }

    [Theory]
    [InlineData("orders", "invoice")]
    [InlineData("invoices", "post")]
    public async Task A_document_changed_since_it_was_read_is_named_before_its_low_price(string kind, string action)
    {
        var member = await LimitedAsync("10");
        var path = $"/api/sales/{kind}/{await WrittenYesterdayAsync(kind, "50")}";
        var version = (await GetAsync(path)).GetProperty("version").GetInt32();

        Task<HttpResponseMessage> SendAsync(int seen) =>
            BffHarness.PostJsonAsync(member, $"{path}/{action}", new { version = seen, issueDate = _sales.Today, warehouseId = _warehouse });

        await RefusedAsync(await SendAsync(version - 1), "sales.stale_version");
        await RefusedAsync(await SendAsync(version), TooLow);
    }

    [Theory]
    [InlineData("orders", "orders")]
    [InlineData("invoices", "invoices")]
    public async Task A_save_that_fails_at_its_commit_leaves_no_entry(string kind, string table)
    {
        var trigger = $"fail_{Guid.NewGuid():N}";
        await using var owner = await OwnerAsync();
        await TestDatabase.ExecuteAsync(
            owner,
            $"CREATE FUNCTION sales.{trigger}() RETURNS trigger LANGUAGE plpgsql AS $$ BEGIN RAISE EXCEPTION 'test'; END $$; "
            + $"CREATE CONSTRAINT TRIGGER {trigger} AFTER INSERT ON sales.{table} DEFERRABLE INITIALLY DEFERRED FOR EACH ROW "
            + $"WHEN (NEW.tenant_id = '{_sales.Tenant.Value}') EXECUTE FUNCTION sales.{trigger}()",
            Ct);
        try
        {
            Assert.Equal(HttpStatusCode.InternalServerError, (await SaveAsync(Admin, kind, null, Body(kind, "50"))).StatusCode);
        }
        finally
        {
            await TestDatabase.ExecuteAsync(owner, $"DROP TRIGGER {trigger} ON sales.{table}; DROP FUNCTION sales.{trigger}()", Ct);
        }

        Assert.Equal(0L, await TestDatabase.CountAsync(owner, $"SELECT count(*) FROM audit.entries WHERE entity_type = 'sales.price_limit' AND tenant_id = '{_sales.Tenant.Value}'", Ct));

        // The same save without the fault does write one, or the zero above would prove nothing.
        Assert.Single(await EntriesAsync(Id(await SavedAsync(Admin, kind, Body(kind, "50")))));
    }

    [Theory]
    [InlineData("orders")]
    [InlineData("invoices")]
    public async Task A_line_already_there_stays_while_nothing_about_its_sale_changes(string kind)
    {
        var member = await LimitedAsync("10");
        var other = await _sales.CreateCustomerAsync("Other", "2222222222");
        var saved = Id(await SavedAsync(Admin, kind, Body(kind, "50", quantity: "5")));

        await ReadAsync(await SaveAsync(member, kind, saved, Body(kind, "50", quantity: "5")));
        await RefusedAsync(await SaveAsync(member, kind, saved, Body(kind, "50", quantity: "6")), TooLow);
        await RefusedAsync(await SaveAsync(member, kind, saved, Body(kind, "50", quantity: "5", lines: 2)), TooLow);
        await RefusedAsync(await SaveAsync(member, kind, saved, Body(kind, "50", quantity: "5", customer: other)), TooLow);
        await RefusedAsync(await SaveAsync(member, kind, saved, Body(kind, "50", quantity: "5", list: _standard)), TooLow);
        await ReadAsync(await SaveAsync(member, kind, saved, Body(kind, "50", quantity: "4")));

        // Yesterday's document: unchanged it may be saved, moved to today its price is asked again.
        var older = Id(await SavedAsync(Admin, kind, Body(kind, "50", date: Yesterday)));
        await ReadAsync(await SaveAsync(member, kind, older, Body(kind, "50", date: Yesterday)));
        await RefusedAsync(await SaveAsync(member, kind, older, Body(kind, "50")), TooLow);
    }

    [Fact]
    public async Task An_invoice_from_todays_order_keeps_its_prices_and_from_an_older_one_meets_todays()
    {
        var member = await LimitedAsync("10");
        await SetPriceAsync(_standard, _product, "200", _sales.Today);
        var today = Id(await SavedAsync(Admin, "orders", Body("orders", "50")));
        var older = Id(await SavedAsync(Admin, "orders", Body("orders", "150", date: Yesterday)));
        var dear = Id(await SavedAsync(Admin, "orders", Body("orders", "180", date: Yesterday)));

        await RefusedAsync(await InvoiceOrderAsync(member, today, Yesterday), WrongDate);
        await RefusedAsync(await InvoiceOrderAsync(member, dear, Yesterday), WrongDate);
        Assert.Equal("180", Text(await RefusedAsync(await InvoiceOrderAsync(member, older, _sales.Today), TooLow), "lowestPrice"));
        await ReadAsync(await InvoiceOrderAsync(member, today, _sales.Today));
        await ReadAsync(await InvoiceOrderAsync(member, dear, _sales.Today));

        // Nobody else is held to it.
        await ReadAsync(await InvoiceOrderAsync(Admin, older, Yesterday));
    }

    [Fact]
    public async Task A_limited_member_posts_todays_invoice_only_and_its_price_is_not_asked_again()
    {
        await _sales.TrackedAsync(() => _sales.ReceiveAsync(_warehouse, _product, 20m, 5.00m));
        var member = await LimitedAsync("10");
        var older = Id(await SavedAsync(Admin, "invoices", Body("invoices", "500", date: Yesterday)));
        var today = Id(await SavedAsync(Admin, "invoices", Body("invoices", "50")));

        await RefusedAsync(await PostAsync(member, older), WrongDate);
        Assert.Equal("draft", Text(await GetAsync($"/api/sales/invoices/{older}"), "status"));
        await _sales.TrackedAsync(async () => await ReadAsync(await PostAsync(Admin, older)));
        await _sales.TrackedAsync(async () => await ReadAsync(await PostAsync(member, today)));
    }

    [Fact]
    public async Task A_price_credit_note_meets_the_price_of_the_invoices_day_and_a_return_meets_none()
    {
        await _sales.TrackedAsync(() => _sales.ReceiveAsync(_warehouse, _product, 20m, 5.00m));
        await SetPriceAsync(_standard, _product, "200", _sales.Today);
        var member = await LimitedAsync("10", role: "Accountant");
        var (invoice, line) = await PostedAsync("120");
        var (low, lowLine) = await PostedAsync("50");

        var problem = await RefusedAsync(await CreditAsync(member, invoice, line, "89.99"), TooLow);
        Assert.Equal("/lines/0/newUnitPrice", Assert.Single(problem.GetProperty("errors").EnumerateObject()).Name);
        Assert.Equal("90", Text(problem, "lowestPrice"));

        // Yesterday's date is no obstacle, neither to the draft nor to its posting.
        var note = Id(await ReadAsync(await CreditAsync(member, invoice, line, "90")));
        await _sales.TrackedAsync(async () => await ReadAsync(await PostAsync(member, note)));
        await ReadAsync(await CreditAsync(member, low, lowLine, null));

        var overridden = Id(await ReadAsync(await CreditAsync(Admin, low, lowLine, "40")));
        Assert.Single(await EntriesAsync(overridden));
    }

    [Fact]
    public async Task Every_low_line_of_a_price_credit_note_is_named_by_its_place_in_the_note()
    {
        await _sales.TrackedAsync(() => _sales.ReceiveAsync(_warehouse, _product, 20m, 5.00m));
        var service = await _sales.CreateProductAsync("S-1", "service");
        await SetPriceAsync(_standard, service, "50");
        var member = await LimitedAsync("10", role: "Accountant");
        var body = Body("invoices", "120", date: Yesterday);
        body["lines"] = new[] { Line(_product, "120"), Line(service, "60") };
        var invoice = Id(await SavedAsync(Admin, "invoices", body));
        JsonElement posted = default;
        await _sales.TrackedAsync(async () => posted = await _sales.PostAndReadAsync(invoice));
        var goods = Id(posted.GetProperty("lines")[0]);
        var work = Id(posted.GetProperty("lines")[1]);

        // The invoice's second line is sent first.
        var problem = await RefusedAsync(
            await BffHarness.PostJsonAsync(member, $"/api/sales/invoices/{invoice}/credit-notes", new
            {
                issueDate = Yesterday,
                kind = "price",
                lines = new[] { new { invoiceLineId = work, newUnitPrice = "44.99" }, new { invoiceLineId = goods, newUnitPrice = "89.99" } },
            }),
            TooLow);

        Assert.Equal(
            ["/lines/0/newUnitPrice", "/lines/1/newUnitPrice"],
            problem.GetProperty("errors").EnumerateObject().Select(field => field.Name).Order(StringComparer.Ordinal));
        Assert.Equal(
            [(0, "S-1", "45"), (1, "P-1", "90")],
            problem.GetProperty("priceLines").EnumerateArray()
                .Select(line => (line.GetProperty("line").GetInt32(), Text(line, "productCode")!, Text(line, "lowestPrice")!)));
    }

    [Fact]
    public async Task A_save_without_a_user_is_refused()
    {
        await using var scope = _sales.Handler.Factory.Services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<TenantContext>();
        context.Current = _sales.Tenant;
        context.UserId = null;

        var result = await scope.ServiceProvider.GetRequiredService<PriceFloorCheck>().CheckAsync(
            new PriceFloorRequest([new PricedLine(_product, 1m, 1m, 0m)], [], DateOnly.Parse(_sales.Today, System.Globalization.CultureInfo.InvariantCulture), null, "/orderDate"),
            Ct);

        Assert.Equal("sales.actor_required", result.Error?.Code);
        await using var owner = await OwnerAsync();
        Assert.Equal(0L, await TestDatabase.CountAsync(owner, $"SELECT count(*) FROM sales.orders WHERE tenant_id = '{_sales.Tenant.Value}'", Ct));
    }

    [Theory]
    [InlineData("orders")]
    [InlineData("invoices")]
    public async Task A_new_document_starts_with_the_members_list_and_a_change_may_clear_it(string kind)
    {
        var retail = await CreateListAsync("Retail");
        var member = await LimitedAsync("10", retail);

        var saved = await SavedAsync(member, kind, Body(kind, "100"));
        Assert.Equal(retail, saved.GetProperty("priceListId").GetGuid());
        Assert.Equal(_standard, (await SavedAsync(member, kind, Body(kind, "100", list: _standard))).GetProperty("priceListId").GetGuid());
        Assert.Equal(JsonValueKind.Null, (await ReadAsync(await SaveAsync(member, kind, Id(saved), Body(kind, "100")))).GetProperty("priceListId").ValueKind);
        Assert.Equal(JsonValueKind.Null, (await SavedAsync(Admin, kind, Body(kind, "100"))).GetProperty("priceListId").ValueKind);
        Assert.Equal(JsonValueKind.Null, (await SavedAsync(await LimitedAsync("10"), kind, Body(kind, "100"))).GetProperty("priceListId").ValueKind);
    }

    [Fact]
    public async Task The_lookup_names_the_lowest_price_that_a_save_then_accepts()
    {
        var retail = await CreateListAsync("Retail");
        var empty = await CreateListAsync("Empty");
        var unpriced = await _sales.CreateProductAsync("P-2");
        await SetPriceAsync(retail, _product, "9.9999");
        var member = await LimitedAsync("33.33", retail);
        var path = $"/api/sales/price-lists/{empty}/prices?on={_sales.TodayPlus(-30)}&productId={_product}&productId={unpriced}";

        var answer = await ReadAsync(await member.GetAsync(path, Ct));
        Assert.True(answer.GetProperty("limited").GetBoolean());
        Assert.Equal(0, answer.GetProperty("prices").GetArrayLength());
        var lowest = Assert.Single(answer.GetProperty("lowestPrices").EnumerateArray());
        Assert.Equal((_product, "6.667"), (lowest.GetProperty("productId").GetGuid(), Text(lowest, "lowestPrice")));

        await SavedAsync(member, "orders", Body("orders", "6.667"));
        await RefusedAsync(await SaveAsync(member, "orders", null, Body("orders", "6.6669")), TooLow);

        var free = await ReadAsync(await Admin.GetAsync(path, Ct));
        Assert.False(free.GetProperty("limited").GetBoolean());
        Assert.Equal(0, free.GetProperty("lowestPrices").GetArrayLength());
    }

    [Fact]
    public async Task A_preview_is_not_refused() =>
        await ReadAsync(await BffHarness.PostJsonAsync(await LimitedAsync("10"), "/api/sales/invoices/preview", Body("invoices", "1", date: Yesterday)));

    [Fact]
    public async Task The_stock_check_of_a_limited_members_short_draft_of_yesterday_refuses_the_date_as_posting_does()
    {
        var older = Id(await SavedAsync(Admin, "invoices", Body("invoices", "500", date: Yesterday)));
        var member = await LimitedAsync("10");

        var check = await BffHarness.PostJsonAsync(member, $"/api/sales/invoices/{older}/stock-check", new { });

        await RefusedAsync(check, WrongDate);
        await RefusedAsync(await PostAsync(member, older), WrongDate);
        // The same question about a sale that is not saved yet.
        await RefusedAsync(
            await BffHarness.PostJsonAsync(member, "/api/sales/invoices/stock-check", Body("invoices", "500", date: Yesterday)), WrongDate);
    }

    private async Task<HttpClient> LimitedAsync(string? percent, Guid? list = null, string role = "Sales")
    {
        var member = await LocationScopeSetup.MemberAsync(_sales.Handler, Admin, role);
        var membership = await LocationScopeSetup.MembershipAsync(Admin, member.Email);
        var saved = await _sales.PutJsonAsync($"/api/identity/members/{membership}/selling-limit", new { priceListId = list, maxDiscountPercent = percent });
        Assert.Equal(HttpStatusCode.NoContent, saved.StatusCode);
        return member.Browser;
    }

    private async Task<string> ListNameAsync(Guid id) =>
        (await GetAsync("/api/catalog/price-lists")).EnumerateArray().Single(list => Id(list) == id).GetProperty("name").GetString()!;

    private async Task<Guid> CreateListAsync(string name) =>
        Id(await ReadAsync(await _sales.PostJsonAsync("/api/catalog/price-lists", new { name, isDefault = false })));

    private async Task SetPriceAsync(Guid list, Guid product, string unitPrice, string validFrom = "2026-01-01") =>
        await ReadAsync(await _sales.PutJsonAsync($"/api/catalog/price-lists/{list}/items", new { productId = product, unitPrice, validFrom }));

    private static object Line(Guid product, string unitPrice, string discount = "0", string quantity = "1") =>
        new { productId = product, quantity, unitPrice, discountPercent = discount };

    private Dictionary<string, object?> Order(object[] lines) =>
        new() { ["customerId"] = _customer, ["orderDate"] = _sales.Today, ["lines"] = lines };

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

    /// <summary>A document dated today that the administrator last saved yesterday.</summary>
    private async Task<Guid> WrittenYesterdayAsync(string kind, string unitPrice)
    {
        var id = Id(await SavedAsync(Admin, kind, Body(kind, unitPrice)));
        await using var owner = await OwnerAsync();
        await TestDatabase.ExecuteAsync(owner, $"SELECT set_config('app.tenant_id', '{_sales.Tenant.Value}', false)", Ct);
        Assert.Equal(1, await TestDatabase.ExecuteAsync(owner, $"UPDATE sales.{kind} SET updated_at = updated_at - interval '1 day' WHERE id = '{id}'", Ct));
        return id;
    }

    private Task<HttpResponseMessage> InvoiceOrderAsync(HttpClient browser, Guid order, string issueDate) =>
        BffHarness.PostJsonAsync(browser, $"/api/sales/orders/{order}/invoice", new { issueDate, warehouseId = _warehouse });

    private static Task<HttpResponseMessage> PostAsync(HttpClient browser, Guid invoice) =>
        BffHarness.PostJsonAsync(browser, $"/api/sales/invoices/{invoice}/post", new { });

    /// <summary>An invoice of yesterday, posted by the administrator.</summary>
    private async Task<(Guid Invoice, Guid Line)> PostedAsync(string unitPrice)
    {
        var invoice = Id(await SavedAsync(Admin, "invoices", Body("invoices", unitPrice, date: Yesterday)));
        JsonElement posted = default;
        await _sales.TrackedAsync(async () => posted = await _sales.PostAndReadAsync(invoice));
        return (invoice, Id(posted.GetProperty("lines")[0]));
    }

    /// <summary>A price credit note, or a return of one piece when no price is named; both dated yesterday.</summary>
    private Task<HttpResponseMessage> CreditAsync(HttpClient browser, Guid invoice, Guid line, string? newUnitPrice) =>
        BffHarness.PostJsonAsync(
            browser,
            $"/api/sales/invoices/{invoice}/credit-notes",
            newUnitPrice is null
                ? new { issueDate = Yesterday, lines = new[] { new { invoiceLineId = line, quantity = "1" } } }
                : new { issueDate = Yesterday, kind = "price", lines = new[] { new { invoiceLineId = line, newUnitPrice } } });

    private Task<Npgsql.NpgsqlConnection> OwnerAsync() => TestDatabase.OpenOwnerConnectionAsync(_sales.Handler.OwnerConnectionString, Ct);

    /// <summary>The entries a price below the limit left on one document: has a user, action, changes.</summary>
    private async Task<List<string>> EntriesAsync(Guid document)
    {
        await using var owner = await OwnerAsync();
        return await TestDatabase.StringsAsync(
            owner,
            $"SELECT (user_id IS NOT NULL)::text || ' ' || action || ' ' || changes::text FROM audit.entries WHERE entity_type = 'sales.price_limit' AND entity_id = '{document}' AND tenant_id = '{_sales.Tenant.Value}' ORDER BY occurred_at, id",
            Ct);
    }

    /// <summary>The users named by the entries of one document, its change entries and its price entries alike.</summary>
    private async Task<List<string>> ActorsAsync(Guid document, DateTimeOffset? from = null)
    {
        await using var owner = await OwnerAsync();
        return await TestDatabase.StringsAsync(
            owner,
            $"SELECT DISTINCT coalesce(user_id::text, 'none') FROM audit.entries WHERE entity_id = '{document}' AND tenant_id = '{_sales.Tenant.Value}' AND occurred_at >= '{(from ?? DateTimeOffset.UnixEpoch).AddMilliseconds(-1):O}'",
            Ct);
    }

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
