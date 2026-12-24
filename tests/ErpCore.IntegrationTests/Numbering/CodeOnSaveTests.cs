using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ErpCore.IntegrationTests.Auth;
using ErpCore.SharedKernel;

namespace ErpCore.IntegrationTests.Numbering;

/// <summary>
/// A product or warehouse saved without a code gets the next one of the company's rule (GH #771, PR 3), over HTTP. Every Theory runs for
/// both catalogs. The rule itself is in <see cref="CodeRuleEndpointsTests"/>. "Somebody else" in a race is a second database connection
/// that holds its transaction open.
/// </summary>
public sealed class CodeOnSaveTests(PostgresFixture postgres) : IAsyncLifetime, IClassFixture<PostgresFixture>
{
    private const string Product = "/api/catalog/settings/product-code";

    private const string Warehouse = "/api/inventory/settings/warehouse-code";

    private BffHarness _harness = null!;
    private HttpClient _browser = null!;
    private TenantId _tenant;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _harness = new BffHarness(postgres);
        await _harness.InitializeAsync();
        await SignInNewCompanyAsync();
    }

    public async ValueTask DisposeAsync() => await _harness.DisposeAsync();

    [Theory]
    [InlineData(Product, "P-00001", "P-00002")]
    [InlineData(Warehouse, "A-001", "A-002")]
    public async Task A_record_without_a_code_gets_the_next_one_and_a_typed_code_is_kept(string route, string first, string second)
    {
        Assert.Equal(first, await CreatedAsync(route, null));
        Assert.Equal("own code", await CreatedAsync(route, "own code"));
        Assert.Equal(second, await CreatedAsync(route, "   "));

        Assert.Equal([first, second, "own code"], await CodesAsync(route));
    }

    [Theory]
    [InlineData(Product)]
    [InlineData(Warehouse)]
    public async Task A_typed_code_is_skipped_and_the_count_moves_past_a_typed_batch(string route)
    {
        Assert.Equal(HttpStatusCode.OK, (await PutRuleAsync(route)).StatusCode);
        Assert.Equal("P-00001", await CreatedAsync(route, null));
        await CreatedAsync(route, "P-00002");
        Assert.Equal("P-00003", await CreatedAsync(route, null));

        // The next number is taken and so are more after it than a save tries one by one.
        await TypeManyAsync(route, 4, 150);

        Assert.Equal("P-00151", await CreatedAsync(route, null));
    }

    [Theory]
    [InlineData(Product)]
    [InlineData(Warehouse)]
    public async Task The_first_code_follows_the_codes_typed_before_it_and_is_the_one_the_preview_showed(string route)
    {
        Assert.Equal(HttpStatusCode.OK, (await PutRuleAsync(route)).StatusCode);
        await TypeManyAsync(route, 1, 500);
        var shown = (await _browser.GetFromJsonAsync<JsonElement>(route + "/preview", Ct)).GetProperty("next").GetString();

        Assert.Equal("P-00501", shown);
        Assert.Equal(shown, await CreatedAsync(route, null));
    }

    [Theory]
    [InlineData(Product)]
    [InlineData(Warehouse)]
    public async Task With_the_rule_off_an_empty_code_is_422_and_a_typed_one_is_saved(string route)
    {
        Assert.Equal(HttpStatusCode.OK, (await PutRuleAsync(route, enabled: false)).StatusCode);

        await AssertRefusedAsync(await CreateAsync(route, null), HttpStatusCode.UnprocessableEntity, "numbering.code_series_disabled");
        Assert.Equal("typed", await CreatedAsync(route, "typed"));

        Assert.Equal(["typed"], await CodesAsync(route));
    }

    [Theory]
    [InlineData(Product)]
    [InlineData(Warehouse)]
    public async Task Emptying_the_code_of_a_saved_record_is_refused(string route)
    {
        var created = await CreateAsync(route, "KEEP-1");
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var id = (await created.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();

        var saved = route == Product
            ? await BffHarness.PutJsonAsync(_browser, $"/api/metadata/records/product/{id}", new { version = 1, data = ProductData(string.Empty) })
            : await BffHarness.PutJsonAsync(_browser, $"/api/inventory/warehouses/{id}", new { code = string.Empty, name = "Anbar", isActive = true, version = 1 });

        Assert.Equal(HttpStatusCode.BadRequest, saved.StatusCode);
        Assert.Equal(["KEEP-1"], await CodesAsync(route));
    }

    [Theory]
    [InlineData(Product)]
    [InlineData(Warehouse)]
    public async Task Saves_at_the_same_time_get_codes_of_their_own(string route)
    {
        Assert.Equal(HttpStatusCode.OK, (await PutRuleAsync(route)).StatusCode);

        var codes = await Task.WhenAll(Enumerable.Range(0, 6).Select(_ => CreatedAsync(route, null)));

        Assert.Equal(["P-00001", "P-00002", "P-00003", "P-00004", "P-00005", "P-00006"], codes.Order(StringComparer.Ordinal));
    }

    [Theory]
    [InlineData(Product, "P-00001")]
    [InlineData(Warehouse, "A-001")]
    public async Task Two_companies_at_the_same_time_both_get_their_first_code(string route, string first)
    {
        var one = _browser;
        await SignInNewCompanyAsync();

        var codes = await Task.WhenAll(CreatedAsync(route, null, one), CreatedAsync(route, null, _browser));

        Assert.Equal([first, first], codes);
    }

    [Theory]
    [InlineData(Product)]
    [InlineData(Warehouse)]
    public async Task Codes_typed_in_another_company_do_not_move_the_count(string route)
    {
        Assert.Equal(HttpStatusCode.OK, (await PutRuleAsync(route)).StatusCode);
        await TypeManyAsync(route, 1, 500);
        var theirs = _browser;
        await SignInNewCompanyAsync();
        Assert.Equal(HttpStatusCode.OK, (await PutRuleAsync(route)).StatusCode);

        Assert.Equal("P-00001", await CreatedAsync(route, null));
        Assert.Equal("P-00501", await CreatedAsync(route, null, theirs));
    }

    [Theory]
    [InlineData(Product, "P-00001")]
    [InlineData(Warehouse, "A-001")]
    public async Task A_save_that_fails_uses_up_no_code(string route, string first)
    {
        // The database refuses this name, so the save fails after the code was taken.
        await ExecuteAsync($"ALTER TABLE {TableOf(route)} ADD CONSTRAINT ck_test_name CHECK (name <> 'refused')");
        Assert.Equal(HttpStatusCode.InternalServerError, (await CreateAsync(route, null, name: "refused")).StatusCode);
        if (route == Product)
        {
            Assert.Equal(HttpStatusCode.BadRequest, (await CreateAsync(route, null, unit: "no such unit")).StatusCode);
        }

        Assert.Equal(first, await CreatedAsync(route, null));
    }

    [Theory]
    [InlineData(Product)]
    [InlineData(Warehouse)]
    public async Task A_code_somebody_types_during_the_save_is_left_to_them_and_the_next_one_is_used(string route)
    {
        Assert.Equal(HttpStatusCode.OK, (await PutRuleAsync(route)).StatusCode);
        await CreatedAsync(route, "P-00007");
        await using var other = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        await using var transaction = await other.BeginTransactionAsync(Ct);
        await TestDatabase.ExecuteAsync(other, InsertSql(route, 8, 8), Ct);

        var saving = CreatedAsync(route, null);
        await WaitUntilASaveIsBlockedAsync();
        await transaction.CommitAsync(Ct);

        Assert.Equal("P-00009", await saving);
        Assert.Equal(["P-00007", "P-00008", "P-00009"], await CodesAsync(route));
    }

    [Theory]
    [InlineData(Product)]
    [InlineData(Warehouse)]
    public async Task A_save_that_waits_too_long_for_a_code_is_409_and_can_be_repeated(string route)
    {
        Assert.Equal(HttpStatusCode.OK, (await PutRuleAsync(route)).StatusCode);
        await using var other = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        await using var transaction = await other.BeginTransactionAsync(Ct);
        await TestDatabase.ExecuteAsync(other, InsertSql(route, 1, 1), Ct);

        // The save waits on the unique index, not on the counter: five seconds, then it gives up.
        var refused = await CreateAsync(route, null).WaitAsync(TimeSpan.FromSeconds(20), Ct);

        await AssertRefusedAsync(refused, HttpStatusCode.Conflict, "numbering.series_busy");
        await transaction.RollbackAsync(Ct);
        Assert.Empty(await CodesAsync(route));
        Assert.Equal("P-00001", await CreatedAsync(route, null));
    }

    [Theory]
    [InlineData(Product)]
    [InlineData(Warehouse)]
    public async Task Typed_codes_longer_than_the_rules_digits_can_use_up_the_series(string route)
    {
        Assert.Equal(HttpStatusCode.OK, (await PutRuleAsync(route, digits: 1)).StatusCode);
        await TypeManyAsync(route, 10, 30);

        await AssertRefusedAsync(await CreateAsync(route, null), HttpStatusCode.Conflict, "catalog.code_series_exhausted");

        Assert.Equal(21, (await CodesAsync(route)).Count);
    }

    [Fact]
    public async Task The_definition_and_the_schema_of_a_product_follow_the_rule_at_once()
    {
        await AssertCodeFieldAsync(required: false);

        Assert.Equal(HttpStatusCode.OK, (await PutRuleAsync(Product, enabled: false)).StatusCode);
        await AssertCodeFieldAsync(required: true);

        Assert.Equal(HttpStatusCode.OK, (await PutRuleAsync(Product, version: 1)).StatusCode);
        await AssertCodeFieldAsync(required: false);
    }

    /// <summary>With the rule on <c>code</c> is optional and marked <c>autoCode</c>; with it off it is required and carries no mark.</summary>
    private async Task AssertCodeFieldAsync(bool required)
    {
        var definition = await _browser.GetFromJsonAsync<JsonElement>("/api/metadata/entities/product", Ct);
        var field = definition.GetProperty("fields").EnumerateArray().Single(entry => entry.GetProperty("name").GetString() == "code");
        Assert.Equal(required, field.GetProperty("required").GetBoolean());
        Assert.Equal(!required, field.TryGetProperty("autoCode", out var marked) && marked.GetBoolean());

        var schema = await _browser.GetFromJsonAsync<JsonElement>("/api/metadata/entities/product/schema", Ct);
        Assert.Equal(required, schema.GetProperty("required").EnumerateArray().Any(name => name.GetString() == "code"));
        Assert.Equal(
            !required,
            schema.GetProperty("properties").GetProperty("code").TryGetProperty("autoCode", out var schemaMark) && schemaMark.GetBoolean());
    }

    private static async Task AssertRefusedAsync(HttpResponseMessage response, HttpStatusCode status, string code)
    {
        var text = await response.Content.ReadAsStringAsync(Ct);
        Assert.True(response.StatusCode == status, $"expected {(int)status} {code}, got {(int)response.StatusCode}: {text}");
        var problem = BffHarness.Json(text);
        Assert.Equal(code, problem.GetProperty("code").GetString());
        Assert.Equal(["/code"], problem.GetProperty("errors").EnumerateObject().Select(error => error.Name));
    }

    /// <summary>Returns once a statement in this database waits for another transaction.</summary>
    private async Task WaitUntilASaveIsBlockedAsync()
    {
        await using var watcher = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        await Eventually.UntilAsync(
            async cancellationToken => await TestDatabase.CountAsync(
                watcher,
                "SELECT count(*) FROM pg_stat_activity WHERE datname = current_database() AND wait_event_type = 'Lock'",
                cancellationToken),
            waiting => waiting > 0,
            "the save waiting for the other transaction",
            Ct);
    }

    private async Task SignInNewCompanyAsync()
    {
        var admin = $"save-{Guid.NewGuid():N}@example.com";
        _tenant = await _harness.SignUpAsync(admin, "Kod MMC", country: "AZ", currency: "AZN");
        await _harness.ConfirmAsync(admin);
        _browser = _harness.NewBrowser();
        await BffHarness.LoginAsync(_browser, admin);
    }

    /// <summary>Saves the rule <c>P-</c> for the route's catalog.</summary>
    private Task<HttpResponseMessage> PutRuleAsync(string route, int digits = 5, bool enabled = true, int version = 0) =>
        BffHarness.PutJsonAsync(_browser, route, new { prefix = "P-", digits, yearPart = false, startValue = 1, enabled, version });

    private static Dictionary<string, object?> ProductData(string? code, string name = "Widget", string unit = "C62")
    {
        var data = new Dictionary<string, object?> { ["name"] = name, ["kind"] = "goods", ["unit"] = unit, ["vatRate"] = "18", ["isActive"] = true };
        if (code is not null)
        {
            data["code"] = code;
        }

        return data;
    }

    private Task<HttpResponseMessage> CreateAsync(string route, string? code, HttpClient? browser = null, string name = "Widget", string unit = "C62") =>
        route == Product
            ? BffHarness.PostJsonAsync(browser ?? _browser, "/api/metadata/records/product", new { data = ProductData(code, name, unit) })
            : BffHarness.PostJsonAsync(browser ?? _browser, "/api/inventory/warehouses", new { code, name, isActive = true });

    /// <summary>Creates a record and answers the code the response carries.</summary>
    private async Task<string> CreatedAsync(string route, string? code, HttpClient? browser = null)
    {
        var response = await CreateAsync(route, code, browser);
        var text = await response.Content.ReadAsStringAsync(Ct);
        Assert.True(response.StatusCode == HttpStatusCode.Created, text);
        var record = BffHarness.Json(text);
        return (route == Product ? record.GetProperty("data") : record).GetProperty("code").GetString()!;
    }

    private static string TableOf(string route) => route == Product ? "catalog.products" : "inventory.warehouses";

    /// <summary>The company's codes in alphabetical order.</summary>
    private async Task<List<string>> CodesAsync(string route)
    {
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        return await TestDatabase.StringsAsync(owner, $"SELECT code FROM {TableOf(route)} WHERE tenant_id = '{_tenant.Value}' ORDER BY code COLLATE \"C\"", Ct);
    }

    private Task TypeManyAsync(string route, int from, int to) => ExecuteAsync(InsertSql(route, from, to));

    private async Task ExecuteAsync(string sql)
    {
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        await TestDatabase.ExecuteAsync(owner, sql, Ct);
    }

    /// <summary>Records with the codes P-from to P-to, five digits or as many as the number has from 10 to 99.</summary>
    private string InsertSql(string route, int from, int to)
    {
        var code = to is >= 10 and < 100 ? "'P-' || n" : "'P-' || lpad(n::text, 5, '0')";
        var rows = $"FROM generate_series({from.ToString(CultureInfo.InvariantCulture)}, {to.ToString(CultureInfo.InvariantCulture)}) n";
        return route == Product
            ? $"INSERT INTO catalog.products (id, tenant_id, code, name, kind, unit_code, vat_rate_code, is_active, custom, version, created_at, updated_at) SELECT gen_random_uuid(), '{_tenant.Value}', {code}, 'Typed', 'goods', 'C62', '18', true, '{{}}', 1, now(), now() {rows}"
            : $"INSERT INTO inventory.warehouses (id, tenant_id, code, name, is_active, version, created_at, updated_at) SELECT gen_random_uuid(), '{_tenant.Value}', {code}, 'Typed', true, 1, now(), now() {rows}";
    }
}
