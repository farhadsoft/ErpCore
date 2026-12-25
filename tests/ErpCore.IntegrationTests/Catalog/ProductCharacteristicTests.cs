using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using ErpCore.Infrastructure.Tenancy;
using ErpCore.IntegrationTests.Auth;
using ErpCore.IntegrationTests.Sales;
using ErpCore.Modules.Catalog.Contracts;
using ErpCore.SharedKernel;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace ErpCore.IntegrationTests.Catalog;

/// <summary>
/// The values of a product's characteristic (plan 58 part B, PR C1): the list on the product card, its audit trail and row-level
/// security, and the "find or create value" contract other modules call. Nothing sets the product's tick yet, so the tests set it in
/// the database.
/// </summary>
public sealed class ProductCharacteristicTests(PostgresFixture postgres, SharedHost host)
    : IAsyncLifetime, IClassFixture<SharedHost>, IClassFixture<PostgresFixture>
{
    private BffHarness _harness = null!;

    private SalesHarness _company = null!;

    private Guid _product;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _harness = await host.EnsureStartedAsync(postgres);
        _company = SalesHarness.OnHost(_harness, "values");
        await _company.InitializeAsync();
        _product = await TrackedProductAsync(_company, "P-1");
    }

    public async ValueTask DisposeAsync() => await _company.DisposeAsync();

    [Fact]
    public async Task A_value_is_listed_renamed_and_deactivated_and_each_change_is_on_record()
    {
        var red = await CreateAsync(_company, _product, "  Red  ", "Red");
        await CreateAsync(_company, _product, "Blue", "Blue");

        var changed = await PutAsync(_company, _product, red, new { value = "Crimson", isActive = false, version = 1 });
        Assert.Equal(HttpStatusCode.OK, changed.StatusCode);
        // A card read before that change can neither rename the value nor switch it back on.
        await AssertRefusedAsync(
            await PutAsync(_company, _product, red, new { value = "Red", isActive = true, version = 1 }),
            HttpStatusCode.Conflict,
            "catalog.characteristic_stale");
        await AssertRefusedAsync(
            await PutAsync(_company, _product, red, new { value = "Crimson", isActive = true }),
            HttpStatusCode.Conflict,
            "catalog.characteristic_stale");
        // The same body again changes nothing, so it adds nothing to the record.
        Assert.Equal(HttpStatusCode.OK, (await PutAsync(_company, _product, red, new { value = "Crimson", isActive = false, version = 2 })).StatusCode);

        // A deactivated value stays in the list: an old line may still name it.
        Assert.Equal([("Blue", true), ("Crimson", false)], await ListAsync(_company, _product));

        // The harness clock is frozen, so both rows carry the same occurred_at; the id (UUIDv7) says which came first.
        var record = await OwnerRowsAsync(
            $"SELECT action || ' ' || changes::text FROM audit.entries WHERE tenant_id = '{_company.Tenant.Value}' AND entity_type = 'ProductCharacteristic' AND entity_id LIKE '%{red}%' ORDER BY occurred_at, id");
        Assert.Equal(2, record.Count);
        Assert.StartsWith("Created", record[0], StringComparison.Ordinal);
        Assert.Contains("Red", record[0], StringComparison.Ordinal);
        Assert.StartsWith("Updated", record[1], StringComparison.Ordinal);
        Assert.All(["Crimson", "Red", "Value", "IsActive"], word => Assert.Contains(word, record[1], StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_value_is_taken_once_per_product_whatever_its_case()
    {
        await CreateAsync(_company, _product, "İpək", "İpək");
        var other = await CreateAsync(_company, _product, "Cotton", "Cotton");

        await AssertRefusedAsync(await PostAsync(_company, _product, " ipək "), HttpStatusCode.Conflict, "catalog.characteristic_value_taken");
        await AssertRefusedAsync(
            await PutAsync(_company, _product, other, new { value = "İPƏK", isActive = true, version = 1 }),
            HttpStatusCode.Conflict,
            "catalog.characteristic_value_taken");
        Assert.Equal([("Cotton", true), ("İpək", true)], await ListAsync(_company, _product));
        await CreateAsync(_company, _product, "qırmızı", "qırmızı");
        await AssertRefusedAsync(await PostAsync(_company, _product, "QIRMIZI"), HttpStatusCode.Conflict, "catalog.characteristic_value_taken");

        var second = await TrackedProductAsync(_company, "P-2");
        await CreateAsync(_company, second, "İpək", "İpək");
    }

    [Fact]
    public async Task A_value_needs_a_product_that_tracks_one_and_is_changed_under_its_own_product()
    {
        var plain = await _company.CreateProductAsync("PLAIN");
        await AssertRefusedAsync(await PostAsync(_company, plain, "Red"), HttpStatusCode.UnprocessableEntity, "catalog.characteristics_not_tracked");
        await AssertRefusedAsync(await PostAsync(_company, Guid.CreateVersion7(), "Red"), HttpStatusCode.NotFound, "catalog.not_found");
        await AssertRefusedAsync(
            await _company.Client.GetAsync(Values(Guid.CreateVersion7()), Ct), HttpStatusCode.NotFound, "catalog.not_found");
        Assert.Empty(await ListAsync(_company, plain));

        var red = await CreateAsync(_company, _product, "Red", "Red");
        var second = await TrackedProductAsync(_company, "P-2");
        await AssertRefusedAsync(
            await PutAsync(_company, second, red, new { value = "Theirs", isActive = true, version = 1 }),
            HttpStatusCode.NotFound,
            "catalog.characteristic_not_found");
        Assert.Equal([("Red", true)], await ListAsync(_company, _product));
    }

    [Theory]
    [InlineData("""{}""")]
    [InlineData("""{"value":"   "}""")]
    [InlineData("""{"value":"Re\u0000d"}""")]
    [InlineData("""{"value":"Re\nd"}""")]
    [InlineData("""{"value":"\u202EdeR"}""")]
    [InlineData("""{"value":"Re\u200Bd"}""")]
    [InlineData("""{"value":"Re\u2028d"}""")]
    [InlineData("""{"value":"Re\u2029d"}""")]
    [InlineData("""{"value":"Re\uD800d"}""")]
    [InlineData("""{"value":"Re\uFFFEd"}""")]
    [InlineData("""{"value":"01234567890123456789012345678901234567890123456789012345678901234567890123456789012345678901234567890"}""")]
    public async Task A_bad_value_is_a_400_and_adds_nothing(string body)
    {
        using var content = new StringContent(body, Encoding.UTF8, "application/json");
        using var request = new HttpRequestMessage(HttpMethod.Post, Values(_product)) { Content = content };
        request.Headers.Add("X-XSRF-TOKEN", await BffHarness.XsrfTokenAsync(_company.Client));

        var refused = await _company.Client.SendAsync(request, Ct);

        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        Assert.Empty(await ListAsync(_company, _product));
    }

    [Fact]
    public async Task A_value_of_100_characters_is_taken_and_a_change_without_the_flag_is_refused()
    {
        var longest = new string('a', 100);
        var id = await CreateAsync(_company, _product, longest, longest);

        await AssertRefusedAsync(
            await PutAsync(_company, _product, id, new { value = "Short", version = 1 }), HttpStatusCode.BadRequest, "catalog.characteristic_invalid");

        Assert.Equal([(longest, true)], await ListAsync(_company, _product));
    }

    [Fact]
    public async Task Two_changes_at_once_keep_one_and_tell_the_other_the_value_changed()
    {
        var id = await CreateAsync(_company, _product, "Red", "Red");

        var answers = await TableLockRace.RunAsync(
            postgres.MigrationsConnectionString,
            "catalog.product_characteristics",
            Ct,
            () => PutAsync(_company, _product, id, new { value = "Crimson", isActive = true, version = 1 }),
            () => PutAsync(_company, _product, id, new { value = "Scarlet", isActive = true, version = 1 }));

        Assert.Single(answers, answer => answer.StatusCode == HttpStatusCode.OK);
        await AssertRefusedAsync(
            Assert.Single(answers, answer => answer.StatusCode != HttpStatusCode.OK), HttpStatusCode.Conflict, "catalog.characteristic_stale");
    }

    [Fact]
    public async Task A_product_that_tracks_a_characteristic_cannot_become_a_service()
    {
        var record = await _company.Client.GetFromJsonAsync<JsonElement>($"/api/metadata/records/product/{_product}", Ct);
        var refused = await _company.PutJsonAsync(
            $"/api/metadata/records/product/{_product}",
            new
            {
                data = new Dictionary<string, object?>
                {
                    ["code"] = "P-1",
                    ["name"] = "Widget",
                    ["kind"] = "service",
                    ["unit"] = "C62",
                    ["vatRate"] = "23",
                    ["isActive"] = true,
                },
                version = record.GetProperty("version").GetInt32(),
            });

        await AssertRefusedAsync(refused, HttpStatusCode.BadRequest, "catalog.kind_tracks_characteristic");
        Assert.Equal(["goods"], await OwnerRowsAsync($"SELECT kind FROM catalog.products WHERE id = '{_product}'"));
    }

    [Fact]
    public async Task Another_company_can_neither_read_nor_write_the_values()
    {
        var mine = await CreateAsync(_company, _product, "Red", "Red");
        await using var other = SalesHarness.OnHost(_harness, "values-other");
        await other.InitializeAsync();
        var theirs = await TrackedProductAsync(other, "P-1");

        await AssertRefusedAsync(await other.Client.GetAsync(Values(_product), Ct), HttpStatusCode.NotFound, "catalog.not_found");
        await AssertRefusedAsync(await PostAsync(other, _product, "Planted"), HttpStatusCode.NotFound, "catalog.not_found");
        await AssertRefusedAsync(
            await PutAsync(other, _product, mine, new { value = "Planted", isActive = true, version = 1 }),
            HttpStatusCode.NotFound,
            "catalog.characteristic_not_found");
        Assert.Equal("catalog.not_found", (await FindOrCreateAsync(other.Tenant, _product, "Red")).Error?.Code);

        // Under the application's own database login, whatever the query asks for.
        await using var app = await TestDatabase.OpenAppConnectionAsync(postgres.AppConnectionString, other.Tenant, Ct);
        Assert.Equal(0, await TestDatabase.CountAsync(app, $"SELECT count(*) FROM catalog.product_characteristics WHERE id = '{mine}'", Ct));
        Assert.Equal(0, await TestDatabase.ExecuteAsync(app, $"UPDATE catalog.product_characteristics SET value = 'Theirs' WHERE id = '{mine}'", Ct));

        var planted = await Assert.ThrowsAsync<PostgresException>(() => TestDatabase.ExecuteAsync(app, Insert(_company.Tenant.Value, _product), Ct));
        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, planted.SqlState);
        Assert.Contains("row-level security", planted.MessageText, StringComparison.Ordinal);

        // A row of their own company cannot point at this company's product: the key carries the company.
        var foreign = await Assert.ThrowsAsync<PostgresException>(() => TestDatabase.ExecuteAsync(app, Insert(other.Tenant.Value, _product), Ct));
        Assert.Equal(PostgresErrorCodes.ForeignKeyViolation, foreign.SqlState);
        Assert.Equal(1, await TestDatabase.ExecuteAsync(app, Insert(other.Tenant.Value, theirs), Ct));

        var deleted = await Assert.ThrowsAsync<PostgresException>(() => TestDatabase.ExecuteAsync(app, "DELETE FROM catalog.product_characteristics", Ct));
        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, deleted.SqlState);
        Assert.Equal([("Red", true)], await ListAsync(_company, _product));
    }

    [Fact]
    public async Task Find_or_create_gives_the_same_value_for_the_same_text()
    {
        var card = await CreateAsync(_company, _product, "Red", "Red");

        Assert.Equal(card, (await FindOrCreateAsync(_company.Tenant, _product, "  rED ")).Value);
        var created = (await FindOrCreateAsync(_company.Tenant, _product, " İpək ")).Value;
        Assert.Equal(created, (await FindOrCreateAsync(_company.Tenant, _product, "ipək")).Value);

        var dotless = (await FindOrCreateAsync(_company.Tenant, _product, "qırmızı")).Value;
        Assert.Equal(dotless, (await FindOrCreateAsync(_company.Tenant, _product, "QIRMIZI")).Value);
        Assert.Equal([("Red", true), ("qırmızı", true), ("İpək", true)], (await ListAsync(_company, _product)).OrderBy(row => row.Value, StringComparer.Ordinal));
        var record = await OwnerRowsAsync(
            $"SELECT action FROM audit.entries WHERE tenant_id = '{_company.Tenant.Value}' AND entity_type = 'ProductCharacteristic' AND entity_id LIKE '%{created}%'");
        Assert.Equal(["Created"], record);
    }

    [Fact]
    public async Task Find_or_create_refuses_a_product_of_no_company_or_one_that_tracks_nothing()
    {
        var plain = await _company.CreateProductAsync("PLAIN");

        Assert.Equal("catalog.not_found", (await FindOrCreateAsync(_company.Tenant, Guid.CreateVersion7(), "Red")).Error?.Code);
        Assert.Equal("catalog.characteristics_not_tracked", (await FindOrCreateAsync(_company.Tenant, plain, "Red")).Error?.Code);
        Assert.Empty(await RowsAsync());
    }

    [Theory]
    [InlineData(null)]
    [InlineData("   ")]
    [InlineData("Re\0d")]
    [InlineData("Re\u200Bd")]
    [InlineData("Re\u2028d")]
    [InlineData("half")]
    public async Task Find_or_create_refuses_a_bad_text(string? text)
    {
        // Half a surrogate pair cannot be written as test data, so it is built here.
        var sent = text == "half" ? "Re" + (char)0xD800 + "d" : text;
        Assert.Equal("catalog.characteristic_invalid", (await FindOrCreateAsync(_company.Tenant, _product, sent)).Error?.Code);
        Assert.Empty(await RowsAsync());
    }

    [Fact]
    public async Task Find_or_create_refuses_a_text_over_100_characters()
    {
        Assert.Equal("catalog.characteristic_invalid", (await FindOrCreateAsync(_company.Tenant, _product, new string('a', 101))).Error?.Code);
        Assert.Empty(await RowsAsync());
    }

    [Fact]
    public async Task Find_or_create_refuses_a_deactivated_value_by_name()
    {
        var red = await CreateAsync(_company, _product, "Red", "Red");
        Assert.Equal(HttpStatusCode.OK, (await PutAsync(_company, _product, red, new { value = "Red", isActive = false, version = 1 })).StatusCode);

        var refused = await FindOrCreateAsync(_company.Tenant, _product, "red");

        Assert.Equal("catalog.characteristic_inactive", refused.Error?.Code);
        Assert.Contains("Red", refused.Error?.Message, StringComparison.Ordinal);
        Assert.Equal([("Red", false)], await ListAsync(_company, _product));
    }

    [Fact]
    public async Task Two_saves_at_once_of_one_new_value_return_the_one_row()
    {
        var answers = await TableLockRace.RunAsync(
            postgres.MigrationsConnectionString,
            "catalog.product_characteristics",
            Ct,
            () => SavedAsync("Red"),
            () => SavedAsync("RED"));

        var ids = new List<string>();
        foreach (var answer in answers)
        {
            Assert.Equal(HttpStatusCode.OK, answer.StatusCode);
            ids.Add(await answer.Content.ReadAsStringAsync(Ct));
        }

        Assert.Equal(ids[0], ids[1]);
        Assert.Single(await RowsAsync());

        // The contract's answer as a response, which is what the race helper watches.
        async Task<HttpResponseMessage> SavedAsync(string text)
        {
            var saved = await FindOrCreateAsync(_company.Tenant, _product, text);
            return new HttpResponseMessage(saved.IsSuccess ? HttpStatusCode.OK : HttpStatusCode.Conflict)
            {
                Content = new StringContent(saved.IsSuccess ? saved.Value.ToString() : saved.Error!.Code),
            };
        }
    }

    private static string Values(Guid product) => $"/api/catalog/products/{product}/characteristics";

    private static string Insert(Guid tenant, Guid product) =>
        "INSERT INTO catalog.product_characteristics (id, tenant_id, product_id, value, normalized_value, is_active, version, created_at, updated_at) "
        + $"VALUES ('{Guid.CreateVersion7()}', '{tenant}', '{product}', 'Planted', 'PLANTED', true, 1, now(), now())";

    /// <summary>A product whose tick is set in the database: no route sets it until every stock writer carries the value.</summary>
    private async Task<Guid> TrackedProductAsync(SalesHarness company, string code)
    {
        var product = await company.CreateProductAsync(code);
        await using var app = await TestDatabase.OpenAppConnectionAsync(postgres.AppConnectionString, company.Tenant, Ct);
        Assert.Equal(1, await TestDatabase.ExecuteAsync(app, $"UPDATE catalog.products SET has_characteristics = true WHERE id = '{product}'", Ct));
        return product;
    }

    /// <summary>Calls the contract as another module would: in a scope of the host with the company published, and no permission.</summary>
    private async Task<Result<Guid>> FindOrCreateAsync(TenantId tenant, Guid product, string? text)
    {
        await using var scope = _harness.Factory.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<TenantContext>().Current = tenant;
        return await scope.ServiceProvider.GetRequiredService<IProductCharacteristics>().FindOrCreateAsync(product, text, Ct);
    }

    private static Task<HttpResponseMessage> PostAsync(SalesHarness company, Guid product, string value) =>
        company.PostJsonAsync(Values(product), new { value });

    private static Task<HttpResponseMessage> PutAsync(SalesHarness company, Guid product, Guid id, object body) =>
        company.PutJsonAsync($"{Values(product)}/{id}", body);

    private static async Task<Guid> CreateAsync(SalesHarness company, Guid product, string value, string stored)
    {
        var created = await PostAsync(company, product, value);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var view = await created.Content.ReadFromJsonAsync<JsonElement>(Ct);
        Assert.Equal(stored, view.GetProperty("value").GetString());
        Assert.True(view.GetProperty("isActive").GetBoolean());
        return view.GetProperty("id").GetGuid();
    }

    private static async Task<List<(string Value, bool IsActive)>> ListAsync(SalesHarness company, Guid product) =>
    [
        .. (await company.Client.GetFromJsonAsync<JsonElement>(Values(product), Ct)).EnumerateArray()
            .Select(row => (row.GetProperty("value").GetString()!, row.GetProperty("isActive").GetBoolean())),
    ];

    private static async Task AssertRefusedAsync(HttpResponseMessage response, HttpStatusCode status, string code)
    {
        Assert.Equal(status, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
        Assert.Equal(code, problem.GetProperty("code").GetString());
    }

    private Task<List<string>> RowsAsync() =>
        OwnerRowsAsync($"SELECT value FROM catalog.product_characteristics WHERE tenant_id = '{_company.Tenant.Value}'");

    private async Task<List<string>> OwnerRowsAsync(string sql)
    {
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        return await TestDatabase.StringsAsync(owner, sql, Ct);
    }
}
