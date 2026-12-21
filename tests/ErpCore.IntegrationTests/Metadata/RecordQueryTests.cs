using System.Buffers.Text;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using ErpCore.IntegrationTests.Auth;

namespace ErpCore.IntegrationTests.Metadata;

/// <summary>
/// The list API over records: what the definition allows, a search that treats its value literally, and a keyset page that neither
/// duplicates nor skips a row when others are inserted before it. The entity is the company's own <c>x_contract</c>, so these tests
/// keep covering <c>metadata.records</c> now that <c>customer</c> lives in the Parties module.
/// </summary>
public sealed class RecordQueryTests(PostgresFixture postgres) : IAsyncLifetime, IClassFixture<PostgresFixture>
{
    private const string Entity = "x_contract";

    private BffHarness _harness = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _harness = new BffHarness(postgres);
        await _harness.InitializeAsync();
        var admin = $"query-{Guid.NewGuid():N}@example.com";
        await _harness.SignUpAsync(admin, "Acme");
        await _harness.ConfirmAsync(admin);
        await _harness.LoginAsync(admin);

        var created = await _harness.PostJsonAsync(
            $"/api/metadata/entities/{Entity}/overlay",
            new
            {
                baseVersion = 0,
                patch = new object[]
                {
                    Add("x_name", "string", required: true, filterable: true, sortable: true, personal: true),
                    Add("x_country", "string", required: true, filterable: true, sortable: true),
                    Add("x_email", "string"),
                    Add("x_credit", "money", precision: 2),
                    Add("x_signed", "date"),
                    Add("x_flag", "boolean"),
                    Add("x_partner", "reference", reference: Entity),
                },
            });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
    }

    public async ValueTask DisposeAsync() => await _harness.DisposeAsync();

    [Fact]
    public async Task A_filter_or_sort_the_definition_does_not_allow_is_refused()
    {
        var filtered = await _harness.Client.GetAsync(
            $"/api/metadata/records/{Entity}?where={Uri.EscapeDataString("""[{ "field": "x_email", "op": "eq", "value": "a@b.c" }]""")}",
            Ct);
        Assert.Equal(HttpStatusCode.BadRequest, filtered.StatusCode);
        Assert.Equal("metadata.filter_not_allowed", await OverlayVersioningTests.CodeAsync(filtered));

        var sorted = await _harness.Client.GetAsync($"/api/metadata/records/{Entity}?sort=x_email", Ct);
        Assert.Equal(HttpStatusCode.BadRequest, sorted.StatusCode);
        Assert.Equal("metadata.sort_not_allowed", await OverlayVersioningTests.CodeAsync(sorted));
    }

    [Fact]
    public async Task A_create_or_update_without_data_is_a_400_not_a_500()
    {
        // The fields sent bare, without the "data" wrapper, answered 500 with a NullReferenceException.
        var bare = await _harness.PostJsonAsync($"/api/metadata/records/{Entity}", new { x_name = "Bare", x_country = "PL" });
        Assert.Equal(HttpStatusCode.BadRequest, bare.StatusCode);
        Assert.Equal("metadata.record_data_required", await OverlayVersioningTests.CodeAsync(bare));

        var nullData = await _harness.PostJsonAsync($"/api/metadata/records/{Entity}", new { data = (object?)null });
        Assert.Equal(HttpStatusCode.BadRequest, nullData.StatusCode);
        Assert.Equal("metadata.record_data_required", await OverlayVersioningTests.CodeAsync(nullData));

        // A module-stored entity takes the same route.
        var product = await _harness.PostJsonAsync("/api/metadata/records/product", new { code = "P-1", name = "Widget" });
        Assert.Equal(HttpStatusCode.BadRequest, product.StatusCode);
        Assert.Equal("metadata.record_data_required", await OverlayVersioningTests.CodeAsync(product));

        var id = await CreateAsync("Kept");
        var update = await _harness.PutJsonAsync($"/api/metadata/records/{Entity}/{id}", new { version = 1 });
        Assert.Equal(HttpStatusCode.BadRequest, update.StatusCode);
        Assert.Equal("metadata.record_data_required", await OverlayVersioningTests.CodeAsync(update));
    }

    [Fact]
    public async Task A_contains_search_treats_its_value_literally()
    {
        await CreateAsync("""has 50%_\ tail""");
        await CreateAsync("has 500 tail");
        await CreateAsync("has 50x tail");

        var where = """[{ "field": "x_name", "op": "contains", "value": "50%_\\" }]""";
        var page = await ListAsync($"where={Uri.EscapeDataString(where)}&limit=50");

        Assert.Equal(["""has 50%_\ tail"""], page.Names);
    }

    [Fact]
    public async Task A_keyset_page_neither_duplicates_nor_skips_rows_when_others_are_inserted_before_it()
    {
        var seeded = new List<Guid>();
        for (var index = 0; index < 8; index++)
        {
            seeded.Add(await CreateAsync($"M{index}"));
        }

        var first = await ListAsync("sort=x_name&limit=3");
        Assert.Equal(["M0", "M1", "M2"], first.Names);
        Assert.NotNull(first.NextCursor);

        // Five rows that sort before the cursor: a keyset page must not show them (they belong to an earlier page) and must not
        // let them push the remaining rows out.
        for (var index = 0; index < 5; index++)
        {
            Assert.NotEqual(Guid.Empty, await CreateAsync($"A{index}"));
        }

        var second = await ListAsync($"sort=x_name&limit=3&cursor={Uri.EscapeDataString(first.NextCursor!)}");
        Assert.Equal(["M3", "M4", "M5"], second.Names);
        Assert.NotNull(second.NextCursor);

        var third = await ListAsync($"sort=x_name&limit=3&cursor={Uri.EscapeDataString(second.NextCursor!)}");
        Assert.Equal(["M6", "M7"], third.Names);
        Assert.Null(third.NextCursor);

        var seen = first.Names.Concat(second.Names).Concat(third.Names).ToList();
        Assert.Equal(seeded.Count, seen.Distinct(StringComparer.Ordinal).Count());
        Assert.DoesNotContain(seen, name => name.StartsWith('A'));
    }

    [Fact]
    public async Task Rows_with_the_same_sort_value_page_without_repeats()
    {
        var created = new List<Guid>();
        for (var index = 0; index < 5; index++)
        {
            created.Add(await CreateAsync("Same"));
        }

        var seen = new List<Guid>();
        string? cursor = null;
        do
        {
            var page = await ListAsync($"sort=x_name&limit=2{(cursor is null ? string.Empty : $"&cursor={Uri.EscapeDataString(cursor)}")}");
            seen.AddRange(page.Ids);
            cursor = page.NextCursor;
        }
        while (cursor is not null);

        Assert.Equal(created.Count, seen.Count);
        Assert.Equal(created.Count, seen.Distinct().Count());
    }

    [Fact]
    public async Task A_cursor_this_api_never_produced_is_refused()
    {
        var response = await _harness.Client.GetAsync($"/api/metadata/records/{Entity}?cursor=not-a-cursor", Ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("metadata.invalid_cursor", await OverlayVersioningTests.CodeAsync(response));
    }

    [Theory]
    [InlineData("""[{ "field": "x_name", "op": "eq", "value": "a\u0000b" }]""")]
    [InlineData("""[{ "field": "x_name", "op": "contains", "value": "a\u0000b" }]""")]
    [InlineData("""[{ "field": "x_country", "op": "in", "value": ["PL", "P\u0000L"] }]""")]
    public async Task A_where_filter_with_a_nul_character_is_refused(string where)
    {
        var response = await _harness.Client.GetAsync($"/api/metadata/records/{Entity}?where={Uri.EscapeDataString(where)}", Ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("metadata.filter_invalid", await OverlayVersioningTests.CodeAsync(response));
    }

    [Theory]
    [InlineData("""[{ "field": "x_name", "op": "eq", "value": "a", "value": "b" }]""")]
    [InlineData("""[{ "field": "x_name", "op": "eq", "value": "a", "note": "\uD800" }]""")]
    [InlineData("""[{ "field": "x_name", "op": "eq", "value": "\uDC00" }]""")]
    public async Task A_where_filter_that_is_not_well_formed_is_refused(string where)
    {
        var response = await _harness.Client.GetAsync($"/api/metadata/records/{Entity}?where={Uri.EscapeDataString(where)}", Ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("metadata.filter_invalid", await OverlayVersioningTests.CodeAsync(response));
    }

    [Theory]
    [InlineData("/api/metadata/records/x_contract?q=")]
    [InlineData("/api/metadata/records/x_contract/export?format=csv&q=")]
    public async Task A_search_text_with_a_control_character_is_refused(string path)
    {
        var response = await _harness.Client.GetAsync(path + Uri.EscapeDataString("a\0b"), Ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("metadata.query_invalid", await OverlayVersioningTests.CodeAsync(response));
    }

    [Theory]
    [InlineData("x_rank", "abc", HttpStatusCode.BadRequest)]
    [InlineData("x_fee", "PLN|abc", HttpStatusCode.BadRequest)]
    [InlineData("x_due", "abc", HttpStatusCode.BadRequest)]
    [InlineData("x_name", "a\0b", HttpStatusCode.BadRequest)]
    [InlineData("x_rank", "3", HttpStatusCode.OK)]
    [InlineData("x_fee", "PLN|3", HttpStatusCode.OK)]
    [InlineData("x_due", "2026-12-14", HttpStatusCode.OK)]
    public async Task A_cursor_key_is_answered_as_the_sort_field_reads_it(string sort, string key, HttpStatusCode expected)
    {
        Assert.Equal(
            HttpStatusCode.Created,
            (await _harness.PostJsonAsync(
                $"/api/metadata/entities/{Entity}/overlay",
                new
                {
                    baseVersion = 1,
                    patch = new object[]
                    {
                        Field("x_rank", "number", 2),
                        Field("x_fee", "money", 2),
                        Add("x_due", "date", sortable: true),
                    },
                })).StatusCode);
        await CreateAsync(
            "Dated",
            JsonSerializer.Serialize(new Dictionary<string, object?>
            {
                ["x_rank"] = "5",
                ["x_fee"] = MoneyValue("5.00", "PLN"),
                ["x_due"] = "2026-12-20",
            }));
        var json = JsonSerializer.Serialize(new { v = key, id = Guid.CreateVersion7() });
        var cursor = Base64Url.EncodeToString(Encoding.UTF8.GetBytes(json));

        var response = await _harness.Client.GetAsync($"/api/metadata/records/{Entity}?sort={sort}&cursor={cursor}", Ct);

        Assert.Equal(expected, response.StatusCode);
        if (expected == HttpStatusCode.BadRequest)
        {
            Assert.Equal("metadata.invalid_cursor", await OverlayVersioningTests.CodeAsync(response));
        }
    }

    [Fact]
    public async Task A_number_filter_compares_the_decimal()
    {
        Assert.Equal(
            HttpStatusCode.Created,
            (await _harness.PostJsonAsync(
                $"/api/metadata/entities/{Entity}/overlay",
                new { baseVersion = 1, patch = new object[] { Field("x_discount", "number", 2) } })).StatusCode);

        await CreateAsync("Cheap", Money("x_discount", "5"));
        await CreateAsync("Rich", Money("x_discount", "25"));

        var page = await ListAsync($"where={Uri.EscapeDataString(Where("x_discount", "gte", "10"))}&limit=50");

        Assert.Equal(["Rich"], page.Names);
    }

    [Fact]
    public async Task A_money_range_compares_only_rows_in_the_same_currency()
    {
        Assert.Equal(
            HttpStatusCode.Created,
            (await _harness.PostJsonAsync(
                $"/api/metadata/entities/{Entity}/overlay",
                new { baseVersion = 1, patch = new object[] { Field("x_budget", "money", 2) } })).StatusCode);

        await CreateAsync("Azeri", Money("x_budget", "10000", "AZN"));
        await CreateAsync("American", Money("x_budget", "10000", "USD"));
        await CreateAsync("Ukrainian", Money("x_budget", "10000", "UAH"));

        var page = await ListAsync(
            $"where={Uri.EscapeDataString(Where("x_budget", "gte", MoneyValue("5000", "USD")))}&limit=50");

        Assert.Equal(["American"], page.Names);
    }

    [Fact]
    public async Task Sorting_a_money_field_orders_by_currency_then_amount_and_pages_over_both()
    {
        Assert.Equal(
            HttpStatusCode.Created,
            (await _harness.PostJsonAsync(
                $"/api/metadata/entities/{Entity}/overlay",
                new { baseVersion = 1, patch = new object[] { Field("x_budget", "money", 2) } })).StatusCode);

        await CreateAsync("UsdSmall", Money("x_budget", "10", "USD"));
        await CreateAsync("AznBig", Money("x_budget", "900", "AZN"));
        await CreateAsync("UsdBig", Money("x_budget", "900", "USD"));

        var whole = await ListAsync("sort=x_budget&limit=50");
        Assert.Equal(["AznBig", "UsdSmall", "UsdBig"], whole.Names);

        var first = await ListAsync("sort=x_budget&limit=1");
        var second = await ListAsync($"sort=x_budget&limit=1&cursor={Uri.EscapeDataString(first.NextCursor!)}");
        var third = await ListAsync($"sort=x_budget&limit=1&cursor={Uri.EscapeDataString(second.NextCursor!)}");

        Assert.Equal(
            ["AznBig", "UsdSmall", "UsdBig"],
            first.Names.Concat(second.Names).Concat(third.Names));
    }

    [Fact]
    public async Task A_money_range_without_a_currency_is_refused()
    {
        Assert.Equal(
            HttpStatusCode.Created,
            (await _harness.PostJsonAsync(
                $"/api/metadata/entities/{Entity}/overlay",
                new { baseVersion = 1, patch = new object[] { Field("x_budget", "money", 2) } })).StatusCode);

        var response = await _harness.Client.GetAsync(
            $"/api/metadata/records/{Entity}?where={Uri.EscapeDataString(Where("x_budget", "gte", "5000"))}",
            Ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("metadata.filter_invalid", await OverlayVersioningTests.CodeAsync(response));
    }

    [Fact]
    public async Task An_invalid_record_names_each_field_that_failed()
    {
        var response = await _harness.PostJsonAsync(
            $"/api/metadata/records/{Entity}",
            new { data = new { x_credit = new { amount = "1.001", currency = "PLN" } } });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        using var problem = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct));
        Assert.Equal("metadata.record_invalid", problem.RootElement.GetProperty("code").GetString());
        var errors = problem.RootElement.GetProperty("errors");
        Assert.Contains("required", errors.GetProperty("/x_name").EnumerateArray().Select(message => message.GetString()));
        Assert.Contains("required", errors.GetProperty("/x_country").EnumerateArray().Select(message => message.GetString()));
        Assert.NotEmpty(errors.GetProperty("/x_credit/amount").EnumerateArray());

        var rules = problem.RootElement.GetProperty("fieldRules");
        Assert.Equal("required", rules.GetProperty("/x_name")[0].GetProperty("rule").GetString());
        Assert.Equal("required", rules.GetProperty("/x_country")[0].GetProperty("rule").GetString());
        var amount = rules.GetProperty("/x_credit/amount")[0];
        Assert.Equal("number_invalid", amount.GetProperty("rule").GetString());
        Assert.Equal(2, amount.GetProperty("precision").GetInt32());
    }

    [Fact]
    public async Task Each_broken_rule_carries_a_stable_code_and_its_limit()
    {
        var response = await _harness.PostJsonAsync(
            $"/api/metadata/records/{Entity}",
            new
            {
                data = new Dictionary<string, object?>
                {
                    ["x_name"] = new string('a', 201),
                    ["x_country"] = "PL",
                    ["x_credit"] = new { amount = "1.00", currency = "pln" },
                    ["x_unknown"] = "?",
                },
            });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        using var problem = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct));
        var rules = problem.RootElement.GetProperty("fieldRules");
        var name = Assert.Single(rules.GetProperty("/x_name").EnumerateArray());
        Assert.Equal("max_length", name.GetProperty("rule").GetString());
        Assert.Equal(200, name.GetProperty("max").GetInt32());
        Assert.Equal("currency_invalid", Assert.Single(rules.GetProperty("/x_credit/currency").EnumerateArray()).GetProperty("rule").GetString());
        Assert.Contains(
            "unknown_field",
            rules.GetProperty("/x_unknown").EnumerateArray().Select(rule => rule.GetProperty("rule").GetString()));

        var typed = await _harness.PostJsonAsync(
            $"/api/metadata/records/{Entity}",
            new
            {
                data = new Dictionary<string, object?>
                {
                    ["x_name"] = "Typed",
                    ["x_country"] = "PL",
                    ["x_credit"] = new { amount = "1.00" },
                    ["x_signed"] = "2026-13-45",
                    ["x_flag"] = "yes",
                    ["x_partner"] = "not-a-uuid",
                },
            });

        Assert.Equal(HttpStatusCode.BadRequest, typed.StatusCode);
        using var typedProblem = JsonDocument.Parse(await typed.Content.ReadAsStringAsync(Ct));
        var typedRules = typedProblem.RootElement.GetProperty("fieldRules");
        Assert.Equal("date_invalid", RuleAt(typedRules, "/x_signed"));
        Assert.Equal("type_invalid", RuleAt(typedRules, "/x_flag"));
        Assert.Equal("reference_invalid", RuleAt(typedRules, "/x_partner"));
        Assert.Equal("money_invalid", RuleAt(typedRules, "/x_credit"));
    }

    private static string? RuleAt(JsonElement rules, string pointer) =>
        Assert.Single(rules.GetProperty(pointer).EnumerateArray()).GetProperty("rule").GetString();

    [Fact]
    public async Task Filtering_by_id_returns_exactly_the_named_records()
    {
        var first = await CreateAsync("First");
        await CreateAsync("Second");
        var third = await CreateAsync("Third");

        var where = JsonSerializer.Serialize(new object[]
        {
            new { field = "id", op = "in", value = new[] { first, third } },
        });
        var page = await ListAsync($"where={Uri.EscapeDataString(where)}&sort=x_name&limit=50");

        Assert.Equal(["First", "Third"], page.Names);
        Assert.Equal([first, third], page.Ids);
    }

    private static object Add(
        string name,
        string type,
        bool required = false,
        bool filterable = false,
        bool sortable = false,
        bool personal = false,
        int? precision = null,
        string? reference = null)
    {
        var value = new Dictionary<string, object?>
        {
            ["name"] = name,
            ["type"] = type,
            ["label"] = new { en = name },
            ["required"] = required,
            ["filterable"] = filterable,
            ["sortable"] = sortable,
            ["personal"] = personal,
        };
        if (precision is { } number)
        {
            value["precision"] = number;
        }

        if (reference is not null)
        {
            value["reference"] = reference;
        }

        return new { op = "add", path = "/customFields/-", value };
    }

    private static object Field(string name, string type, int precision) => new
    {
        op = "add",
        path = "/customFields/-",
        value = new { name, type, precision, label = new { en = name }, filterable = true, sortable = true },
    };

    private static object MoneyValue(string amount, string currency) => new { amount, currency };

    /// <summary>One record with a single value of the named field, as a JSON document.</summary>
    private static string Money(string field, string amount) =>
        JsonSerializer.Serialize(new Dictionary<string, object?> { [field] = amount });

    private static string Money(string field, string amount, string currency) =>
        JsonSerializer.Serialize(new Dictionary<string, object?> { [field] = MoneyValue(amount, currency) });

    private static string Where(string field, string op, object value) =>
        JsonSerializer.Serialize(new object[] { new { field, op, value } });

    private async Task<Guid> CreateAsync(string name, string? extraJson = null)
    {
        var data = new Dictionary<string, object?>
        {
            ["x_name"] = name,
            ["x_country"] = "PL",
        };

        if (extraJson is not null)
        {
            foreach (var property in JsonDocument.Parse(extraJson).RootElement.EnumerateObject())
            {
                data[property.Name] = property.Value.ValueKind is JsonValueKind.Object or JsonValueKind.Array
                    ? property.Value
                    : property.Value.GetString() ?? property.Value.ToString();
            }
        }

        var created = await _harness.PostJsonAsync($"/api/metadata/records/{Entity}", new { data });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        return (await created.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();
    }

    private async Task<(List<string> Names, List<Guid> Ids, string? NextCursor)> ListAsync(string query)
    {
        var response = await _harness.Client.GetAsync($"/api/metadata/records/{Entity}?{query}", Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
        var items = body.GetProperty("items").EnumerateArray().ToList();
        var names = items.Select(item => item.GetProperty("data").GetProperty("x_name").GetString()!).ToList();
        var ids = items.Select(item => item.GetProperty("id").GetGuid()).ToList();
        var next = body.GetProperty("nextCursor");
        return (names, ids, next.ValueKind == JsonValueKind.Null ? null : next.GetString());
    }
}
