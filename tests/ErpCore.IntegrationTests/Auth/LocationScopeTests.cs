using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using ErpCore.Infrastructure.Authorization;
using ErpCore.IntegrationTests.Sales;
using Microsoft.Extensions.DependencyInjection;
using static ErpCore.IntegrationTests.Auth.LocationScopeSetup;

namespace ErpCore.IntegrationTests.Auth;

/// <summary>
/// What a member limited to some locations gets (GH #620), on the host as it ships: the limit cannot yet be saved through the API,
/// so the tests write its rows. <see cref="LocationScopeSaveTests"/> covers the saving.
/// </summary>
public sealed partial class LocationScopeTests(PostgresFixture postgres) : IAsyncLifetime, IClassFixture<PostgresFixture>
{
    private BffHarness _harness = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static readonly string[] SalesRole = ["Sales"];

    /// <summary>One row per Filtered route of <see cref="LocationScopeTable"/>.</summary>
    public static TheoryData<string> FilteredRoutes() => new(LocationScopeTable.Keys(LocationScopeTable.Filtered));

    public ValueTask InitializeAsync()
    {
        _harness = new BffHarness(postgres);
        return _harness.InitializeAsync();
    }

    public async ValueTask DisposeAsync() => await _harness.DisposeAsync();

    [Fact]
    public async Task A_limited_member_is_refused_on_every_refused_route_and_reaches_the_others()
    {
        var admin = await CompanyAsync(_harness);
        var member = await MemberAsync(_harness, admin, "Sales");
        var every = _harness.Factory.Services.GetRequiredService<PermissionSet>().All;
        await GrantAsync(_harness, admin, member.Email, [.. every]);
        Assert.Equal(HttpStatusCode.OK, (await member.Browser.GetAsync("/api/reporting/dashboard", Ct)).StatusCode);

        await RestrictAsync(_harness, member.Email, await WarehouseAsync(admin));

        List<string> wrong = [];
        foreach (var (key, declared) in LocationScopeTable.Expected())
        {
            var (method, route) = (key.Split(' ')[0], key.Split(' ')[1]);
            using var response = await SendAsync(member.Browser, method, "/api" + Filled(route));
            var code = await CodeAsync(response);
            var refused = response.StatusCode == HttpStatusCode.Forbidden && code == DataScopeMiddleware.OutOfScopeCode;
            if (declared == DataScopeClass.Refused ? !refused : response.StatusCode == HttpStatusCode.Forbidden)
            {
                wrong.Add($"{key} ({declared}): {(int)response.StatusCode} {code}");
            }
        }

        Assert.True(wrong.Count == 0, string.Join("; ", wrong));
    }

    [Fact]
    public async Task A_limited_member_is_refused_by_the_mcp_endpoint()
    {
        var admin = await CompanyAsync(_harness);
        var member = await MemberAsync(_harness, admin, "Sales");
        var bearer = await AccessTokenAsync(member.Browser);
        using (var before = await InitializeMcpAsync(bearer))
        {
            Assert.Equal(HttpStatusCode.OK, before.StatusCode);
        }

        await RestrictAsync(_harness, member.Email);

        using var after = await InitializeMcpAsync(bearer);
        await AssertProblemAsync(HttpStatusCode.Forbidden, DataScopeMiddleware.OutOfScopeCode, after);
    }

    [Theory]
    [MemberData(nameof(FilteredRoutes))]
    public async Task A_filtered_route_shows_a_limited_member_nothing_of_another_shop(string route)
    {
        // A new Filtered route needs its own check here.
        Assert.Equal("GET /search/", route);
        var company = SalesHarness.OnHost(_harness, "scope-search");
        await company.InitializeAsync();
        var own = await company.CreateWarehouseAsync("SHOPA");
        var other = await company.CreateWarehouseAsync("SHOPB");
        var customer = await company.CreateCustomerAsync("Kappa Trade", "1111111111");
        var product = await company.CreateProductAsync("KAP-1");
        await company.ReceiveAsync(other, product, 5m, 10m);
        var invoice = await company.DraftAsync(customer, other, product, 1m, 20m);
        var number = (await company.PostAndReadAsync(invoice)).GetProperty("number").GetString()!;
        var seller = await MemberAsync(_harness, company.Client, "Sales");

        var before = await SearchAsync(seller.Browser, number);
        Assert.Equal(invoice, Assert.Single(before.GetProperty("documents").EnumerateArray()).GetProperty("id").GetGuid());

        await RestrictAsync(_harness, seller.Email, own);

        // No document at all yet: filtering documents to the member's own shops comes with the sales filter.
        Assert.False((await SearchAsync(seller.Browser, number)).TryGetProperty("documents", out _));
        Assert.Single((await SearchAsync(seller.Browser, "Kappa")).GetProperty("customers").EnumerateArray());
        Assert.Single((await SearchAsync(seller.Browser, "KAP-1")).GetProperty("products").EnumerateArray());
        Assert.Single((await SearchAsync(company.Client, number)).GetProperty("documents").EnumerateArray());
    }

