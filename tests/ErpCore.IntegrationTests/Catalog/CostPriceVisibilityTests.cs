using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ErpCore.IntegrationTests.Auth;

namespace ErpCore.IntegrationTests.Catalog;

/// <summary>
/// Who may know about the cost list (GH #775): on every catalog route it does not exist for a member without
/// <c>inventory.cost.read</c>, and the audit trail hides its prices from them. A member who holds it sees both. One host per class, one
/// company per Fact.
/// </summary>
public sealed class CostPriceVisibilityTests(PostgresFixture postgres, SharedHost host)
    : IAsyncLifetime, IClassFixture<PostgresFixture>, IClassFixture<SharedHost>
{
    private const string Price = "7.1234";

    private static readonly string[] Reader = ["catalog.read", "catalog.write", "catalog.prices.post", "reporting.export", "audit.entries.read"];

    private SharedHost.Company _company = null!;

    private Guid _cost;

    private Guid _product;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        await host.EnsureStartedAsync(postgres);
        _company = await host.OpenCompanyAsync("cost-price");
        _cost = (await ReadAsync(_company.Browser, "/api/catalog/price-lists")).EnumerateArray()
            .Single(list => list.GetProperty("name").GetString() == "Cost")
            .GetProperty("id")
            .GetGuid();
        _product = await CreateProductAsync();
        var set = await SetPriceAsync(_company.Browser, Price);
        Assert.True(set.IsSuccessStatusCode, await set.Content.ReadAsStringAsync(Ct));
    }

    public ValueTask DisposeAsync()
    {
        _company.Browser.Dispose();
        return ValueTask.CompletedTask;
    }

    [Theory]
    [InlineData("list")]
    [InlineData("price")]
    [InlineData("set price")]
    [InlineData("export")]
    [InlineData("fill")]
    [InlineData("fill without price")]
    [InlineData("copy from")]
    [InlineData("current prices")]
    public async Task The_cost_list_exists_only_for_a_member_who_may_see_cost(string route)
    {
        using var without = await MemberWithAsync(Reader);
        using var with = await MemberWithAsync([.. Reader, "inventory.cost.read"]);

        switch (route)
        {
            case "list":
                Assert.Equal(["Sales", "Wholesale"], await NamesAsync(without));
                Assert.Equal(["Sales", "Cost", "Wholesale"], await NamesAsync(with));
                break;
            case "price":
                await RefusedAsync(await without.GetAsync(PricePath, Ct), "catalog.price_not_found");
                Assert.Equal(Price, (await ReadAsync(with, PricePath)).GetProperty("unitPrice").GetString());
                break;
            case "set price":
                await RefusedAsync(await SetPriceAsync(without, "1"), "catalog.not_found");
                Assert.Equal(Price, (await ReadAsync(_company.Browser, PricePath)).GetProperty("unitPrice").GetString());
                Assert.Equal(HttpStatusCode.OK, (await SetPriceAsync(with, "8")).StatusCode);
                break;
            case "fill":
                await SameAsUnknownListAsync(without, with, "fill?mode=all&priceListId={0}&on=2026-06-01");
                break;
            case "fill without price":
                await SameAsUnknownListAsync(without, with, "fill?mode=without-price&priceListId={0}&on=2025-06-01", priced: false);
                break;
            case "copy from":
                var sale = (await ReadAsync(with, "/api/catalog/price-lists")).EnumerateArray()
                    .Single(list => list.GetProperty("name").GetString() == "Sales").GetProperty("id").GetGuid();
                await SameAsUnknownListAsync(without, with, $"fill?mode=copy&priceListId={sale}&fromListId={{0}}&on=2026-06-01");
                break;
            case "current prices":
                await SameAsUnknownListAsync(without, with, $"current-prices?productId={_product}&priceListId={{0}}&on=2026-06-01");
                break;
            default:
                Assert.DoesNotContain("Cost", await TextAsync(without, "/api/catalog/price-lists/export?format=csv"), StringComparison.Ordinal);
                Assert.Contains("Cost", await TextAsync(with, "/api/catalog/price-lists/export?format=csv"), StringComparison.Ordinal);
                break;
        }
    }

    [Theory]
    [InlineData("/api/audit/entries?entityType=PriceListItem")]
    [InlineData("/api/audit/entries/export?format=csv&entityType=PriceListItem")]
    public async Task The_audit_trail_hides_every_price_from_a_member_who_may_not_see_cost(string path)
    {
        // A created row (the set-up), an updated one, a deleted one, and one the reader cannot split into fields.
        var updated = await SetPriceAsync(_company.Browser, "7.4321");
        Assert.True(updated.IsSuccessStatusCode, await updated.Content.ReadAsStringAsync(Ct));
        await SeedAuditAsync("Deleted", """[{"field":"UnitPrice","old":"7.5555","new":null},{"field":"ValidFrom","old":"2026-01-01","new":null}]""");
        await SeedAuditAsync("Updated", "\"7.6666\"");
        string[] secrets = ["7.1234", "7.4321", "7.5555", "7.6666"];

        using var without = await MemberWithAsync(Reader);
        using var with = await MemberWithAsync([.. Reader, "inventory.cost.read"]);

        var hidden = await TextAsync(without, path);
        Assert.All(secrets, secret => Assert.DoesNotContain(secret, hidden, StringComparison.Ordinal));
        Assert.Contains("***", hidden, StringComparison.Ordinal);
        Assert.Contains("2026-01-01", hidden, StringComparison.Ordinal);

        var shown = await TextAsync(with, path);
        Assert.All(secrets, secret => Assert.Contains(secret, shown, StringComparison.Ordinal));
        Assert.DoesNotContain("***", shown, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_audit_trail_hides_the_card_price_history_from_a_member_who_may_not_see_cost()
    {
        const string path = "/api/audit/entries?entityType=ProductCardPrice";
        using var without = await MemberWithAsync(Reader);
        using var with = await MemberWithAsync([.. Reader, "inventory.cost.read"]);

        var hidden = await TextAsync(without, path);
        Assert.DoesNotContain(Price, hidden, StringComparison.Ordinal);
        Assert.Contains("***", hidden, StringComparison.Ordinal);
        Assert.Contains(Price, await TextAsync(with, path), StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_price_history_has_no_cost_price_for_a_member_who_may_not_see_cost()
    {
        var path = $"/api/catalog/products/{_product}/price-history";
        using var without = await MemberWithAsync(Reader);
        using var with = await MemberWithAsync([.. Reader, "inventory.cost.read"]);

        var hidden = await ReadAsync(without, path);
        Assert.Equal(0, hidden.GetProperty("total").GetInt32());
        Assert.Empty(hidden.GetProperty("rows").EnumerateArray());
        Assert.Contains(Price, await TextAsync(with, path), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Only_the_admin_adds_a_price_type()
    {
        using var accountant = await AccountantAsync();

        var refused = await BffHarness.PostJsonAsync(accountant, "/api/catalog/price-lists", new { name = "Aksiya", isDefault = false });
        Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
        // Setting a price needs catalog.prices.post (GH #775), which only the admin holds by default.
        Assert.Equal(HttpStatusCode.Forbidden, (await SetPriceAsync(accountant, "9")).StatusCode);

        var created = await BffHarness.PostJsonAsync(_company.Browser, "/api/catalog/price-lists", new { name = "Aksiya", isDefault = false });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
    }

    /// <summary>The cost list and an id nobody has get one answer without the permission; with it the route answers the cost price.</summary>
    private async Task SameAsUnknownListAsync(HttpClient without, HttpClient with, string route, bool priced = true)
    {
        string Path(Guid list) => "/api/catalog/price-setting/" + string.Format(System.Globalization.CultureInfo.InvariantCulture, route, list);
        await RefusedAsync(await without.GetAsync(Path(_cost), Ct), "catalog.not_found");
        await RefusedAsync(await without.GetAsync(Path(Guid.NewGuid()), Ct), "catalog.not_found");
        var shown = await TextAsync(with, Path(_cost));
        Assert.Contains(_product.ToString(), shown, StringComparison.Ordinal);
        Assert.Equal(priced, shown.Contains(Price, StringComparison.Ordinal));
    }

    private string PricePath => $"/api/catalog/price-lists/{_cost}/price?productId={_product}&on=2026-06-01";

    private async Task<HttpResponseMessage> SetPriceAsync(HttpClient browser, string unitPrice)
    {
        // A caller without catalog.settings.manage cannot switch the date rule; its own refusal is what the test then reads.
        await BffHarness.PutJsonAsync(browser, "/api/catalog/price-settings", new { allowPastDates = true });
        return await BffHarness.PutJsonAsync(browser, $"/api/catalog/price-lists/{_cost}/items", new { productId = _product, unitPrice, validFrom = "2026-01-01" });
    }

    private static async Task<List<string?>> NamesAsync(HttpClient browser) =>
        [.. (await ReadAsync(browser, "/api/catalog/price-lists")).EnumerateArray().Select(list => list.GetProperty("name").GetString())];

    private static async Task<string> TextAsync(HttpClient browser, string path)
    {
        var response = await browser.GetAsync(path, Ct);
        var body = await response.Content.ReadAsStringAsync(Ct);
        Assert.True(response.IsSuccessStatusCode, $"{path}: {(int)response.StatusCode} {body}");
        return body;
    }

    private static async Task<JsonElement> ReadAsync(HttpClient browser, string path) => BffHarness.Json(await TextAsync(browser, path));

    private static async Task RefusedAsync(HttpResponseMessage response, string code)
    {
        var body = await response.Content.ReadAsStringAsync(Ct);
        Assert.True(response.StatusCode == HttpStatusCode.NotFound, $"{(int)response.StatusCode} {body}");
        Assert.Equal(code, BffHarness.Json(body).GetProperty("code").GetString());
    }

    private async Task<Guid> CreateProductAsync()
    {
        var response = await BffHarness.PostJsonAsync(
            _company.Browser,
            "/api/metadata/records/product",
            new
            {
                data = new Dictionary<string, object?>
                {
                    ["code"] = "P-1",
                    ["name"] = "Widget",
                    ["kind"] = "goods",
                    ["unit"] = "C62",
                    ["vatRate"] = "23",
                    ["isActive"] = true,
                },
            });
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync(Ct));
        return (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();
    }

    private Task<HttpClient> AccountantAsync() => MemberAsync("Accountant");

    /// <summary>A member of the company whose one role holds just these permissions.</summary>
    private async Task<HttpClient> MemberWithAsync(string[] permissions)
    {
        var role = $"r-{Guid.NewGuid():N}";
        await using (var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct))
        {
            await TestDatabase.ExecuteAsync(
                owner,
                $"INSERT INTO identity.tenant_roles (id, tenant_id, name) VALUES (gen_random_uuid(), '{_company.Tenant.Value}', '{role}')",
                Ct);
            foreach (var permission in permissions)
            {
                await TestDatabase.ExecuteAsync(
                    owner,
                    $"INSERT INTO identity.tenant_role_permissions (role_id, permission, tenant_id) SELECT id, '{permission}', tenant_id FROM identity.tenant_roles WHERE name = '{role}'",
                    Ct);
            }
        }

        return await MemberAsync(role);
    }

    private async Task<HttpClient> MemberAsync(string role)
    {
        var email = $"cost-price-{Guid.NewGuid():N}@example.com";
        Assert.Equal(HttpStatusCode.Created, (await BffHarness.InviteAsync(_company.Browser, email, [role])).StatusCode);
        await host.Harness.AcceptInvitationAsync(_company.Browser, email);
        var browser = host.Harness.NewBrowser();
        await BffHarness.LoginAsync(browser, email);
        return browser;
    }

    private async Task SeedAuditAsync(string action, string changes)
    {
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        await TestDatabase.ExecuteAsync(
            owner,
            $"INSERT INTO audit.entries (id, tenant_id, entity_type, entity_id, action, changes, occurred_at) VALUES (gen_random_uuid(), '{_company.Tenant.Value}', 'PriceListItem', '{Guid.NewGuid()}', '{action}', '{changes}'::jsonb, now())",
            Ct);
    }
}
