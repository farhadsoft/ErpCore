using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ErpCore.IntegrationTests.Auth;

namespace ErpCore.IntegrationTests.Catalog;

/// <summary>
/// The price list routes (GH #32, item 4): a price is a decimal string in and out, anything else is <c>catalog.price_invalid</c>; the
/// price on a date is the item with the latest <c>validFrom</c> not after it; a company has at most one default list.
/// </summary>
public sealed class PriceListTests(PostgresFixture postgres, SharedHost host) : IAsyncLifetime, IClassFixture<SharedHost>, IClassFixture<PostgresFixture>
{
    private SharedHost.Company _company = null!;

    private HttpClient Client => _company.Browser;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        await host.EnsureStartedAsync(postgres);
        _company = await host.OpenCompanyAsync("price-lists");
    }

    public ValueTask DisposeAsync()
    {
        Client.Dispose();
        return ValueTask.CompletedTask;
    }

    [Fact]
    public async Task A_price_is_a_decimal_string_in_the_answer_and_in_the_price_on_a_date()
    {
        var list = await CreatePriceListAsync("Retail", isDefault: false);
        var product = await CreateProductAsync();

        var set = await SetPriceAsync(list, product, "12.3456", "2026-01-01");

        Assert.True(set.StatusCode == HttpStatusCode.OK, await set.Content.ReadAsStringAsync(Ct));
        var item = await set.Content.ReadFromJsonAsync<JsonElement>(Ct);
        Assert.Equal(JsonValueKind.String, item.GetProperty("unitPrice").ValueKind);
        Assert.Equal("12.3456", item.GetProperty("unitPrice").GetString());
        Assert.Equal("2026-01-01", item.GetProperty("validFrom").GetString());

        var price = await PriceOnAsync(list, product, "2026-01-01");
        Assert.Equal(JsonValueKind.String, price.GetProperty("unitPrice").ValueKind);
        Assert.Equal("12.3456", price.GetProperty("unitPrice").GetString());
    }

    [Fact]
    public async Task A_price_that_is_a_JSON_number_is_400_and_one_negative_or_not_a_decimal_is_price_invalid_and_nothing_is_stored()
    {
        var list = await CreatePriceListAsync("Retail", isDefault: false);
        var product = await CreateProductAsync();

        // A JSON number may already have passed through a double on the sender's side, so a price is only ever a string. The number
        // is refused while the body is read, before the service runs, so it carries the framework's 400 and no catalog code.
        var number = await BffHarness.PutJsonAsync(
            Client,
            $"/api/catalog/price-lists/{list}/items",
            new { productId = product, unitPrice = 12.5m, validFrom = "2026-01-01" });
        Assert.Equal(HttpStatusCode.BadRequest, number.StatusCode);

        foreach (var unitPrice in new[] { "-0.01", "ten", "1e3", "1,5" })
        {
            var response = await SetPriceAsync(list, product, unitPrice, "2026-01-01");

            var body = await response.Content.ReadAsStringAsync(Ct);
            Assert.True(response.StatusCode == HttpStatusCode.BadRequest, $"{unitPrice}: {(int)response.StatusCode} {body}");
            using var problem = JsonDocument.Parse(body);
            Assert.True(
                problem.RootElement.TryGetProperty("code", out var code) && code.GetString() == "catalog.price_invalid",
                $"{unitPrice}: {body}");
            Assert.True(problem.RootElement.GetProperty("errors").TryGetProperty("/unitPrice", out _), $"{unitPrice}: {body}");
        }

        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        Assert.Equal(
            0,
            await TestDatabase.CountAsync(owner, $"SELECT count(*) FROM catalog.price_list_items WHERE product_id = '{product}'", Ct));
    }

    [Theory]
    [InlineData("a\u0000b")]
    [InlineData("a\u0001b")]
    [InlineData("two\nlines")]
    public async Task A_name_with_a_control_character_is_refused_and_no_list_is_made(string name)
    {
        var before = await Client.GetStringAsync("/api/catalog/price-lists", Ct);

        var response = await BffHarness.PostJsonAsync(Client, "/api/catalog/price-lists", new { name, isDefault = false });

        var body = await response.Content.ReadAsStringAsync(Ct);
        Assert.True(response.StatusCode == HttpStatusCode.BadRequest, $"{(int) response.StatusCode}: {body}");
        using var problem = JsonDocument.Parse(body);
        Assert.Equal("catalog.price_list_name_characters", problem.RootElement.GetProperty("code").GetString());
        Assert.True(problem.RootElement.GetProperty("errors").TryGetProperty("/name", out _), body);
        Assert.Equal(before, await Client.GetStringAsync("/api/catalog/price-lists", Ct));
    }

    [Fact]
    public async Task The_price_on_a_date_is_the_item_with_the_latest_valid_from_not_after_it()
    {
        var list = await CreatePriceListAsync("Retail", isDefault: false);
        var product = await CreateProductAsync();

        // Written out of date order, so the answer cannot come from the insertion order.
        foreach (var (validFrom, unitPrice) in new[] { ("2026-03-01", "12"), ("2026-06-01", "15"), ("2026-01-01", "10") })
        {
            var set = await SetPriceAsync(list, product, unitPrice, validFrom);
            Assert.True(set.StatusCode == HttpStatusCode.OK, await set.Content.ReadAsStringAsync(Ct));
        }

        foreach (var (on, expected) in new[]
                 {
                     ("2026-01-01", "10"),
                     ("2026-02-28", "10"),
                     ("2026-03-01", "12"),
                     ("2026-05-31", "12"),
                     ("2026-06-01", "15"),
                     ("2027-12-31", "15"),
                 })
        {
            var price = await PriceOnAsync(list, product, on);
            Assert.True(expected == price.GetProperty("unitPrice").GetString(), $"on {on}: {price}");
        }

        var before = await Client.GetAsync($"/api/catalog/price-lists/{list}/price?productId={product}&on=2025-12-31", Ct);
        Assert.Equal(HttpStatusCode.NotFound, before.StatusCode);
        using var problem = JsonDocument.Parse(await before.Content.ReadAsStringAsync(Ct));
        Assert.Equal("catalog.price_not_found", problem.RootElement.GetProperty("code").GetString());
    }

    [Fact]
    public async Task A_new_default_list_clears_the_old_one_so_the_company_keeps_exactly_one()
    {
        var first = await CreatePriceListAsync("Retail", isDefault: true);
        var second = await CreatePriceListAsync("Bulk", isDefault: true);
        var plain = await CreatePriceListAsync("Export", isDefault: false);

        var lists = (await Client.GetFromJsonAsync<JsonElement>("/api/catalog/price-lists", Ct)).EnumerateArray().ToList();
        Assert.Equal(
            [second],
            lists.Where(list => list.GetProperty("isDefault").GetBoolean()).Select(list => list.GetProperty("id").GetGuid()));
        Assert.Contains(first, lists.Select(list => list.GetProperty("id").GetGuid()));
        Assert.Contains(plain, lists.Select(list => list.GetProperty("id").GetGuid()));

        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        Assert.Equal(
            1,
            await TestDatabase.CountAsync(
                owner,
                $"SELECT count(*) FROM catalog.price_lists WHERE tenant_id = '{_company.Tenant.Value}' AND is_default",
                Ct));
    }

    [Fact]
    public async Task A_list_says_which_standard_one_it_is_and_the_companys_own_says_none()
    {
        var own = await CreatePriceListAsync("Own prices", isDefault: false);

        var lists = (await Client.GetFromJsonAsync<JsonElement>("/api/catalog/price-lists", Ct)).EnumerateArray().ToList();

        Assert.Equal(
            ["cost", "sale", "wholesale"],
            lists.Select(list => list.GetProperty("standardKind").GetString()).OfType<string>().Order(StringComparer.Ordinal));
        Assert.Equal(
            JsonValueKind.Null,
            lists.Single(list => list.GetProperty("id").GetGuid() == own).GetProperty("standardKind").ValueKind);
    }

    [Fact]
    public async Task A_name_the_price_file_could_not_tell_apart_is_refused_and_no_list_is_made()
    {
        await CreatePriceListAsync("Retail", isDefault: false);
        await CreatePriceListAsync("=Promo", isDefault: false);
        var before = await NamesAsync();

        // "Wholesale" is a standard list of the company; "'=Promo" is what the download writes for "=Promo".
        foreach (var (name, status, code) in new[]
                 {
                     ("Kod", HttpStatusCode.BadRequest, "catalog.price_list_name_reserved"),
                     (" kod ", HttpStatusCode.BadRequest, "catalog.price_list_name_reserved"),
                     ("AD", HttpStatusCode.BadRequest, "catalog.price_list_name_reserved"),
                     ("Retail", HttpStatusCode.Conflict, "catalog.price_list_name_taken"),
                     (" RETAIL", HttpStatusCode.Conflict, "catalog.price_list_name_taken"),
                     ("Wholesale", HttpStatusCode.Conflict, "catalog.price_list_name_taken"),
                     ("'=Promo", HttpStatusCode.Conflict, "catalog.price_list_name_taken"),
                 })
        {
            var response = await BffHarness.PostJsonAsync(Client, "/api/catalog/price-lists", new { name, isDefault = true });

            var body = await response.Content.ReadAsStringAsync(Ct);
            Assert.True(response.StatusCode == status, $"{name}: {(int)response.StatusCode} {body}");
            using var problem = JsonDocument.Parse(body);
            Assert.True(problem.RootElement.GetProperty("code").GetString() == code, $"{name}: {body}");
            Assert.True(problem.RootElement.GetProperty("errors").TryGetProperty("/name", out _), $"{name}: {body}");
        }

        Assert.Equal(before, await NamesAsync());

        async Task<string[]> NamesAsync() =>
            (await Client.GetFromJsonAsync<JsonElement>("/api/catalog/price-lists", Ct)).EnumerateArray()
                .Select(list => $"{list.GetProperty("name").GetString()}|{list.GetProperty("isDefault").GetBoolean()}")
                .ToArray();
    }

    // These tests set prices on fixed past dates; the date rule (GH #775) is tested in PriceSettingTests.
    private async Task<HttpResponseMessage> SetPriceAsync(Guid list, Guid product, string unitPrice, string validFrom)
    {
        await BffHarness.PutJsonAsync(Client, "/api/catalog/price-settings", new { allowPastDates = true });
        return await BffHarness.PutJsonAsync(
            Client,
            $"/api/catalog/price-lists/{list}/items",
            new { productId = product, unitPrice, validFrom });
    }

    private async Task<JsonElement> PriceOnAsync(Guid list, Guid product, string on)
    {
        var response = await Client.GetAsync($"/api/catalog/price-lists/{list}/price?productId={product}&on={on}", Ct);
        Assert.True(response.StatusCode == HttpStatusCode.OK, $"on {on}: {await response.Content.ReadAsStringAsync(Ct)}");
        return await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
    }

    private async Task<Guid> CreatePriceListAsync(string name, bool isDefault)
    {
        var response = await BffHarness.PostJsonAsync(Client, "/api/catalog/price-lists", new { name, isDefault });
        Assert.True(response.StatusCode == HttpStatusCode.Created, await response.Content.ReadAsStringAsync(Ct));
        return (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();
    }

    private async Task<Guid> CreateProductAsync()
    {
        var response = await BffHarness.PostJsonAsync(
            Client,
            "/api/metadata/records/product",
            new
            {
                data = new Dictionary<string, object?>
                {
                    ["code"] = $"P{Guid.NewGuid():N}"[..9],
                    ["name"] = "Widget",
                    ["kind"] = "goods",
                    ["unit"] = "C62",
                    ["vatRate"] = "23",
                    ["isActive"] = true,
                },
            });
        Assert.True(response.StatusCode == HttpStatusCode.Created, await response.Content.ReadAsStringAsync(Ct));
        return (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();
    }
}