    [Fact]
    public async Task Stock_of_another_shop_carries_no_cost_for_a_limited_member()
    {
        var admin = await CompanyAsync(_harness);
        var own = await WarehouseAsync(admin);
        var other = await WarehouseAsync(admin);
        var product = await CreatedAsync(admin, "/api/metadata/records/product", new
        {
            data = new Dictionary<string, object?>
            {
                ["code"] = "STK-1",
                ["name"] = "Widget",
                ["kind"] = "goods",
                ["unit"] = "C62",
                ["vatRate"] = "23",
                ["isActive"] = true,
            },
        });
        foreach (var (warehouse, quantity) in new[] { (own, "3"), (other, "4") })
        {
            var receipt = await BffHarness.PostJsonAsync(
                admin,
                "/api/inventory/receipts",
                new { warehouseId = warehouse, lines = new[] { new { productId = product, quantity, unitCost = "7" } } });
            Assert.Equal(HttpStatusCode.Created, receipt.StatusCode);
        }

        var seller = await MemberAsync(_harness, admin, "Sales");
        var accountant = await MemberAsync(_harness, admin, "Accountant");
        var keeper = await MemberAsync(_harness, admin, "Warehouse");
        var freeKeeper = await MemberAsync(_harness, admin, "Warehouse");
        await RestrictAsync(_harness, seller.Email, own);
        await RestrictAsync(_harness, keeper.Email, own);

        var user = await keeper.Browser.GetFromJsonAsync<JsonElement>("/bff/user", Ct);
        Assert.True(user.GetProperty("restrictLocations").GetBoolean());
        Assert.Equal([own], Warehouses(user));
        var free = await freeKeeper.Browser.GetFromJsonAsync<JsonElement>("/bff/user", Ct);
        Assert.False(free.GetProperty("restrictLocations").GetBoolean());
        Assert.Empty(Warehouses(free));

        // Member, warehouse, quantity, whether the cost is shown.
        (string Who, HttpClient Browser, Guid Warehouse, string Quantity, bool Cost)[] reads =
        [
            ("seller, own shop", seller.Browser, own, "3.0000", false),
            ("seller, other shop", seller.Browser, other, "4.0000", false),
            ("accountant, first shop", accountant.Browser, own, "3.0000", true),
            ("accountant, second shop", accountant.Browser, other, "4.0000", true),
            ("limited with the cost right, own shop", keeper.Browser, own, "3.0000", true),
            ("limited with the cost right, other shop", keeper.Browser, other, "4.0000", false),
            ("unlimited with the cost right, first shop", freeKeeper.Browser, own, "3.0000", true),
            ("unlimited with the cost right, second shop", freeKeeper.Browser, other, "4.0000", true),
        ];
        List<string> wrong = [];
        foreach (var (who, browser, warehouse, quantity, cost) in reads)
        {
            var balance = await browser.GetFromJsonAsync<JsonElement>($"/api/inventory/balances?warehouseId={warehouse}&productId={product}", Ct);
            Assert.Equal(quantity, balance.GetProperty("quantity").GetString());
            foreach (var name in new[] { "totalCost", "averageCost" })
            {
                var shown = balance.TryGetProperty(name, out var value) && value.ValueKind != JsonValueKind.Null;
                if (shown != cost)
                {
                    wrong.Add($"{who}: {name} {(shown ? "shown" : "missing")}");
                }
            }
        }

        Assert.True(wrong.Count == 0, string.Join("; ", wrong));
    }

