using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ErpCore.Infrastructure.Tenancy;
using ErpCore.IntegrationTests.Auth;
using ErpCore.Modules.Catalog.Contracts;
using Microsoft.Extensions.DependencyInjection;

namespace ErpCore.IntegrationTests.Sales;

/// <summary>
/// The price list on sales documents (GH #841): the prices a document may take from a list on a date, the list a document remembers,
/// and who may ask. The prices on a saved document are the typed ones; nothing here changes them. One host per class, one company
/// per Fact.
/// </summary>
public sealed class SalesPriceListTests(PostgresFixture postgres, SharedHost host)
    : IAsyncLifetime, IClassFixture<PostgresFixture>, IClassFixture<SharedHost>
{
    private SalesHarness _sales = null!;

    private Guid _warehouse;

    private Guid _customer;

    private Guid _product;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _sales = SalesHarness.OnHost(await host.EnsureStartedAsync(postgres), "sales-price-list");
        await _sales.InitializeAsync();
        _warehouse = await _sales.CreateWarehouseAsync();
        _customer = await _sales.CreateCustomerAsync();
        _product = await _sales.CreateProductAsync();
    }

    public async ValueTask DisposeAsync() => await _sales.DisposeAsync();

    [Fact]
    public async Task A_lookup_takes_the_latest_price_not_after_the_date()
    {
        var list = await CreateListAsync("Retail");
        await SetPriceAsync(list, _product, "10.5", "2026-12-01");
        await SetPriceAsync(list, _product, "12", "2026-12-20");

        foreach (var (on, unitPrice, validFrom) in new[]
                 {
                     ("2026-12-10", "10.5", "2026-12-01"),
                     ("2026-12-19", "10.5", "2026-12-01"),
                     ("2026-12-20", "12", "2026-12-20"),
                 })
        {
            var answer = await ReadAsync(await LookUpAsync(list, on, _product));
            Assert.Equal("PLN", answer.GetProperty("currency").GetString());
            var price = Assert.Single(answer.GetProperty("prices").EnumerateArray());
            Assert.Equal(_product, price.GetProperty("productId").GetGuid());
            Assert.True(unitPrice == price.GetProperty("unitPrice").GetString(), $"on {on}: {price}");
            Assert.Equal(validFrom, price.GetProperty("validFrom").GetString());
        }
    }

    [Fact]
    public async Task Each_product_gets_its_own_latest_price()
    {
        var list = await CreateListAsync("Retail");
        var second = await _sales.CreateProductAsync("P-2");
        await SetPriceAsync(list, _product, "10", "2026-12-01");
        await SetPriceAsync(list, _product, "11", "2026-12-05");
        await SetPriceAsync(list, _product, "19", "2026-12-20");
        await SetPriceAsync(list, second, "20", "2026-12-02");
        await SetPriceAsync(list, second, "21", "2026-12-08");

        Assert.Equal(
            new Dictionary<Guid, string?> { [_product] = "11", [second] = "21" },
            Prices(await ReadAsync(await LookUpAsync(list, "2026-12-10", _product, second))));
    }

    [Fact]
    public async Task A_product_without_a_price_on_the_date_is_left_out()
    {
        var list = await CreateListAsync("Retail");
        var never = await _sales.CreateProductAsync("P-2");
        var later = await _sales.CreateProductAsync("P-3");
        await SetPriceAsync(list, _product, "10", "2026-12-01");
        await SetPriceAsync(list, later, "30", "2026-12-20");

        Assert.Equal(
            new Dictionary<Guid, string?> { [_product] = "10" },
            Prices(await ReadAsync(await LookUpAsync(list, "2026-12-10", _product, never, later))));
    }

    [Fact]
    public async Task A_lookup_gives_a_vat_payer_the_price_with_vat_by_each_products_rate()
    {
        var list = await CreateListAsync("Retail");
        var reduced = await _sales.CreateProductAsync("P-2", vatRate: "8");
        await SetPriceAsync(list, _product, "1.99", "2026-12-01");
        await SetPriceAsync(list, reduced, "10", "2026-12-01");

        var answer = await ReadAsync(await LookUpAsync(list, "2026-12-10", _product, reduced));

        Assert.True(answer.GetProperty("vatPayer").GetBoolean());
        Assert.Equal(
            new Dictionary<Guid, string?> { [_product] = "2.45", [reduced] = "10.8" },
            WithVat(answer));
    }

    [Fact]
    public async Task A_lookup_of_a_company_outside_vat_gives_the_price_alone()
    {
        var list = await CreateListAsync("Retail");
        await SetPriceAsync(list, _product, "10", "2026-12-01");
        var status = await _sales.PostJsonAsync("/api/sales/vat-statuses", new { effectiveFrom = "2026-01-01", isVatPayer = false });
        Assert.True(status.IsSuccessStatusCode, await status.Content.ReadAsStringAsync(Ct));

        var answer = await ReadAsync(await LookUpAsync(list, "2026-12-10", _product));

        Assert.False(answer.GetProperty("vatPayer").GetBoolean());
        Assert.Equal(new Dictionary<Guid, string?> { [_product] = null }, WithVat(answer));
    }

    private static Dictionary<Guid, string?> WithVat(JsonElement answer) =>
        answer.GetProperty("prices").EnumerateArray().ToDictionary(
            price => price.GetProperty("productId").GetGuid(),
            price => price.GetProperty("priceWithVat").GetString());

    [Theory]
    [InlineData("lookup")]
    [InlineData("order create")]
    [InlineData("order update")]
    [InlineData("invoice create")]
    [InlineData("invoice update")]
    public async Task Another_companys_list_is_unknown(string path)
    {
        await using var other = SalesHarness.OnHost(host.Harness, "sales-price-list-b");
        await other.InitializeAsync();
        var foreign = await CreateListAsync("Theirs", other);

        if (path == "lookup")
        {
            await RefusedAsync(await LookUpAsync(foreign, "2026-12-10", _product), HttpStatusCode.NotFound, "sales.price_list_not_found");
            return;
        }

        var response = path switch
        {
            "order create" => await _sales.PostJsonAsync("/api/sales/orders", OrderBody(foreign)),
            "order update" => await PutOrderAsync(Id(await OrderAsync(null)), foreign),
            "invoice create" => await _sales.PostJsonAsync("/api/sales/invoices", InvoiceBody(foreign)),
            _ => await PutInvoiceAsync(Id(await InvoiceAsync(null)), foreign),
        };
        var problem = await RefusedAsync(response, HttpStatusCode.BadRequest, "sales.price_list_unknown");
        Assert.True(problem.GetProperty("errors").TryGetProperty("/priceListId", out _), problem.ToString());
    }

    [Fact]
    public async Task Another_companys_product_has_no_price_in_an_own_list()
    {
        await using var other = SalesHarness.OnHost(host.Harness, "sales-price-list-b");
        await other.InitializeAsync();
        var foreign = await other.CreateProductAsync();
        await SetPriceAsync(await CreateListAsync("Theirs", other), foreign, "99", "2026-12-01", other);
        var list = await CreateListAsync("Retail");
        await SetPriceAsync(list, _product, "10", "2026-12-01");

        Assert.Equal(
            new Dictionary<Guid, string?> { [_product] = "10" },
            Prices(await ReadAsync(await LookUpAsync(list, "2026-12-10", _product, foreign))));
    }

    [Fact]
    public async Task The_list_is_saved_changed_by_an_update_and_answered_with_its_name()
    {
        var retail = await CreateListAsync("Retail");
        var wholesale = await CreateListAsync("Bulk");

        var order = await OrderAsync(retail);
        AssertList(retail, "Retail", order);
        AssertList(wholesale, "Bulk", await ReadAsync(await PutOrderAsync(Id(order), wholesale)));
        AssertList(wholesale, "Bulk", await GetAsync($"/api/sales/orders/{Id(order)}"));

        var invoice = await InvoiceAsync(retail);
        AssertList(retail, "Retail", invoice);
        AssertList(wholesale, "Bulk", await ReadAsync(await PutInvoiceAsync(Id(invoice), wholesale)));
        AssertList(wholesale, "Bulk", await GetAsync($"/api/sales/invoices/{Id(invoice)}"));
    }

    [Fact]
    public async Task An_update_without_a_list_clears_it()
    {
        var list = await CreateListAsync("Retail");
        var order = Id(await OrderAsync(list));
        AssertNoList(await ReadAsync(await PutOrderAsync(order, null)));
        AssertNoList(await GetAsync($"/api/sales/orders/{order}"));

        var invoice = Id(await InvoiceAsync(list));
        AssertNoList(await ReadAsync(await PutInvoiceAsync(invoice, null)));
        AssertNoList(await GetAsync($"/api/sales/invoices/{invoice}"));
    }

    [Fact]
    public async Task The_journals_name_each_documents_list()
    {
        var retail = await CreateListAsync("Retail");
        var wholesale = await CreateListAsync("Bulk");
        foreach (var (path, first, second, bare) in new[]
                 {
                     ("/api/sales/orders", Id(await OrderAsync(retail)), Id(await OrderAsync(wholesale)), Id(await OrderAsync(null))),
                     ("/api/sales/invoices", Id(await InvoiceAsync(retail)), Id(await InvoiceAsync(wholesale)), Id(await InvoiceAsync(null))),
                 })
        {
            var rows = (await GetAsync(path)).EnumerateArray().ToDictionary(Id);
            AssertList(retail, "Retail", rows[first]);
            AssertList(wholesale, "Bulk", rows[second]);
            AssertNoList(rows[bare]);
        }
    }

    [Fact]
    public async Task A_lookup_without_products_or_without_a_date_is_refused()
    {
        var list = await CreateListAsync("Retail");

        await RefusedAsync(await LookUpAsync(list, "2026-12-10"), HttpStatusCode.BadRequest, "sales.price_lookup_invalid");
        await RefusedAsync(
            await _sales.Client.GetAsync($"/api/sales/price-lists/{list}/prices?productId={_product}", Ct),
            HttpStatusCode.BadRequest,
            "sales.request_invalid");
    }

    [Fact]
    public async Task A_lookup_with_a_malformed_product_is_refused()
    {
        var list = await CreateListAsync("Retail");

        var response = await _sales.Client.GetAsync($"/api/sales/price-lists/{list}/prices?on=2026-12-10&productId=not-an-id", Ct);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Theory]
    [InlineData("0001-01-01", null)]
    [InlineData("9999-12-31", "10")]
    public async Task A_lookup_answers_on_the_first_and_the_last_date_there_is(string on, string? unitPrice)
    {
        var list = await CreateListAsync("Retail");
        await SetPriceAsync(list, _product, "10", "2026-12-01");

        Assert.Equal(unitPrice, Prices(await ReadAsync(await LookUpAsync(list, on, _product))).GetValueOrDefault(_product));
    }

    [Fact]
    public async Task A_lookup_answers_100_products_and_refuses_101()
    {
        var list = await CreateListAsync("Retail");
        await SetPriceAsync(list, _product, "10", "2026-12-01");
        var others = Enumerable.Range(0, 100).Select(_ => Guid.NewGuid()).ToArray();

        var answer = await ReadAsync(await LookUpAsync(list, "2026-12-10", [_product, .. others[..99]]));
        Assert.Equal(new Dictionary<Guid, string?> { [_product] = "10" }, Prices(answer));
        await RefusedAsync(
            await LookUpAsync(list, "2026-12-10", [_product, .. others]),
            HttpStatusCode.BadRequest,
            "sales.price_lookup_invalid");
    }

    [Fact]
    public async Task A_list_in_another_currency_is_refused()
    {
        var list = Guid.NewGuid();
        await using (var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct))
        {
            // The API only creates lists in the base currency, so the row is written directly.
            await TestDatabase.ExecuteAsync(owner, $"SELECT set_config('app.tenant_id', '{_sales.Tenant.Value}', false)", Ct);
            await TestDatabase.ExecuteAsync(
                owner,
                $"INSERT INTO catalog.price_lists (id, tenant_id, name, is_default, currency, created_at, updated_at) VALUES ('{list}', '{_sales.Tenant.Value}', 'Export', false, 'EUR', now(), now())",
                Ct);
        }

        var order = Id(await OrderAsync(null));
        var invoice = Id(await InvoiceAsync(null));
        foreach (var response in new[]
                 {
                     await LookUpAsync(list, "2026-12-10", _product),
                     await _sales.PostJsonAsync("/api/sales/orders", OrderBody(list)),
                     await PutOrderAsync(order, list),
                     await _sales.PostJsonAsync("/api/sales/invoices", InvoiceBody(list)),
                     await PutInvoiceAsync(invoice, list),
                 })
        {
            var problem = await RefusedAsync(response, HttpStatusCode.Conflict, "sales.price_list_currency");
            // The two currencies and the field, so the screen can say them (decision 174).
            Assert.Equal("EUR", problem.GetProperty("listCurrency").GetString());
            Assert.Equal("PLN", problem.GetProperty("baseCurrency").GetString());
            Assert.True(problem.GetProperty("errors").TryGetProperty("/priceListId", out _));
        }
    }

    [Fact]
    public async Task Only_the_right_to_write_sales_documents_opens_the_lists()
    {
        var list = await CreateListAsync("Retail");
        await SetPriceAsync(list, _product, "10", "2026-12-01");
        string[] paths = ["/api/sales/price-lists", $"/api/sales/price-lists/{list}/prices?on=2026-12-10&productId={_product}"];

        using var writer = await MemberWithAsync("sales.write");
        using var reader = await MemberWithAsync("sales.read");
        foreach (var path in paths)
        {
            Assert.Equal((path, HttpStatusCode.OK), (path, (await writer.GetAsync(path, Ct)).StatusCode));
            Assert.Equal((path, HttpStatusCode.Forbidden), (path, (await reader.GetAsync(path, Ct)).StatusCode));
        }

        var row = Assert.Single((await writer.GetFromJsonAsync<JsonElement>(paths[0], Ct)).EnumerateArray(), row => Id(row) == list);
        Assert.Equal("Retail", row.GetProperty("name").GetString());
        Assert.Equal("PLN", row.GetProperty("currency").GetString());
        Assert.False(row.GetProperty("isDefault").GetBoolean());
    }

    [Fact]
    public async Task An_orders_list_and_typed_price_reach_its_invoice()
    {
        var list = await CreateListAsync("Retail");
        await SetPriceAsync(list, _product, "10", "2026-12-01");
        var order = Id(await OrderAsync(list, "7.77"));

        var response = await _sales.PostJsonAsync($"/api/sales/orders/{order}/invoice", new { issueDate = _sales.Today, warehouseId = _warehouse });
        var created = await ReadAsync(response);
        AssertList(list, "Retail", created);
        var invoice = await GetAsync($"/api/sales/invoices/{Id(created)}");
        AssertList(list, "Retail", invoice);
        Assert.Equal(7.77m, UnitPrice(invoice));
    }

    [Fact]
    public async Task A_saved_price_stays_when_the_lists_price_changes_and_after_posting()
    {
        await _sales.TrackedAsync(() => _sales.ReceiveAsync(_warehouse, _product, 20m, 5.00m));
        var list = await CreateListAsync("Retail");
        await SetPriceAsync(list, _product, "10", "2026-12-01");
        var order = Id(await OrderAsync(list, "10"));
        var invoice = Id(await InvoiceAsync(list, "10"));

        await SetPriceAsync(list, _product, "99", "2026-12-01");
        Assert.Equal(10m, UnitPrice(await GetAsync($"/api/sales/orders/{order}")));
        Assert.Equal(10m, UnitPrice(await GetAsync($"/api/sales/invoices/{invoice}")));

        JsonElement posted = default;
        await _sales.TrackedAsync(async () => posted = await _sales.PostAndReadAsync(invoice));
        AssertList(list, "Retail", posted);
        await SetPriceAsync(list, _product, "77", "2026-12-01");
        var read = await GetAsync($"/api/sales/invoices/{invoice}");
        Assert.Equal(10m, UnitPrice(read));
        AssertList(list, "Retail", read);

        // A credit note answers for its invoice, not for a list.
        var note = await ReadAsync(await _sales.PostJsonAsync(
            $"/api/sales/invoices/{invoice}/credit-notes",
            new { lines = new[] { new { invoiceLineId = Id(posted.GetProperty("lines")[0]), quantity = "1" } } }));
        AssertNoList(note);
    }

    /// <summary>The Admin holds every permission, cost included, and still no sales document may take its prices from the cost list.</summary>
    [Theory]
    [InlineData("list")]
    [InlineData("lookup")]
    [InlineData("order create")]
    [InlineData("order update")]
    [InlineData("invoice create")]
    [InlineData("invoice update")]
    public async Task The_cost_list_is_unknown_to_sales_documents_even_for_the_admin(string path)
    {
        var cost = await PricedCostListAsync();
        if (path == "list")
        {
            var names = (await GetAsync("/api/sales/price-lists")).EnumerateArray().Select(list => list.GetProperty("name").GetString());
            Assert.Equal(["Sales", "Wholesale"], names);
            return;
        }

        if (path == "lookup")
        {
            await RefusedAsync(await LookUpAsync(cost, "2026-12-10", _product), HttpStatusCode.NotFound, "sales.price_list_not_found");
            return;
        }

        var response = path switch
        {
            "order create" => await _sales.PostJsonAsync("/api/sales/orders", OrderBody(cost)),
            "order update" => await PutOrderAsync(Id(await OrderAsync(null)), cost),
            "invoice create" => await _sales.PostJsonAsync("/api/sales/invoices", InvoiceBody(cost)),
            _ => await PutInvoiceAsync(Id(await InvoiceAsync(null)), cost),
        };
        await RefusedAsync(response, HttpStatusCode.BadRequest, "sales.price_list_unknown");
    }

    /// <summary>The sales routes ask for the list first, so only a direct call proves that the prices themselves are held back.</summary>
    [Fact]
    public async Task The_catalog_gives_another_module_no_price_of_the_cost_list()
    {
        var cost = await PricedCostListAsync();
        var retail = await CreateListAsync("Retail");
        await SetPriceAsync(retail, _product, "10", "2026-12-01");
        await using var scope = _sales.Handler.Factory.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<TenantContext>().Current = _sales.Tenant;
        var query = scope.ServiceProvider.GetRequiredService<IPriceListQuery>();

        Assert.Empty(await query.PricesAsync(cost, [_product], new DateOnly(2026, 12, 10), Ct));
        Assert.Equal(10m, Assert.Single(await query.PricesAsync(retail, [_product], new DateOnly(2026, 12, 10), Ct)).Value.UnitPrice);
    }

    /// <summary>The company's cost list, with a price for the product in force.</summary>
    private async Task<Guid> PricedCostListAsync()
    {
        var cost = Id((await GetAsync("/api/catalog/price-lists")).EnumerateArray().Single(list => list.GetProperty("name").GetString() == "Cost"));
        await SetPriceAsync(cost, _product, "4", "2026-12-01");
        return cost;
    }

    private async Task<Guid> CreateListAsync(string name, SalesHarness? company = null) =>
        Id(await ReadAsync(await (company ?? _sales).PostJsonAsync("/api/catalog/price-lists", new { name, isDefault = false })));

    private async Task SetPriceAsync(Guid list, Guid product, string unitPrice, string validFrom, SalesHarness? company = null)
    {
        // Fixed past dates; the date rule (GH #775) is tested in PriceSettingTests.
        await (company ?? _sales).PutJsonAsync("/api/catalog/price-settings", new { allowPastDates = true });
        await ReadAsync(await (company ?? _sales).PutJsonAsync($"/api/catalog/price-lists/{list}/items", new { productId = product, unitPrice, validFrom }));
    }

    private Task<HttpResponseMessage> LookUpAsync(Guid list, string on, params Guid[] products) =>
        _sales.Client.GetAsync(
            $"/api/sales/price-lists/{list}/prices?on={on}{string.Concat(products.Select(product => $"&productId={product}"))}",
            Ct);

    private object OrderBody(Guid? list, string unitPrice = "5", int? version = null) => new
    {
        customerId = _customer,
        orderDate = _sales.Today,
        priceListId = list,
        version,
        lines = new[] { Line(unitPrice) },
    };

    private object InvoiceBody(Guid? list, string unitPrice = "5", int? version = null) => new
    {
        customerId = _customer,
        issueDate = _sales.Today,
        warehouseId = _warehouse,
        priceListId = list,
        version,
        lines = new[] { Line(unitPrice) },
    };

    private object Line(string unitPrice) => new { productId = _product, quantity = "1", unitPrice, discountPercent = "0" };

    private async Task<JsonElement> OrderAsync(Guid? list, string unitPrice = "5") =>
        await ReadAsync(await _sales.PostJsonAsync("/api/sales/orders", OrderBody(list, unitPrice)));

    private async Task<JsonElement> InvoiceAsync(Guid? list, string unitPrice = "5") =>
        await ReadAsync(await _sales.PostJsonAsync("/api/sales/invoices", InvoiceBody(list, unitPrice)));

    /// <summary>An update carries the version it read, as every caller's must.</summary>
    private async Task<HttpResponseMessage> PutOrderAsync(Guid order, Guid? list) =>
        await _sales.PutJsonAsync($"/api/sales/orders/{order}", OrderBody(list, version: await VersionAsync($"/api/sales/orders/{order}")));

    private async Task<HttpResponseMessage> PutInvoiceAsync(Guid invoice, Guid? list) =>
        await _sales.PutJsonAsync($"/api/sales/invoices/{invoice}", InvoiceBody(list, version: await VersionAsync($"/api/sales/invoices/{invoice}")));

    private async Task<int> VersionAsync(string path) => (await GetAsync(path)).GetProperty("version").GetInt32();

    private async Task<JsonElement> GetAsync(string path) => await ReadAsync(await _sales.Client.GetAsync(path, Ct));

    /// <summary>A member of the company whose one role holds just this permission.</summary>
    private async Task<HttpClient> MemberWithAsync(string permission)
    {
        var email = $"price-list-{Guid.NewGuid():N}@example.com";
        Assert.Equal(HttpStatusCode.Created, (await BffHarness.InviteAsync(_sales.Client, email, ["Sales"])).StatusCode);
        await _sales.Handler.AcceptInvitationAsync(_sales.Client, email);

        var role = $"r-{Guid.NewGuid():N}";
        await using (var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct))
        {
            var tenant = _sales.Tenant.Value;
            await TestDatabase.ExecuteAsync(owner, $"SELECT set_config('app.tenant_id', '{tenant}', false)", Ct);
            await TestDatabase.ExecuteAsync(
                owner,
                $"INSERT INTO identity.tenant_roles (id, tenant_id, name) VALUES (gen_random_uuid(), '{tenant}', '{role}')",
                Ct);
            await TestDatabase.ExecuteAsync(
                owner,
                $"INSERT INTO identity.tenant_role_permissions (role_id, permission, tenant_id) SELECT id, '{permission}', tenant_id FROM identity.tenant_roles WHERE name = '{role}'",
                Ct);
        }

        var membership = (await GetAsync("/api/identity/members")).EnumerateArray()
            .Single(member => member.GetProperty("email").GetString() == email)
            .GetProperty("membershipId")
            .GetGuid();
        Assert.Equal(
            HttpStatusCode.NoContent,
            (await _sales.PutJsonAsync($"/api/identity/members/{membership}/roles", new { roles = new[] { role } })).StatusCode);
        var browser = _sales.Handler.NewBrowser();
        await BffHarness.LoginAsync(browser, email);
        return browser;
    }

    private static async Task<JsonElement> ReadAsync(HttpResponseMessage response)
    {
        var body = await response.Content.ReadAsStringAsync(Ct);
        Assert.True(response.IsSuccessStatusCode, $"{(int)response.StatusCode} {body}");
        return JsonDocument.Parse(body).RootElement;
    }

    private static async Task<JsonElement> RefusedAsync(HttpResponseMessage response, HttpStatusCode status, string code)
    {
        var body = await response.Content.ReadAsStringAsync(Ct);
        Assert.True(status == response.StatusCode, $"expected {(int)status} {code}: {(int)response.StatusCode} {body}");
        var problem = JsonDocument.Parse(body).RootElement;
        Assert.Equal(code, problem.GetProperty("code").GetString());
        return problem;
    }

    private static Dictionary<Guid, string?> Prices(JsonElement answer) =>
        answer.GetProperty("prices").EnumerateArray()
            .ToDictionary(price => price.GetProperty("productId").GetGuid(), price => price.GetProperty("unitPrice").GetString());

    private static Guid Id(JsonElement element) => element.GetProperty("id").GetGuid();

    private static decimal UnitPrice(JsonElement document) => SalesHarness.Amount(document.GetProperty("lines")[0].GetProperty("unitPrice"));

    private static void AssertList(Guid id, string name, JsonElement document)
    {
        Assert.Equal(id.ToString(), document.GetProperty("priceListId").GetString());
        Assert.Equal(name, document.GetProperty("priceListName").GetString());
    }

    private static void AssertNoList(JsonElement document)
    {
        Assert.Equal(JsonValueKind.Null, document.GetProperty("priceListId").ValueKind);
        Assert.Equal(JsonValueKind.Null, document.GetProperty("priceListName").ValueKind);
    }
}
