using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ErpCore.IntegrationTests.Auth;

namespace ErpCore.IntegrationTests.Catalog;

/// <summary>
/// The reads that fill a price-setting document (GH #775, PR C): which products each mode names, the price in force on the date in each
/// chosen list, the ceiling, the refusals, and that another company's ids are unknown ones. The cost list is in
/// <see cref="CostPriceVisibilityTests"/>. Prices are seeded with fixed dates, so no test depends on today.
/// </summary>
public sealed class PriceFillTests(PostgresFixture postgres, SharedHost host) : IAsyncLifetime, IClassFixture<PostgresFixture>, IClassFixture<SharedHost>
{
    private const string Fill = "/api/catalog/price-setting/fill";

    private const string Current = "/api/catalog/price-setting/current-prices";

    private SharedHost.Company _company = null!;

    private Guid _sale;

    private Guid _wholesale;

    private HttpClient Admin => _company.Browser;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        await host.EnsureStartedAsync(postgres);
        _company = await host.OpenCompanyAsync("price-fill");
        _sale = await ListAsync(Admin, "Sales");
        _wholesale = await ListAsync(Admin, "Wholesale");
    }

    public ValueTask DisposeAsync()
    {
        Admin.Dispose();
        return ValueTask.CompletedTask;
    }

    [Fact]
    public async Task All_products_come_with_the_price_in_force_on_the_date_in_each_chosen_list()
    {
        var a = await ProductAsync("A");
        var b = await ProductAsync("B");
        var marked = await ProductAsync("C");
        await SqlAsync($"UPDATE catalog.products SET deletion_marked = true WHERE id = '{marked}'");
        // An inactive product is filled like any other: only a product marked for deletion is left out.
        await SqlAsync($"UPDATE catalog.products SET is_active = false WHERE id = '{b}'");
        await PriceAsync(_sale, a, "10", "2026-01-01");
        await PriceAsync(_sale, a, "11.5", "2026-06-01");
        await PriceAsync(_sale, a, "12", "2026-06-02");
        await PriceAsync(_wholesale, a, "8.1234", "2026-05-01");
        await PriceAsync(_wholesale, b, "0", "2026-05-01");

        var view = await ReadAsync(Admin, $"{Fill}?mode=all&priceListId={_wholesale}&priceListId={_sale}&on=2026-06-01");

        Assert.Equal("2026-06-01", view.GetProperty("on").GetString());
        Assert.Equal([a, b], Ids(view));
        var first = view.GetProperty("products")[0];
        Assert.Equal("A", first.GetProperty("code").GetString());
        Assert.Equal("Product A", first.GetProperty("name").GetString());
        Assert.Equal("C62", first.GetProperty("unitCode").GetString());
        Assert.Equal(JsonValueKind.Null, first.GetProperty("fromPrice").ValueKind);
        Assert.Equal([(_wholesale, "8.1234"), (_sale, "11.5")], Prices(view, a));
        Assert.Equal([(_wholesale, "0")], Prices(view, b));
    }

    [Fact]
    public async Task A_group_brings_the_products_of_its_subgroups_and_no_others()
    {
        var root = await GroupAsync("Root", null);
        var child = await GroupAsync("Child", root);
        var grandchild = await GroupAsync("Grandchild", child);
        var beside = await GroupAsync("Beside", null);
        var a = await ProductAsync("A", root);
        var b = await ProductAsync("B", child);
        var c = await ProductAsync("C", grandchild);
        await ProductAsync("D", beside);
        await ProductAsync("E");

        Assert.Equal([a, b, c], Ids(await ReadAsync(Admin, $"{Fill}?mode=group&groupId={root}&priceListId={_sale}&on=2026-06-01")));
        Assert.Equal([b, c], Ids(await ReadAsync(Admin, $"{Fill}?mode=group&groupId={child}&priceListId={_sale}&on=2026-06-01")));
    }

    [Fact]
    public async Task Without_price_brings_the_products_that_miss_a_price_in_a_chosen_list_on_the_date()
    {
        var both = await ProductAsync("A");
        var saleOnly = await ProductAsync("B");
        var later = await ProductAsync("C");
        var none = await ProductAsync("D");
        await PriceAsync(_sale, both, "1", "2026-01-01");
        await PriceAsync(_sale, both, "2", "2026-02-01");
        await PriceAsync(_wholesale, both, "1", "2026-01-01");
        // Two dates in one list are one list with a price, not two.
        await PriceAsync(_sale, saleOnly, "1", "2026-01-01");
        await PriceAsync(_sale, saleOnly, "2", "2026-02-01");
        await PriceAsync(_sale, later, "1", "2026-06-02");

        Assert.Equal([later, none], Ids(await ReadAsync(Admin, $"{Fill}?mode=without-price&priceListId={_sale}&on=2026-06-01")));
        Assert.Equal([none], Ids(await ReadAsync(Admin, $"{Fill}?mode=without-price&priceListId={_sale}&on=2026-06-02")));
        Assert.Equal(
            [saleOnly, later, none],
            Ids(await ReadAsync(Admin, $"{Fill}?mode=without-price&priceListId={_sale}&priceListId={_wholesale}&on=2026-06-02")));
    }

    [Fact]
    public async Task Copy_brings_the_products_priced_in_the_other_list_and_the_price_to_copy()
    {
        var a = await ProductAsync("A");
        var b = await ProductAsync("B");
        await PriceAsync(_wholesale, a, "7", "2026-01-01");
        await PriceAsync(_wholesale, a, "9", "2026-07-01");
        await PriceAsync(_sale, a, "10", "2026-01-01");
        await PriceAsync(_sale, b, "20", "2026-01-01");

        var view = await ReadAsync(Admin, $"{Fill}?mode=copy&fromListId={_wholesale}&priceListId={_sale}&on=2026-06-01");

        Assert.Equal([a], Ids(view));
        Assert.Equal("7", view.GetProperty("products")[0].GetProperty("fromPrice").GetString());
        Assert.Equal([(_sale, "10")], Prices(view, a));
    }

    [Fact]
    public async Task Current_prices_of_a_draft_come_from_the_lists_and_not_from_its_new_prices()
    {
        var a = await ProductAsync("A");
        var b = await ProductAsync("B");
        await PriceAsync(_sale, a, "10", "2026-01-01");
        await PriceAsync(_sale, a, "11", "2026-06-01");
        var draft = await CreateDraftAsync([b, a], "99");

        var view = await ReadAsync(Admin, $"{Current}?documentId={draft}&priceListId={_sale}&on=2026-05-31");
        Assert.Equal([b, a], Ids(view));
        Assert.Equal([(_sale, "10")], Prices(view, a));
        Assert.Empty(Prices(view, b));

        var named = await ReadAsync(Admin, $"{Current}?productId={a}&productId={Guid.NewGuid()}&priceListId={_sale}&on=2026-06-01");
        Assert.Equal([a], Ids(named));
        Assert.Equal([(_sale, "11")], Prices(named, a));
    }

    [Fact]
    public async Task Five_thousand_products_fill_a_document_and_one_more_is_refused()
    {
        await SqlAsync($$"""
            INSERT INTO catalog.products (id, tenant_id, code, name, kind, unit_code, vat_rate_code, is_active, custom, version, created_at, updated_at)
            SELECT gen_random_uuid(), '{{_company.Tenant.Value}}', 'V' || n, 'Widget', 'goods', 'C62', '23', true, '{}', 1, now(), now()
            FROM generate_series(1, 5000) n
            """);
        var path = $"{Fill}?mode=all&priceListId={_sale}&on=2026-06-01";
        Assert.Equal(5000, (await ReadAsync(Admin, path)).GetProperty("products").GetArrayLength());

        await ProductAsync("ONE-MORE");
        await RefusedAsync(Admin, path, HttpStatusCode.UnprocessableEntity, "catalog.price_setting.invalid", "/");
    }

    [Fact]
    public async Task A_request_that_does_not_fit_its_mode_is_refused_with_the_field()
    {
        var id = Guid.NewGuid();
        var lists = $"priceListId={_sale}&on=2026-06-01";
        (string Path, string Field)[] cases =
        [
            ($"{Fill}?{lists}", "/mode"),
            ($"{Fill}?mode=everything&{lists}", "/mode"),
            ($"{Fill}?mode=group&{lists}", "/groupId"),
            ($"{Fill}?mode=all&groupId={id}&{lists}", "/groupId"),
            ($"{Fill}?mode=copy&{lists}", "/fromListId"),
            ($"{Fill}?mode=all&fromListId={_sale}&{lists}", "/fromListId"),
            ($"{Fill}?mode=all&priceListId={_sale}", "/on"),
            ($"{Fill}?mode=all&on=2026-06-01", "/priceListId"),
            ($"{Fill}?mode=all&on=2026-06-01{string.Concat(Enumerable.Range(0, 21).Select(_ => $"&priceListId={Guid.NewGuid()}"))}", "/priceListId"),
            ($"{Current}?{lists}", "/productId"),
            ($"{Current}?documentId={id}&productId={id}&{lists}", "/productId"),
            ($"{Current}?{lists}{string.Concat(Enumerable.Range(0, 101).Select(_ => $"&productId={Guid.NewGuid()}"))}", "/productId"),
        ];
        foreach (var (path, field) in cases)
        {
            await RefusedAsync(Admin, path, HttpStatusCode.UnprocessableEntity, "catalog.price_setting.invalid", field);
        }
    }

    [Fact]
    public async Task Another_company_s_group_list_document_and_products_do_not_exist()
    {
        var group = await GroupAsync("Root", null);
        var product = await ProductAsync("A", group);
        await PriceAsync(_sale, product, "10", "2026-01-01");
        var draft = await CreateDraftAsync([product], "1");
        var other = await host.OpenCompanyAsync("price-fill-other");
        using var browser = other.Browser;
        var own = await ListAsync(browser, "Sales");
        const string On = "on=2026-06-01";

        await RefusedAsync(browser, $"{Fill}?mode=group&groupId={group}&priceListId={own}&{On}", HttpStatusCode.NotFound, "catalog.group_not_found");
        await RefusedAsync(browser, $"{Fill}?mode=all&priceListId={_sale}&{On}", HttpStatusCode.NotFound, "catalog.not_found");
        await RefusedAsync(browser, $"{Fill}?mode=copy&fromListId={_sale}&priceListId={own}&{On}", HttpStatusCode.NotFound, "catalog.not_found");
        await RefusedAsync(browser, $"{Current}?documentId={draft}&priceListId={own}&{On}", HttpStatusCode.NotFound, "catalog.price_setting.not_found");
        Assert.Empty(Ids(await ReadAsync(browser, $"{Fill}?mode=all&priceListId={own}&{On}")));
        Assert.Empty(Ids(await ReadAsync(browser, $"{Current}?productId={product}&priceListId={own}&{On}")));
    }

    private static List<Guid> Ids(JsonElement view) =>
        [.. view.GetProperty("products").EnumerateArray().Select(row => row.GetProperty("productId").GetGuid())];

    private static List<(Guid List, string? Price)> Prices(JsonElement view, Guid product) =>
        [.. view.GetProperty("products").EnumerateArray()
            .Single(row => row.GetProperty("productId").GetGuid() == product)
            .GetProperty("prices").EnumerateArray()
            .Select(price => (price.GetProperty("priceListId").GetGuid(), price.GetProperty("unitPrice").GetString()))];

    private static async Task<Guid> ListAsync(HttpClient browser, string name) =>
        (await ReadAsync(browser, "/api/catalog/price-lists")).EnumerateArray()
            .Single(list => list.GetProperty("name").GetString() == name).GetProperty("id").GetGuid();

    private static async Task<JsonElement> ReadAsync(HttpClient browser, string path)
    {
        var response = await browser.GetAsync(path, Ct);
        var body = await response.Content.ReadAsStringAsync(Ct);
        Assert.True(response.StatusCode == HttpStatusCode.OK, $"{path}: {(int)response.StatusCode} {body}");
        return BffHarness.Json(body);
    }

    private static async Task RefusedAsync(HttpClient browser, string path, HttpStatusCode status, string code, string? field = null)
    {
        var response = await browser.GetAsync(path, Ct);
        var body = await response.Content.ReadAsStringAsync(Ct);
        Assert.True(response.StatusCode == status, $"{path}: {(int)response.StatusCode} {body}");
        var problem = BffHarness.Json(body);
        Assert.Equal(code, problem.GetProperty("code").GetString());
        if (field is not null)
        {
            Assert.Equal([field], problem.GetProperty("errors").EnumerateObject().Select(error => error.Name));
        }
    }

    private Task<Guid> GroupAsync(string name, Guid? parentId) =>
        CreatedAsync("/api/catalog/product-groups", new { name, parentId });

    private Task<Guid> ProductAsync(string code, Guid? group = null)
    {
        var data = new Dictionary<string, object?>
        {
            ["code"] = code,
            ["name"] = $"Product {code}",
            ["kind"] = "goods",
            ["unit"] = "C62",
            ["vatRate"] = "23",
            ["isActive"] = true,
        };
        if (group is not null)
        {
            data["group"] = group.ToString();
        }

        return CreatedAsync("/api/metadata/records/product", new { data });
    }

    private Task<Guid> CreateDraftAsync(Guid[] products, string price) =>
        CreatedAsync(
            "/api/catalog/price-setting/documents",
            new
            {
                documentDate = "2026-06-01",
                priceListIds = new[] { _sale },
                lines = products.Select(productId => new { productId, cells = new[] { new { priceListId = _sale, newUnitPrice = price } } }),
            });

    private async Task<Guid> CreatedAsync(string path, object body)
    {
        var response = await BffHarness.PostJsonAsync(Admin, path, body);
        Assert.True(response.StatusCode == HttpStatusCode.Created, $"{path}: {(int)response.StatusCode} {await response.Content.ReadAsStringAsync(Ct)}");
        return (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();
    }

    private Task PriceAsync(Guid list, Guid product, string price, string validFrom) =>
        SqlAsync($"INSERT INTO catalog.price_list_items (id, tenant_id, price_list_id, product_id, unit_price, valid_from) VALUES (gen_random_uuid(), '{_company.Tenant.Value}', '{list}', '{product}', {price}, '{validFrom}')");

    private async Task SqlAsync(string sql)
    {
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        await TestDatabase.ExecuteAsync(owner, sql, Ct);
    }
}
