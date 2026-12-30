using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ErpCore.IntegrationTests.Auth;

namespace ErpCore.IntegrationTests.Catalog;

/// <summary>The refusals of <c>POST /api/catalog/products/{id}/barcodes</c> (GH #32, item 10): a refused barcode is not stored.</summary>
public sealed class BarcodeApiTests(PostgresFixture postgres, SharedHost host) : IAsyncLifetime, IClassFixture<SharedHost>, IClassFixture<PostgresFixture>
{
    private const string Ean13 = "4006381333931";

    private HttpClient _client = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        await host.EnsureStartedAsync(postgres);
        _client = (await host.OpenCompanyAsync("barcodes")).Browser;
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

        await AssertRefusedAsync(await AddAsync(other, Ean13, "ean13"), HttpStatusCode.Conflict, "catalog.barcode_taken", "/code");

        var kept = Assert.Single((await ByCodeAsync(Ean13)).EnumerateArray());
        Assert.Equal(holder, kept.GetProperty("productId").GetGuid());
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
