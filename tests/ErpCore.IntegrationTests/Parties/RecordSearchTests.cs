using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ErpCore.IntegrationTests.Auth;
using ErpCore.IntegrationTests.Sales;

namespace ErpCore.IntegrationTests.Parties;

/// <summary>
/// The customer and supplier journals search by text and archive instead of delete (GAP-04): <c>q</c> matches the
/// definition's filterable text fields, <c>isActive</c> is a field of both definitions, and an archived customer takes no new invoice.
/// </summary>
public sealed class RecordSearchTests(PostgresFixture postgres) : IAsyncLifetime, IClassFixture<PostgresFixture>
{
    private SalesHarness _sales = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _sales = new SalesHarness(postgres, "record-search");
        await _sales.InitializeAsync();
    }

    public async ValueTask DisposeAsync() => await _sales.DisposeAsync();

    [Fact]
    public async Task Q_searches_the_filterable_text_fields_and_combines_with_where()
    {
        var acme = await _sales.CreateCustomerAsync("Acme Sp. z o.o.");
        var globex = await _sales.CreateCustomerAsync("Globex 100% Ltd", "2222222222");

        Assert.Equal([acme], await IdsAsync("/api/metadata/records/customer?q=ACME"));
        Assert.Equal([globex], await IdsAsync("/api/metadata/records/customer?q=22222"));
        Assert.Equal([globex], await IdsAsync("/api/metadata/records/customer?q=100%25"));
        Assert.Empty(await IdsAsync("/api/metadata/records/customer?q=1_0"));
        Assert.Equal(2, (await IdsAsync("/api/metadata/records/customer?q=%20%20")).Count);

        var where = Uri.EscapeDataString("""[{"field":"country","op":"eq","value":"DE"}]""");
        Assert.Empty(await IdsAsync($"/api/metadata/records/customer?q=acme&where={where}"));

        var product = await _sales.CreateProductAsync("SKU-42");
        Assert.Equal([product], await IdsAsync("/api/metadata/records/product?q=sku-4"));
    }

    [Fact]
    public async Task A_customer_is_active_by_default_and_archiving_hides_it_from_the_active_list_and_from_new_invoices()
    {
        var customer = await _sales.CreateCustomerAsync("Acme Sp. z o.o.");
        var other = await _sales.CreateCustomerAsync("Globex Ltd", "2222222222");
        var record = await _sales.Client.GetFromJsonAsync<JsonElement>($"/api/metadata/records/customer/{customer}", Ct);
        Assert.True(record.GetProperty("data").GetProperty("isActive").GetBoolean());

        var archived = await _sales.PutJsonAsync(
            $"/api/metadata/records/customer/{customer}",
            new
            {
                version = record.GetProperty("version").GetInt32(),
                data = new Dictionary<string, object?>
                {
                    ["name"] = "Acme Sp. z o.o.",
                    ["kind"] = "legal",
                    ["country"] = "PL",
                    ["taxId"] = "1111111111",
                    ["isActive"] = false,
                },
            });
        Assert.True(archived.StatusCode == HttpStatusCode.OK, await archived.Content.ReadAsStringAsync(Ct));
        var after = await _sales.Client.GetFromJsonAsync<JsonElement>($"/api/metadata/records/customer/{customer}", Ct);
        Assert.False(after.GetProperty("data").GetProperty("isActive").GetBoolean());
        Assert.Equal(record.GetProperty("version").GetInt32() + 1, after.GetProperty("version").GetInt32());

        var active = Uri.EscapeDataString("""[{"field":"isActive","op":"eq","value":true}]""");
        Assert.Equal([other], await IdsAsync($"/api/metadata/records/customer?where={active}"));

        // A later edit that leaves the flag out keeps the party archived.
        var renamed = await _sales.PutJsonAsync(
            $"/api/metadata/records/customer/{customer}",
            new
            {
                version = after.GetProperty("version").GetInt32(),
                data = new Dictionary<string, object?> { ["name"] = "Acme 2", ["kind"] = "legal", ["country"] = "PL", ["taxId"] = "1111111111" },
            });
        Assert.Equal(HttpStatusCode.OK, renamed.StatusCode);
        Assert.False((await renamed.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("data").GetProperty("isActive").GetBoolean());

        var warehouse = await _sales.CreateWarehouseAsync();
        var product = await _sales.CreateProductAsync();
        var refused = await _sales.DraftInvoiceAsync(customer, warehouse, product, 1m, 10m);
        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        var body = await refused.Content.ReadFromJsonAsync<JsonElement>(Ct);
        Assert.Equal("sales.customer_invalid", body.GetProperty("code").GetString());
        Assert.Equal("Acme 2", body.GetProperty("customerName").GetString());
    }

    [Fact]
    public async Task A_new_party_starts_active_even_when_the_form_sends_its_unchecked_box()
    {
        // The web form sends every boolean, so a create carries isActive false from the empty checkbox; archiving is an edit only.
        var response = await BffHarness.PostJsonAsync(
            _sales.Client,
            "/api/metadata/records/supplier",
            new { data = new Dictionary<string, object?> { ["name"] = "New Supplier", ["kind"] = "legal", ["country"] = "DE", ["isActive"] = false } });
        Assert.True(response.StatusCode == HttpStatusCode.Created, await response.Content.ReadAsStringAsync(Ct));
        Assert.True((await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("data").GetProperty("isActive").GetBoolean());
    }

    [Fact]
    public async Task Search_ignores_case_in_Azerbaijani_and_Cyrillic_takes_wildcards_literally_and_reaches_every_page()
    {
        var gold = await ProductAsync("QZ-1", "QIZIL üzük");
        var silk = await ProductAsync("IP-1", "İpək ŞƏRF");
        var milk = await ProductAsync("ML-1", "Молоко Їжа");
        var half = await ProductAsync("PC_1", "50% pambıq");
        var more = await ProductAsync("PCX1", "500 PAMBIQ");

        // Dotless and dotted i: the database's own ILIKE does not pair ı with I.
        Assert.Equal([gold], await IdsAsync(Q("qızıl")));
        Assert.Equal([gold], await IdsAsync(Contains("name", "Qızıl")));
        Assert.Equal([silk], await IdsAsync(Q("İPƏK şərf")));
        Assert.Equal([silk], await IdsAsync(Q("ipək")));
        Assert.Equal([silk], await IdsAsync(Contains("code", "ip-1")));
        Assert.Equal([milk], await IdsAsync(Q("МОЛОКО ЇЖА")));
        Assert.Equal([milk], await IdsAsync(Contains("name", "молоко")));

        Assert.Equal([half], await IdsAsync(Contains("code", "C_1")));
        Assert.Equal([half], await IdsAsync(Contains("name", "50%")));

        var first = await _sales.Client.GetFromJsonAsync<JsonElement>($"{Q("pambıq")}&limit=1", Ct);
        var cursor = Uri.EscapeDataString(first.GetProperty("nextCursor").GetString()!);
        Assert.Equal(half, first.GetProperty("items")[0].GetProperty("id").GetGuid());
        Assert.Equal([more], await IdsAsync($"{Q("pambıq")}&limit=1&cursor={cursor}"));

        foreach (var path in new[] { Q("qızıl"), Contains("name", "Qızıl") })
        {
            var csv = await _sales.Client.GetStringAsync(path.Replace("/product?", "/product/export?format=csv&", StringComparison.Ordinal), Ct);
            Assert.Contains("QZ-1", csv, StringComparison.Ordinal);
            Assert.DoesNotContain("IP-1", csv, StringComparison.Ordinal);
            Assert.DoesNotContain("PCX1", csv, StringComparison.Ordinal);
        }

        static string Q(string text) => $"/api/metadata/records/product?q={Uri.EscapeDataString(text)}";

        static string Contains(string field, string text) =>
            "/api/metadata/records/product?where="
            + Uri.EscapeDataString(JsonSerializer.Serialize(new[] { new { field, op = "contains", value = text } }));
    }

    private async Task<Guid> ProductAsync(string code, string name)
    {
        var response = await BffHarness.PostJsonAsync(
            _sales.Client,
            "/api/metadata/records/product",
            new
            {
                data = new Dictionary<string, object?>
                {
                    ["code"] = code,
                    ["name"] = name,
                    ["kind"] = "goods",
                    ["unit"] = "C62",
                    ["vatRate"] = "23",
                },
            });
        Assert.True(response.StatusCode == HttpStatusCode.Created, await response.Content.ReadAsStringAsync(Ct));
        return (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();
    }

    private async Task<List<Guid>> IdsAsync(string path) =>
        [.. (await _sales.Client.GetFromJsonAsync<JsonElement>(path, Ct)).GetProperty("items").EnumerateArray()
            .Select(item => item.GetProperty("id").GetGuid())];
}
