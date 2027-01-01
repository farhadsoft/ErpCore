using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ErpCore.IntegrationTests.Auth;

namespace ErpCore.IntegrationTests.Catalog;

/// <summary>The refusals of <c>POST /api/catalog/products/{id}/barcodes</c> (GH #32, item 10): a refused barcode is not stored.</summary>
public sealed class BarcodeApiTests(PostgresFixture postgres, SharedHost host) : IAsyncLifetime, IClassFixture<SharedHost>, IClassFixture<PostgresFixture>
{
    private const string Ean13 = "4006381333931";

    private SharedHost.Company _company = null!;

    private HttpClient _client = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        await host.EnsureStartedAsync(postgres);
        _company = await host.OpenCompanyAsync("barcodes");
        _client = _company.Browser;
    }

    public ValueTask DisposeAsync()
    {
        _client.Dispose();
        return ValueTask.CompletedTask;
    }

    [Fact]
    public async Task A_barcode_another_product_carries_is_409_barcode_taken_and_stays_with_its_product()
    {
        var holder = await ProductAsync("P-1");
        var other = await ProductAsync("P-2");
        var added = await AddAsync(holder, Ean13, "ean13");
        Assert.Equal(HttpStatusCode.Created, added.StatusCode);

        var refused = await AddAsync(other, Ean13, "ean13");
        await AssertRefusedAsync(refused, HttpStatusCode.Conflict, "catalog.barcode_taken", "/code");
        Assert.Equal(
            $"The barcode {Ean13} is already on P-1 Widget. Remove it from that product, or use another barcode.",
            await TitleAsync(refused));

        var kept = Assert.Single((await ByCodeAsync(Ean13)).EnumerateArray());
        Assert.Equal(holder, kept.GetProperty("productId").GetGuid());
    }

    [Fact]
    public async Task A_barcode_the_product_already_has_says_there_is_nothing_to_add()
    {
        var product = await ProductAsync("P-1");
        Assert.Equal(HttpStatusCode.Created, (await AddAsync(product, Ean13, "ean13")).StatusCode);

        var refused = await AddAsync(product, Ean13, "ean13");

        await AssertRefusedAsync(refused, HttpStatusCode.Conflict, "catalog.barcode_taken", "/code");
        Assert.Equal($"This product already has the barcode {Ean13}. There is nothing to add.", await TitleAsync(refused));
    }

    [Fact]
    public async Task A_member_who_may_not_read_products_is_not_told_which_one_holds_the_barcode()
    {
        var holder = await ProductAsync("P-1");
        var other = await ProductAsync("P-2");
        Assert.Equal(HttpStatusCode.Created, (await AddAsync(holder, Ean13, "ean13")).StatusCode);
        using var writer = await MemberWithAsync("catalog.write");

        var refused = await BffHarness.PostJsonAsync(
            writer, $"/api/catalog/products/{other}/barcodes", new { code = Ean13, kind = "ean13" });

        await AssertRefusedAsync(refused, HttpStatusCode.Conflict, "catalog.barcode_taken", "/code");
        Assert.Equal($"Another product already carries the barcode {Ean13}. Use another barcode.", await TitleAsync(refused));
        Assert.DoesNotContain("Widget", await refused.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("4006381333932", "ean13", "/code")]
    [InlineData("96385073", "ean8", "/code")]
    [InlineData("12345", "qr", "/kind")]
    public async Task An_invalid_barcode_is_400_barcode_invalid_at_its_field_and_nothing_is_stored(string code, string kind, string field)
    {
        var product = await ProductAsync("P-1");

        await AssertRefusedAsync(await AddAsync(product, code, kind), HttpStatusCode.BadRequest, "catalog.barcode_invalid", field);

        Assert.Equal(0, (await ByCodeAsync(code)).GetArrayLength());
    }

    private static async Task<string?> TitleAsync(HttpResponseMessage response) =>
        (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("title").GetString();

    private async Task<HttpClient> MemberWithAsync(params string[] permissions)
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

        var email = $"barcodes-{Guid.NewGuid():N}@example.com";
        Assert.Equal(HttpStatusCode.Created, (await BffHarness.InviteAsync(_company.Browser, email, [role])).StatusCode);
        await host.Harness.AcceptInvitationAsync(email);
        var browser = host.Harness.NewBrowser();
        await BffHarness.LoginAsync(browser, email);
        return browser;
    }

    private Task<HttpResponseMessage> AddAsync(Guid product, string code, string kind) =>
        BffHarness.PostJsonAsync(_client, $"/api/catalog/products/{product}/barcodes", new { code, kind });

    private async Task<JsonElement> ByCodeAsync(string code) =>
        await _client.GetFromJsonAsync<JsonElement>($"/api/catalog/barcodes?code={code}", Ct);

    private async Task<Guid> ProductAsync(string code)
    {
        var response = await BffHarness.PostJsonAsync(
            _client,
            "/api/metadata/records/product",
            new
            {
                data = new Dictionary<string, object?>
                {
                    ["code"] = code,
                    ["name"] = "Widget",
                    ["kind"] = "goods",
                    ["unit"] = "C62",
                    ["vatRate"] = "23",
                    ["isActive"] = true,
                },
            });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();
    }

    private static async Task AssertRefusedAsync(HttpResponseMessage response, HttpStatusCode status, string code, string field)
    {
        var body = await response.Content.ReadAsStringAsync(Ct);
        Assert.True(response.StatusCode == status, $"{(int)response.StatusCode} {body}");
        using var problem = JsonDocument.Parse(body);
        Assert.Equal(code, problem.RootElement.GetProperty("code").GetString());
        Assert.True(problem.RootElement.GetProperty("errors").TryGetProperty(field, out _), body);
    }
}
