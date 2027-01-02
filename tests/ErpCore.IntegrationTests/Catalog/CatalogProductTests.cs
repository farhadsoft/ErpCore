using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ErpCore.IntegrationTests.Auth;
using ErpCore.SharedKernel;

namespace ErpCore.IntegrationTests.Catalog;

/// <summary>
/// The catalog as a company sees it: the VAT rates of its country, a product created through the generic record form and stored in
/// <c>catalog.products</c>, the one custom field the company added, and the row-level policy that keeps another company's products out.
/// </summary>
public sealed class CatalogProductTests(PostgresFixture postgres) : IAsyncLifetime, IClassFixture<PostgresFixture>
{
    private BffHarness _harness = null!;

    private TenantId _tenant;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _harness = new BffHarness(postgres);
        await _harness.InitializeAsync();
        var admin = $"catalog-{Guid.NewGuid():N}@example.com";
        _tenant = await _harness.SignUpAsync(admin, "Acme");
        await _harness.ConfirmAsync(admin);
        await _harness.LoginAsync(admin);
    }

    public async ValueTask DisposeAsync() => await _harness.DisposeAsync();

    [Fact]
    public async Task A_polish_company_gets_its_six_rates_with_the_two_zero_percent_categories_apart()
    {
        var rates = await _harness.Client.GetFromJsonAsync<JsonElement>("/api/catalog/vat-rates", Ct);

        Assert.Equal(["23", "8", "5", "0", "zw", "np"], rates.EnumerateArray().Select(rate => rate.GetProperty("code").GetString()));
        Assert.Equal(
            "Exempt",
            rates.EnumerateArray().Single(rate => rate.GetProperty("code").GetString() == "zw").GetProperty("category").GetString());
        Assert.Equal(
            "NotSubject",
            rates.EnumerateArray().Single(rate => rate.GetProperty("code").GetString() == "np").GetProperty("category").GetString());
    }

    [Fact]
    public async Task The_price_lists_answer_200_with_the_default_first_then_by_name()
    {
        foreach (var (name, isDefault) in new[] { ("beta", false), ("Zeta", true), ("Alpha", false) })
        {
            var created = await _harness.PostJsonAsync("/api/catalog/price-lists", new { name, isDefault });
            Assert.True(created.StatusCode == HttpStatusCode.Created, await created.Content.ReadAsStringAsync(Ct));
        }

        var response = await _harness.Client.GetAsync("/api/catalog/price-lists", Ct);
        Assert.True(response.StatusCode == HttpStatusCode.OK, await response.Content.ReadAsStringAsync(Ct));
        var lists = (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).EnumerateArray().ToList();

        Assert.True(lists[0].GetProperty("isDefault").GetBoolean());
        Assert.Equal("Zeta", lists[0].GetProperty("name").GetString());
        Assert.Equal(
            ["Alpha", "beta"],
            lists.Skip(1).Select(list => list.GetProperty("name").GetString()).Where(name => name is "Alpha" or "beta"));
    }

    [Fact]
    public async Task The_units_are_the_recommendation_20_codes()
    {
        var units = await _harness.Client.GetFromJsonAsync<JsonElement>("/api/catalog/units", Ct);

        Assert.Equal(
            ["C62", "KGM", "GRM", "LTR", "MTR", "MTK", "HUR", "DAY", "SET", "KMT", "XBX", "XPK", "XRO"],
            units.EnumerateArray().Select(unit => unit.GetProperty("code").GetString()));
    }

    [Fact]
    public async Task A_product_is_stored_in_the_catalog_with_its_custom_value()
    {
        var added = await _harness.PostJsonAsync(
            "/api/metadata/entities/product/overlay",
            new
            {
                baseVersion = 0,
                patch = new object[]
                {
                    new
                    {
                        op = "add",
                        path = "/customFields/-",
                        value = new { name = "x_color", type = "string", label = new { en = "Colour" } },
                    },
                },
            });
        Assert.Equal(HttpStatusCode.Created, added.StatusCode);

        var created = await _harness.PostJsonAsync("/api/metadata/records/product", new { data = Product(code: "P-1", color: "red") });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var product = await created.Content.ReadFromJsonAsync<JsonElement>(Ct);
        var id = product.GetProperty("id").GetGuid();
        Assert.Equal("red", product.GetProperty("data").GetProperty("x_color").GetString());

        // The product lives in the module's own table, not in metadata.records.
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        Assert.Equal(
            ["P-1|Widget|goods|C62|23|true"],
            await TestDatabase.StringsAsync(
                owner,
                $"SELECT code || '|' || name || '|' || kind || '|' || unit_code || '|' || vat_rate_code || '|' || is_active::text FROM catalog.products WHERE id = '{id}'",
                Ct));
        Assert.Equal(
            ["red"],
            await TestDatabase.StringsAsync(owner, $"SELECT custom->>'x_color' FROM catalog.products WHERE id = '{id}'", Ct));
    }

    [Fact]
    public async Task The_list_filters_searches_and_sorts_on_the_products_own_fields_and_the_companys()
    {
        var added = await _harness.PostJsonAsync(
            "/api/metadata/entities/product/overlay",
            new
            {
                baseVersion = 0,
                patch = new object[]
                {
                    new
                    {
                        op = "add",
                        path = "/customFields/-",
                        value = new { name = "x_color", type = "string", label = new { en = "Colour" }, filterable = true, sortable = true },
                    },
                },
            });
        Assert.True(added.StatusCode == HttpStatusCode.Created, await added.Content.ReadAsStringAsync(Ct));

        var apple = await CreateAsync("A-1", "Apple", article: null, color: "green");
        var banana = await CreateAsync("B-2", "Banana", article: "ART-2", color: "red");
        var cherry = await CreateAsync("C-3", "Cherry", article: "ART-1", color: null, kind: "service");

        async Task Matches(Guid[] expected, string field, string op, object value) => Assert.Equal(
            expected,
            await IdsAsync("sort=name&where=" + Uri.EscapeDataString(JsonSerializer.Serialize(new[] { new { field, op, value } }))));

        await Matches([apple], "code", "eq", "A-1");
        await Matches([banana, cherry], "code", "ne", "A-1");
        await Matches([banana], "article", "eq", "ART-2");
        // A product without an article is not "ART-2".
        await Matches([apple, cherry], "article", "ne", "ART-2");
        await Matches([banana, cherry], "article", "contains", "art");
        await Matches([banana, cherry], "article", "in", (string[])["ART-1", "ART-2"]);
        await Matches([cherry], "kind", "eq", "service");
        await Matches([apple, banana, cherry], "isActive", "eq", true);
        await Matches([], "isActive", "ne", true);
        await Matches([banana], "x_color", "eq", "red");
        await Matches([apple, cherry], "x_color", "ne", "red");
        await Matches([apple], "x_color", "contains", "REE");

        Assert.Equal([banana, cherry], await IdsAsync("sort=name&q=art-"));
        Assert.Equal([apple], await IdsAsync("sort=name&q=gree"));

        // Each sort walks its pages one row at a time: the row without the value comes last both ways.
        Assert.Equal([cherry, banana, apple], await WalkAsync("sort=article"));
        Assert.Equal([banana, cherry, apple], await WalkAsync("sort=-article"));
        Assert.Equal([cherry, banana, apple], await WalkAsync("sort=-name"));
        Assert.Equal([apple, banana, cherry], await WalkAsync("sort=x_color"));

        async Task<Guid> CreateAsync(string code, string name, string? article, string? color, string kind = "goods")
        {
            var data = Product(code, color: color);
            data["name"] = name;
            data["kind"] = kind;
            if (article is not null)
            {
                data["article"] = article;
            }

            var created = await _harness.PostJsonAsync("/api/metadata/records/product", new { data });
            Assert.True(created.StatusCode == HttpStatusCode.Created, await created.Content.ReadAsStringAsync(Ct));
            return (await created.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();
        }

        async Task<JsonElement> PageAsync(string query) =>
            await _harness.Client.GetFromJsonAsync<JsonElement>($"/api/metadata/records/product?{query}", Ct);

        static List<Guid> Ids(JsonElement page) =>
            [.. page.GetProperty("items").EnumerateArray().Select(item => item.GetProperty("id").GetGuid())];

        async Task<List<Guid>> IdsAsync(string query) => Ids(await PageAsync(query));

        async Task<List<Guid>> WalkAsync(string query)
        {
            var walked = new List<Guid>();
            var next = string.Empty;
            do
            {
                var page = await PageAsync($"{query}&limit=1{next}");
                walked.AddRange(Ids(page));
                next = page.TryGetProperty("nextCursor", out var cursor) && cursor.GetString() is { } token
                    ? "&cursor=" + Uri.EscapeDataString(token)
                    : string.Empty;
            }
            while (next.Length > 0 && walked.Count < 10);
            return walked;
        }
    }

    [Fact]
    public async Task A_vat_rate_the_country_does_not_have_is_a_field_error()
    {
        var response = await _harness.PostJsonAsync(
            "/api/metadata/records/product",
            new { data = Product(code: "P-2", vatRate: "19") });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        using var problem = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct));
        Assert.Equal("catalog.vat_rate_invalid", problem.RootElement.GetProperty("code").GetString());
        Assert.NotEmpty(problem.RootElement.GetProperty("errors").GetProperty("/vatRate").EnumerateArray());

        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        Assert.Equal(
            0,
            await TestDatabase.CountAsync(owner, $"SELECT count(*) FROM catalog.products WHERE tenant_id = '{_tenant.Value}'", Ct));
    }

    [Fact]
    public async Task A_code_another_product_carries_is_a_conflict_on_create_and_on_save()
    {
        var first = await _harness.PostJsonAsync("/api/metadata/records/product", new { data = Product(code: "P-4") });
        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        var second = await _harness.PostJsonAsync("/api/metadata/records/product", new { data = Product(code: "P-5") });
        Assert.Equal(HttpStatusCode.Created, second.StatusCode);
        var secondId = (await second.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();

        var created = await _harness.PostJsonAsync("/api/metadata/records/product", new { data = Product(code: "P-4") });
        await AssertCodeTakenAsync(created);

        var saved = await _harness.PutJsonAsync(
            $"/api/metadata/records/product/{secondId}",
            new { version = 1, data = Product(code: "P-4") });
        await AssertCodeTakenAsync(saved);

        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        Assert.Equal(
            ["P-4", "P-5"],
            await TestDatabase.StringsAsync(
                owner,
                $"SELECT code FROM catalog.products WHERE tenant_id = '{_tenant.Value}' ORDER BY code",
                Ct));
    }

    private static async Task AssertCodeTakenAsync(HttpResponseMessage response)
    {
        Assert.True(response.StatusCode == HttpStatusCode.Conflict, await response.Content.ReadAsStringAsync(Ct));
        using var problem = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct));
        Assert.Equal("catalog.code_taken", problem.RootElement.GetProperty("code").GetString());
        Assert.NotEmpty(problem.RootElement.GetProperty("errors").GetProperty("/code").EnumerateArray());

        // It names who has the code (decision 174).
        var holder = problem.RootElement.GetProperty("holder");
        Assert.Equal("P-4", holder.GetProperty("code").GetString());
        Assert.Equal("Widget", holder.GetProperty("name").GetString());
        Assert.False(holder.GetProperty("markedForDeletion").GetBoolean());
        Assert.Contains("\"Widget\"", problem.RootElement.GetProperty("title").GetString()!, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_company_sees_its_own_products_only()
    {
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        await TestDatabase.ExecuteAsync(
            owner,
            $"INSERT INTO catalog.products (id, tenant_id, code, name, kind, unit_code, vat_rate_code, is_active, custom, version, created_at, updated_at) VALUES (gen_random_uuid(), '{_tenant.Value}', 'P-3', 'Widget', 'goods', 'C62', '23', true, '{{}}', 1, now(), now())",
            Ct);

        await using var asTenant = await TestDatabase.OpenAppConnectionAsync(postgres.AppConnectionString, _tenant, Ct);
        Assert.Equal(1, await TestDatabase.CountAsync(asTenant, "SELECT count(*) FROM catalog.products", Ct));

        await using var asOther = await TestDatabase.OpenAppConnectionAsync(postgres.AppConnectionString, TenantId.New(), Ct);
        Assert.Equal(0, await TestDatabase.CountAsync(asOther, "SELECT count(*) FROM catalog.products", Ct));
    }

    private static Dictionary<string, object?> Product(string code, string vatRate = "23", string? color = null)
    {
        var data = new Dictionary<string, object?>
        {
            ["code"] = code,
            ["name"] = "Widget",
            ["kind"] = "goods",
            ["unit"] = "C62",
            ["vatRate"] = vatRate,
            ["isActive"] = true,
        };
        if (color is not null)
        {
            data["x_color"] = color;
        }

        return data;
    }
}
