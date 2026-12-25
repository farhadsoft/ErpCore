using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ErpCore.IntegrationTests.Auth;
using ErpCore.IntegrationTests.Sales;

namespace ErpCore.IntegrationTests.Catalog;

/// <summary>
/// The products still at "not subject to VAT" and the change of their rate (GH #89, #1191): <c>GET /api/catalog/products/not-subject</c>
/// and <c>POST /api/catalog/products/vat-rate</c>. The company is Polish, so "not subject" is <c>np</c>. Each test signs up its own.
/// </summary>
public sealed class ProductVatRateTests(PostgresFixture postgres) : IClassFixture<PostgresFixture>, IAsyncLifetime
{
    private const string List = "/api/catalog/products/not-subject";

    private const string Change = "/api/catalog/products/vat-rate";

    private SalesHarness _sales = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _sales = new SalesHarness(postgres, "product-vat-rate");
        await _sales.InitializeAsync();
    }

    public async ValueTask DisposeAsync() => await _sales.DisposeAsync();

    [Fact]
    public async Task The_list_names_the_products_at_not_subject_by_code_with_their_count_and_pages()
    {
        var first = await _sales.CreateProductAsync("A-1", vatRate: "np");
        var second = await _sales.CreateProductAsync("B-2", vatRate: "np");
        var third = await _sales.CreateProductAsync("C-3", vatRate: "np");
        await _sales.CreateProductAsync("D-4", vatRate: "23");
        var marked = await _sales.CreateProductAsync("E-5", vatRate: "np");
        Assert.True((await _sales.PostJsonAsync($"/api/catalog/products/{marked}/mark-for-deletion", new { })).IsSuccessStatusCode);

        var page = await ListAsync("?limit=2");

        Assert.Equal(3, page.GetProperty("total").GetInt32());
        Assert.Equal([first, second], Ids(page));
        Assert.Equal("B-2", page.GetProperty("next").GetString());

        var rest = await ListAsync("?limit=2&after=B-2");
        Assert.Equal(3, rest.GetProperty("total").GetInt32());
        Assert.Equal([third], Ids(rest));
        Assert.Equal(JsonValueKind.Null, rest.GetProperty("next").ValueKind);

        var found = await ListAsync("?search=c-3");
        Assert.Equal(1, found.GetProperty("total").GetInt32());
        Assert.Equal([third], Ids(found));
    }

    [Fact]
    public async Task The_chosen_products_move_and_those_changed_meanwhile_are_named_and_left()
    {
        var moved = await _sales.CreateProductAsync("A-1", vatRate: "np");
        var stale = await _sales.CreateProductAsync("B-2", vatRate: "np");
        var already = await _sales.CreateProductAsync("C-3", vatRate: "23");
        var other = await _sales.CreateProductAsync("D-4", vatRate: "8");
        var unknown = Guid.NewGuid();
        var version = Version(await ListAsync(string.Empty), moved);

        var result = await ChangeAsync(new
        {
            vatRate = "23",
            products = new[]
            {
                new { id = moved, version },
                new { id = stale, version = version + 7 },
                new { id = already, version },
                new { id = other, version },
                new { id = unknown, version },
            },
        });

        Assert.Equal(1, result.GetProperty("changed").GetInt32());
        var left = result.GetProperty("notChanged").EnumerateArray()
            .Select(row => (row.GetProperty("id").GetGuid(), row.GetProperty("reason").GetString()))
            .ToList();
        Assert.Equal(
            [(stale, "catalog.product_changed"), (other, "catalog.product_changed"), (unknown, "catalog.not_found")],
            left);
        Assert.Equal(["23", "np", "23", "8"], await RatesAsync());

        // The change is in the audit log, with who made it.
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        Assert.Equal(
            1,
            await TestDatabase.CountAsync(
                owner,
                $"SELECT count(*) FROM audit.entries WHERE tenant_id = '{_sales.Tenant.Value}' AND entity_type = 'Product' " +
                $"AND action = 'Updated' AND entity_id = '{moved}' AND user_id IS NOT NULL AND changes::text LIKE '%VatRateCode%'",
                Ct));
    }

    [Fact]
    public async Task All_of_the_searched_list_moves_without_the_ids_left_out()
    {
        await _sales.CreateProductAsync("AA-1", vatRate: "np");
        var excluded = await _sales.CreateProductAsync("AA-2", vatRate: "np");
        await _sales.CreateProductAsync("AA-3", vatRate: "np");
        await _sales.CreateProductAsync("BB-4", vatRate: "np");

        var result = await ChangeAsync(new { vatRate = "23", all = true, search = "aa", except = new[] { excluded } });

        Assert.Equal(2, result.GetProperty("changed").GetInt32());
        Assert.Empty(result.GetProperty("notChanged").EnumerateArray());
        Assert.Equal(["23", "np", "23", "np"], await RatesAsync());
    }

    [Fact]
    public async Task A_request_that_cannot_be_applied_changes_nothing()
    {
        var product = await _sales.CreateProductAsync("A-1", vatRate: "np");
        Assert.Equal(
            HttpStatusCode.OK,
            (await _sales.PutJsonAsync("/api/catalog/vat-rates/8", new { isEnabled = false, isDefault = false })).StatusCode);
        var chosen = new[] { new { id = product, version = 1 } };

        var refusals = new (object Body, string Code)[]
        {
            (new { vatRate = "np", all = true }, "catalog.vat_rate_invalid"),
            (new { vatRate = "99", all = true }, "catalog.vat_rate_invalid"),
            (new { all = true }, "catalog.vat_rate_invalid"),
            (new { vatRate = "8", all = true }, "catalog.vat_rate_disabled"),
            (new { vatRate = "23" }, "catalog.request_invalid"),
            (new { vatRate = "23", products = new object?[] { null } }, "catalog.request_invalid"),
            (new { vatRate = "23", all = true, products = chosen }, "catalog.request_invalid"),
            (new { vatRate = "23", all = true, search = new string('a', 101) }, "catalog.request_invalid"),
            (new { vatRate = "23", products = Enumerable.Range(0, 501).Select(_ => new { id = Guid.NewGuid(), version = 1 }) }, "catalog.request_invalid"),
        };
        foreach (var (body, code) in refusals)
        {
            var response = await _sales.PostJsonAsync(Change, body);
            var text = await response.Content.ReadAsStringAsync(Ct);
            Assert.InRange((int) response.StatusCode, 400, 499);
            Assert.Equal(code, await SalesHarness.CodeOf(response));
        }

        Assert.Equal(["np"], await RatesAsync());
    }

    [Fact]
    public async Task The_change_asks_for_both_the_product_right_and_the_vat_right()
    {
        await _sales.CreateProductAsync("A-1", vatRate: "np");
        var writer = await MemberAsync("catalog.read", "catalog.write");
        var rates = await MemberAsync("catalog.read", "catalog.vat.manage");
        var both = await MemberAsync("catalog.write", "catalog.vat.manage");
        var none = await MemberAsync("sales.read");
        var body = new { vatRate = "23", all = true };

        Assert.Equal(HttpStatusCode.Forbidden, (await BffHarness.PostJsonAsync(writer, Change, body)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await BffHarness.PostJsonAsync(rates, Change, body)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await none.GetAsync(List, Ct)).StatusCode);
        Assert.Equal(["np"], await RatesAsync());

        Assert.Equal(HttpStatusCode.OK, (await BffHarness.PostJsonAsync(both, Change, body)).StatusCode);
        Assert.Equal(["23"], await RatesAsync());
    }

    [Fact]
    public async Task Another_companys_products_are_neither_listed_nor_changed()
    {
        var mine = await _sales.CreateProductAsync("A-1", vatRate: "np");
        await using var other = SalesHarness.OnHost(_sales.Handler, "product-vat-rate-other");
        await other.InitializeAsync();

        var page = await other.Client.GetFromJsonAsync<JsonElement>(List, Ct);
        Assert.Equal(0, page.GetProperty("total").GetInt32());

        var named = await other.PostJsonAsync(Change, new { vatRate = "23", products = new[] { new { id = mine, version = 1 } } });
        var result = await named.Content.ReadFromJsonAsync<JsonElement>(Ct);
        Assert.Equal(0, result.GetProperty("changed").GetInt32());
        var left = Assert.Single(result.GetProperty("notChanged").EnumerateArray());
        Assert.Equal("catalog.not_found", left.GetProperty("reason").GetString());
        Assert.Equal(JsonValueKind.Null, left.GetProperty("code").ValueKind);

        var all = await other.PostJsonAsync(Change, new { vatRate = "23", all = true });
        Assert.Equal(0, (await all.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("changed").GetInt32());
        Assert.Equal(["np"], await RatesAsync());
    }

    private async Task<HttpClient> MemberAsync(params string[] permissions)
    {
        var email = $"member-{Guid.NewGuid():N}@example.com";
        Assert.Equal(HttpStatusCode.Created, (await BffHarness.InviteAsync(_sales.Client, email, ["Sales"])).StatusCode);
        await _sales.Handler.AcceptInvitationAsync(email);
        await LocationScopeSetup.GrantAsync(_sales.Handler, _sales.Client, email, permissions);
        var browser = _sales.Handler.NewBrowser();
        await BffHarness.LoginAsync(browser, email);
        return browser;
    }

    private async Task<JsonElement> ListAsync(string query) =>
        await _sales.Client.GetFromJsonAsync<JsonElement>(List + query, Ct);

    private async Task<JsonElement> ChangeAsync(object body)
    {
        var response = await _sales.PostJsonAsync(Change, body);
        Assert.True(response.StatusCode == HttpStatusCode.OK, await response.Content.ReadAsStringAsync(Ct));
        return await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
    }

    private static List<Guid> Ids(JsonElement page) =>
        [.. page.GetProperty("items").EnumerateArray().Select(item => item.GetProperty("id").GetGuid())];

    private static int Version(JsonElement page, Guid product) =>
        page.GetProperty("items").EnumerateArray().Single(item => item.GetProperty("id").GetGuid() == product).GetProperty("version").GetInt32();

    /// <summary>The rate of every product of the company, by code.</summary>
    private async Task<List<string>> RatesAsync()
    {
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        return await TestDatabase.StringsAsync(
            owner,
            $"SELECT vat_rate_code FROM catalog.products WHERE tenant_id = '{_sales.Tenant.Value}' ORDER BY code",
            Ct);
    }
}