    [Fact]
    public async Task A_limit_cannot_be_saved_yet_and_lifting_one_can()
    {
        var admin = await CompanyAsync(_harness);
        var warehouse = await WarehouseAsync(admin);
        var seller = await MemberAsync(_harness, admin, "Sales");
        var membership = await MembershipAsync(admin, seller.Email);

        await AssertProblemAsync(
            HttpStatusCode.Conflict, "identity.location_scope_not_available", await PutScopeAsync(admin, membership, true, warehouse));
        Assert.False((await ListedAsync(admin, seller.Email)).GetProperty("restrictLocations").GetBoolean());
        Assert.Equal(HttpStatusCode.NoContent, (await PutScopeAsync(admin, membership, false)).StatusCode);

        // A body that does not say is not read as lifting the limit.
        await AssertProblemAsync(
            HttpStatusCode.BadRequest,
            "identity.scope_invalid",
            await BffHarness.PutJsonAsync(admin, $"/api/identity/members/{membership}/scope", new { }));

        var invited = $"scope-{Guid.NewGuid():N}@example.com";
        await AssertProblemAsync(
            HttpStatusCode.Conflict,
            "identity.location_scope_not_available",
            await BffHarness.PostJsonAsync(
                admin,
                "/api/identity/members/invitations",
                new { email = invited, roles = SalesRole, restrictLocations = true, warehouseIds = new[] { warehouse } }));
        var members = await admin.GetFromJsonAsync<JsonElement>("/api/identity/members", Ct);
        Assert.DoesNotContain(members.EnumerateArray(), member => member.GetProperty("email").GetString() == invited);
    }

    [Fact]
    public async Task A_holder_of_every_permission_is_never_limited()
    {
        var admin = await CompanyAsync(_harness);
        var second = await MemberAsync(_harness, admin, "Admin");
        var membership = await MembershipAsync(admin, second.Email);

        // Its own error, decided before the refusal of any limit.
        await AssertProblemAsync(
            HttpStatusCode.Conflict, "identity.member_has_full_access", await PutScopeAsync(admin, membership, true));

        // Even with rows that say otherwise.
        await RestrictAsync(_harness, second.Email);
        Assert.Equal(HttpStatusCode.OK, (await second.Browser.GetAsync("/api/reporting/dashboard", Ct)).StatusCode);
        var user = await second.Browser.GetFromJsonAsync<JsonElement>("/bff/user", Ct);
        Assert.False(user.GetProperty("restrictLocations").GetBoolean());
        Assert.False((await ListedAsync(admin, second.Email)).GetProperty("restrictLocations").GetBoolean());
    }

    private static string Filled(string route) =>
        Parameter().Replace(route, match => match.Groups[1].Value switch
        {
            "code" => "23",
            "role" => "receivable",
            "name" or "entity" => "customer",
            _ => Guid.CreateVersion7().ToString(),
        });

    [GeneratedRegex(@"\{(\w+)(?::\w+)?\}")]
    private static partial Regex Parameter();

    private static async Task<HttpResponseMessage> SendAsync(HttpClient browser, string method, string path)
    {
        using var request = new HttpRequestMessage(new HttpMethod(method), path);
        if (method != "GET")
        {
            request.Headers.Add("X-XSRF-TOKEN", await BffHarness.XsrfTokenAsync(browser));
            request.Content = JsonContent.Create(new { });
        }

        return await browser.SendAsync(request, Ct);
    }

    private static async Task<JsonElement> SearchAsync(HttpClient browser, string text) =>
        await browser.GetFromJsonAsync<JsonElement>($"/api/search?q={Uri.EscapeDataString(text)}", Ct);

    private async Task<HttpResponseMessage> InitializeMcpAsync(string bearer)
    {
        var client = _harness.Factory.CreateClient(new() { BaseAddress = new Uri(BffHarness.PublicOrigin) });
        using var request = new HttpRequestMessage(HttpMethod.Post, "/mcp")
        {
            Content = new StringContent(
                """{"jsonrpc":"2.0","id":1,"method":"initialize","params":{"protocolVersion":"2025-06-18","capabilities":{},"clientInfo":{"name":"tests","version":"1.0"}}}""",
                Encoding.UTF8,
                "application/json"),
        };
        request.Headers.Accept.ParseAdd("application/json");
        request.Headers.Accept.ParseAdd("text/event-stream");
        request.Headers.Authorization = new("Bearer", bearer);
        return await client.SendAsync(request, Ct);
    }

    private async Task<string> AccessTokenAsync(HttpClient browser)
    {
        var code = await _harness.AuthorizationCodeAsync(browser, "openid email profile offline_access");
        var tokens = await _harness.RedeemAsync(code);
        Assert.Equal(HttpStatusCode.OK, tokens.StatusCode);
        return BffHarness.Json(await tokens.Content.ReadAsStringAsync(Ct)).GetProperty("access_token").GetString()!;
    }
}
