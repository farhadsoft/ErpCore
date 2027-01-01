using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ErpCore.IntegrationTests.Auth;
using ErpCore.SharedKernel;

namespace ErpCore.IntegrationTests.Catalog;

/// <summary>The price document and product card calls of one company, as the screens make them.</summary>
internal sealed class PriceDocumentApi(PostgresFixture postgres, SharedHost host, SharedHost.Company company) : IDisposable
{
    public const string Documents = "/api/catalog/price-setting/documents";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public SharedHost.Company Company => company;

    public HttpClient Admin => company.Browser;

    public Guid Sales { get; private set; }

    public Guid Cost { get; private set; }

    public Guid Wholesale { get; private set; }

    /// <summary>The company's day on the host's clock, not the machine's.</summary>
    public DateOnly Today => CompanyTime.Today(host.Harness.Clock.UtcNow, CompanyTime.DefaultZone("PL"));

    public static async Task<PriceDocumentApi> OpenAsync(PostgresFixture postgres, SharedHost host, string name)
    {
        await host.EnsureStartedAsync(postgres);
        var api = new PriceDocumentApi(postgres, host, await host.OpenCompanyAsync(name));
        var lists = (await ReadAsync(api.Admin, "/api/catalog/price-lists")).EnumerateArray()
            .ToDictionary(list => list.GetProperty("name").GetString()!, list => list.GetProperty("id").GetGuid());
        (api.Sales, api.Cost, api.Wholesale) = (lists["Sales"], lists["Cost"], lists["Wholesale"]);
        return api;
    }

    public void Dispose() => Admin.Dispose();

    public async Task<(Guid Id, string Code)> ProductAsync()
    {
        var code = $"P{Guid.NewGuid():N}"[..9];
        var response = await BffHarness.PostJsonAsync(
            Admin,
            "/api/metadata/records/product",
            new { data = new Dictionary<string, object?> { ["code"] = code, ["name"] = $"Widget {code}", ["kind"] = "goods", ["unit"] = "C62", ["vatRate"] = "23", ["isActive"] = true } });
        Assert.True(response.StatusCode == HttpStatusCode.Created, await response.Content.ReadAsStringAsync(Ct));
        return ((await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid(), code);
    }

    /// <summary>A draft whose lists are the ones its rows name; a null price is an empty box.</summary>
    public async Task<Guid> DraftAsync(DateOnly date, (Guid Product, (Guid List, string? Price)[] Prices)[] rows, bool zeroPricesOff = true)
    {
        var response = await BffHarness.PostJsonAsync(Admin, Documents, new
        {
            documentDate = Day(date),
            comment = string.Empty,
            zeroPricesOff,
            priceListIds = rows.SelectMany(row => row.Prices).Select(price => price.List).Distinct().ToArray(),
            lines = rows.Select(row => new { productId = row.Product, cells = row.Prices.Select(price => new { priceListId = price.List, newUnitPrice = price.Price }).ToArray() }).ToArray(),
        });
        var text = await response.Content.ReadAsStringAsync(Ct);
        Assert.True(response.StatusCode == HttpStatusCode.Created, text);
        return BffHarness.Json(text).GetProperty("id").GetGuid();
    }

    public Task<HttpResponseMessage> PostRawAsync(Guid id) => BffHarness.PostJsonAsync(Admin, $"{Documents}/{id}/post", new { });

    public async Task<JsonElement> PostAsync(Guid id) => await OkAsync(await PostRawAsync(id));

    public async Task<JsonElement> UnpostAsync(Guid id) => await OkAsync(await BffHarness.PostJsonAsync(Admin, $"{Documents}/{id}/unpost", new { }));

    public Task<HttpResponseMessage> CardRawAsync(Guid list, Guid product, string price, DateOnly date) =>
        BffHarness.PutJsonAsync(Admin, $"/api/catalog/price-lists/{list}/items", new { productId = product, unitPrice = price, validFrom = Day(date) });

    public async Task CardAsync(Guid list, Guid product, string price, DateOnly date) => await OkAsync(await CardRawAsync(list, product, price, date));

    public static async Task<JsonElement> ReadAsync(HttpClient client, string path) => await OkAsync(await client.GetAsync(path, Ct));

    /// <summary>The body of a refusal with the given status and code.</summary>
    public static async Task<JsonElement> RefusedAsync(HttpResponseMessage response, HttpStatusCode status, string code)
    {
        var text = await response.Content.ReadAsStringAsync(Ct);
        Assert.True(response.StatusCode == status, $"{(int)response.StatusCode} {text}");
        var body = BffHarness.Json(text);
        Assert.Equal(code, body.GetProperty("code").GetString());
        return body;
    }

    public static string Day(DateOnly date) => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    /// <summary>A member of the company whose one role holds just these permissions.</summary>
    public async Task<HttpClient> MemberWithAsync(params string[] permissions)
    {
        var role = $"r-{Guid.NewGuid():N}";
        await using (var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct))
        {
            await TestDatabase.ExecuteAsync(owner, $"INSERT INTO identity.tenant_roles (id, tenant_id, name) VALUES (gen_random_uuid(), '{company.Tenant.Value}', '{role}')", Ct);
            foreach (var permission in permissions)
            {
                await TestDatabase.ExecuteAsync(
                    owner,
                    $"INSERT INTO identity.tenant_role_permissions (role_id, permission, tenant_id) SELECT id, '{permission}', tenant_id FROM identity.tenant_roles WHERE name = '{role}'",
                    Ct);
            }
        }

        var email = $"price-doc-{Guid.NewGuid():N}@example.com";
        Assert.Equal(HttpStatusCode.Created, (await BffHarness.InviteAsync(Admin, email, [role])).StatusCode);
        await host.Harness.AcceptInvitationAsync(email);
        var browser = host.Harness.NewBrowser();
        await BffHarness.LoginAsync(browser, email);
        return browser;
    }

    private static async Task<JsonElement> OkAsync(HttpResponseMessage response)
    {
        var text = await response.Content.ReadAsStringAsync(Ct);
        Assert.True(response.StatusCode == HttpStatusCode.OK, $"{(int)response.StatusCode} {text}");
        return BffHarness.Json(text);
    }
}
