using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ErpCore.IntegrationTests.Auth;
using ErpCore.SharedKernel;
using Microsoft.AspNetCore.Http.Features;

namespace ErpCore.IntegrationTests.Numbering;

/// <summary>
/// The rule for product and warehouse codes over HTTP (GH #771, PR 2): reading it, changing it and the next code. Every Fact runs for both
/// catalogs, each through its own module's routes and queries. Who may call them is in <see cref="PermissionMatrixTests"/>. The clock
/// stands at 20:30 UTC on 31 December, already the new year for the company, which is in Baku.
/// </summary>
public sealed class CodeRuleEndpointsTests(PostgresFixture postgres) : IAsyncLifetime, IClassFixture<PostgresFixture>
{
    private const string Product = "/api/catalog/settings/product-code";

    private const string Warehouse = "/api/inventory/settings/warehouse-code";

    // A New Year still to come: the sign-in cookie expires by this clock, and the test client reads that expiry by the real one.
    private static readonly int Year = DateTime.UtcNow.Year + 1;

    private BffHarness _harness = null!;
    private HttpClient _browser = null!;
    private TenantId _tenant;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _harness = new BffHarness(postgres, now: new DateTimeOffset(Year, 12, 31, 20, 30, 0, TimeSpan.Zero));
        await _harness.InitializeAsync();
        await SignInNewCompanyAsync();
    }

    public async ValueTask DisposeAsync() => await _harness.DisposeAsync();

    [Theory]
    [InlineData(Product, "P-", 5, "P-00001")]
    [InlineData(Warehouse, "A-", 3, "A-001")]
    public async Task The_built_in_rule_applies_until_the_company_saves_its_own(string route, string prefix, int digits, string first)
    {
        AssertRule(await RuleAsync(route), prefix, digits, yearPart: false, startValue: 1, enabled: true, version: 0);
        Assert.Equal(first, await NextAsync(route));

        var saved = await PutAsync(route, "MAL-", digits: 4, startValue: 10, version: 0);

        Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
        AssertRule(await saved.Content.ReadFromJsonAsync<JsonElement>(Ct), "MAL-", 4, yearPart: false, startValue: 10, enabled: true, version: 1);
        AssertRule(await RuleAsync(route), "MAL-", 4, yearPart: false, startValue: 10, enabled: true, version: 1);
        Assert.Equal("MAL-0010", await NextAsync(route));

        // The other catalog keeps its own rule.
        Assert.Equal(0, (await RuleAsync(route == Product ? Warehouse : Product)).GetProperty("version").GetInt32());
    }

    [Theory]
    [InlineData(Product)]
    [InlineData(Warehouse)]
    public async Task A_change_is_audited_and_a_change_of_an_old_version_is_409_and_leaves_no_trace(string route)
    {
        Assert.Equal(HttpStatusCode.OK, (await PutAsync(route, "OLD-", version: 0)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await PutAsync(route, "NEW-", version: 1)).StatusCode);

        await AssertProblemAsync(await PutAsync(route, "LATE-", version: 1), HttpStatusCode.Conflict, "numbering.format_stale");

        Assert.Equal("NEW-", (await RuleAsync(route)).GetProperty("prefix").GetString());
        var entries = await StringsAsync(
            "SELECT action || '|' || (user_id IS NOT NULL)::text || '|' || changes::text FROM audit.entries WHERE tenant_id = '{0}' AND entity_type = 'SeriesFormat' ORDER BY id");
        Assert.Equal(2, entries.Count);
        Assert.StartsWith("Created|true|", entries[0], StringComparison.Ordinal);
        Assert.StartsWith("Updated|true|", entries[1], StringComparison.Ordinal);
        Assert.Contains("OLD-", entries[1], StringComparison.Ordinal);
        Assert.Contains("NEW-", entries[1], StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(Product, "a b", 5, 1, "numbering.prefix_invalid", "/prefix")]
    [InlineData(Product, "P-", 10, 1, "numbering.digits_invalid", "/digits")]
    [InlineData(Product, "P-", 5, 0, "numbering.start_invalid", "/startValue")]
    [InlineData(Warehouse, "a b", 5, 1, "numbering.prefix_invalid", "/prefix")]
    [InlineData(Warehouse, "P-", 10, 1, "numbering.digits_invalid", "/digits")]
    [InlineData(Warehouse, "P-", 5, 0, "numbering.start_invalid", "/startValue")]
    public async Task A_bad_value_is_422_and_names_its_field(string route, string prefix, int digits, long startValue, string code, string field)
    {
        var response = await PutAsync(route, prefix, digits, startValue: startValue);

        var problem = await AssertProblemAsync(response, HttpStatusCode.UnprocessableEntity, code);
        Assert.Equal([field], problem.GetProperty("errors").EnumerateObject().Select(error => error.Name));
        Assert.Equal(0, (await RuleAsync(route)).GetProperty("version").GetInt32());
    }

    [Theory]
    [InlineData("prefix")]
    [InlineData("digits")]
    [InlineData("yearPart")]
    [InlineData("startValue")]
    [InlineData("enabled")]
    [InlineData("version")]
    public async Task A_missing_field_is_400_and_names_it(string field)
    {
        var body = new Dictionary<string, object>
        {
            ["prefix"] = "P-",
            ["digits"] = 5,
            ["yearPart"] = false,
            ["startValue"] = 1,
            ["enabled"] = true,
            ["version"] = 0,
        };
        Assert.True(body.Remove(field));

        foreach (var route in new[] { Product, Warehouse })
        {
            var problem = await AssertProblemAsync(await BffHarness.PutJsonAsync(_browser, route, body), HttpStatusCode.BadRequest, "numbering.format_incomplete");
            Assert.Equal(["/" + field], problem.GetProperty("errors").EnumerateObject().Select(error => error.Name));
            Assert.Equal(0, (await RuleAsync(route)).GetProperty("version").GetInt32());
        }
    }

    [Theory]
    [InlineData(Product)]
    [InlineData(Warehouse)]
    public async Task The_server_is_told_to_stop_reading_a_rule_after_4096_bytes(string route)
    {
        // The test server enforces no limit; Kestrel does, by this feature. Routing sets it before anything reads the body.
        var limit = new BodySizeLimit();

        await _harness.Factory.Server.SendAsync(
            http =>
            {
                http.Features.Set<IHttpMaxRequestBodySizeFeature>(limit);
                http.Request.Method = HttpMethod.Put.Method;
                http.Request.Path = route;
                http.Request.ContentType = "application/json";
            },
            Ct);

        Assert.Equal(4_096, limit.MaxRequestBodySize);
    }

    [Theory]
    [InlineData(Product)]
    [InlineData(Warehouse)]
    public async Task The_next_code_follows_the_typed_codes_of_exactly_this_prefix(string route)
    {
        Assert.Equal(HttpStatusCode.OK, (await PutAsync(route, "A_")).StatusCode);

        // Only the first counts: another prefix that a pattern would match, letters after the digits, and more than nine digits do not.
        foreach (var code in new[] { "A_00007", "AB00050", "A_00060x", "A_99999999999999999999" })
        {
            await CreateAsync(route, code);
        }

        Assert.Equal("A_00008", await NextAsync(route));

        // Another company's codes do not count.
        await SignInNewCompanyAsync();
        Assert.Equal(HttpStatusCode.OK, (await PutAsync(route, "A_")).StatusCode);
        Assert.Equal("A_00001", await NextAsync(route));
    }

    [Theory]
    [InlineData(Product)]
    [InlineData(Warehouse)]
    public async Task The_year_in_a_code_is_the_companys(string route)
    {
        Assert.Equal(HttpStatusCode.OK, (await PutAsync(route, "MAL-", yearPart: true)).StatusCode);
        await CreateAsync(route, $"MAL-{Year}-00099");
        await CreateAsync(route, $"MAL-{Year + 1}-00030");

        Assert.Equal($"MAL-{Year + 1}-00031", await NextAsync(route));
    }

    [Theory]
    [InlineData(Product)]
    [InlineData(Warehouse)]
    public async Task No_next_code_is_shown_when_the_rule_is_off_or_every_next_code_is_taken(string route)
    {
        Assert.Equal(HttpStatusCode.OK, (await PutAsync(route, "P-", enabled: false)).StatusCode);
        await AssertProblemAsync(
            await _browser.GetAsync(route + "/preview", Ct),
            HttpStatusCode.UnprocessableEntity,
            "numbering.code_series_disabled");

        // Typed codes longer than the rule's digits do not move the count, so it runs into all of them.
        Assert.Equal(HttpStatusCode.OK, (await PutAsync(route, "P-", digits: 1, version: 1)).StatusCode);
        foreach (var number in Enumerable.Range(10, 21))
        {
            await CreateAsync(route, string.Create(CultureInfo.InvariantCulture, $"P-{number}"));
        }

        await AssertProblemAsync(
            await _browser.GetAsync(route + "/preview", Ct),
            HttpStatusCode.Conflict,
            "catalog.code_series_exhausted");
    }

    [Theory]
    [InlineData(Product, "catalog.products")]
    [InlineData(Warehouse, "inventory.warehouses")]
    public async Task A_new_rule_leaves_the_codes_there_are(string route, string table)
    {
        await CreateAsync(route, "P-00001");
        await CreateAsync(route, "own code");

        Assert.Equal(HttpStatusCode.OK, (await PutAsync(route, "MAL-")).StatusCode);

        Assert.Equal(["P-00001", "own code"], await StringsAsync($"SELECT code FROM {table} WHERE tenant_id = '{{0}}' ORDER BY id"));
    }

    private static void AssertRule(JsonElement rule, string prefix, int digits, bool yearPart, long startValue, bool enabled, int version)
    {
        Assert.Equal(
            ["prefix", "digits", "yearPart", "startValue", "enabled", "version"],
            rule.EnumerateObject().Select(property => property.Name));
        Assert.Equal(prefix, rule.GetProperty("prefix").GetString());
        Assert.Equal(digits, rule.GetProperty("digits").GetInt32());
        Assert.Equal(yearPart, rule.GetProperty("yearPart").GetBoolean());
        Assert.Equal(startValue, rule.GetProperty("startValue").GetInt64());
        Assert.Equal(enabled, rule.GetProperty("enabled").GetBoolean());
        Assert.Equal(version, rule.GetProperty("version").GetInt32());
    }

    private static async Task<JsonElement> AssertProblemAsync(HttpResponseMessage response, HttpStatusCode status, string code)
    {
        var text = await response.Content.ReadAsStringAsync(Ct);
        Assert.True(response.StatusCode == status, $"expected {(int)status} {code}, got {(int)response.StatusCode}: {text}");
        var problem = BffHarness.Json(text);
        Assert.Equal(code, problem.GetProperty("code").GetString());
        return problem;
    }

    /// <summary>A new company, whose Admin sends the requests from here on.</summary>
    private async Task SignInNewCompanyAsync()
    {
        var admin = $"codes-{Guid.NewGuid():N}@example.com";
        _tenant = await _harness.SignUpAsync(admin, "Kod MMC", country: "AZ", currency: "AZN");
        await _harness.ConfirmAsync(admin);
        _browser = _harness.NewBrowser();
        await BffHarness.LoginAsync(_browser, admin);
    }

    private Task<JsonElement> RuleAsync(string route) => _browser.GetFromJsonAsync<JsonElement>(route, Ct);

    private async Task<string?> NextAsync(string route) =>
        (await _browser.GetFromJsonAsync<JsonElement>(route + "/preview", Ct)).GetProperty("next").GetString();

    private Task<HttpResponseMessage> PutAsync(
        string route,
        string prefix,
        int digits = 5,
        bool yearPart = false,
        long startValue = 1,
        bool enabled = true,
        int version = 0) =>
        BffHarness.PutJsonAsync(_browser, route, new { prefix, digits, yearPart, startValue, enabled, version });

    /// <summary>A record of the route's catalog with a typed code.</summary>
    private async Task CreateAsync(string route, string code)
    {
        var created = route == Product
            ? await BffHarness.PostJsonAsync(
                _browser,
                "/api/metadata/records/product",
                new { data = new { code, name = "Widget", kind = "goods", unit = "C62", vatRate = "18", isActive = true } })
            : await BffHarness.PostJsonAsync(_browser, "/api/inventory/warehouses", new { code, name = "Anbar", isActive = true });
        Assert.True(created.StatusCode == HttpStatusCode.Created, await created.Content.ReadAsStringAsync(Ct));
    }

    private async Task<List<string>> StringsAsync(string sql)
    {
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        return await TestDatabase.StringsAsync(owner, string.Format(CultureInfo.InvariantCulture, sql, _tenant.Value), Ct);
    }

    private sealed class BodySizeLimit : IHttpMaxRequestBodySizeFeature
    {
        public bool IsReadOnly => false;

        public long? MaxRequestBodySize { get; set; }
    }
}
