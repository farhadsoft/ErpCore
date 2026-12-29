using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ErpCore.Infrastructure.Records;
using ErpCore.IntegrationTests.Auth;
using ErpCore.IntegrationTests.Metadata;
using ErpCore.SharedKernel;
using Npgsql;

namespace ErpCore.IntegrationTests.Catalog;

/// <summary>
/// Decision 188: who else carries an article, the company's switch that forbids one article on two products, the rule the database
/// holds under two savings at once, and what a file is told.
/// </summary>
public sealed class ProductArticleTests(PostgresFixture postgres) : IAsyncLifetime, IClassFixture<PostgresFixture>
{
    private BffHarness _harness = null!;

    private TenantId _tenant;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _harness = new BffHarness(postgres);
        await _harness.InitializeAsync();
        var admin = $"article-{Guid.NewGuid():N}@example.com";
        _tenant = await _harness.SignUpAsync(admin, "Acme");
        await _harness.ConfirmAsync(admin);
        await _harness.LoginAsync(admin);
    }

    public async ValueTask DisposeAsync() => await _harness.DisposeAsync();

    [Fact]
    public async Task With_the_switch_off_a_second_product_is_saved_and_the_others_are_named_without_case_or_az_letters()
    {
        var first = await CreatedAsync("A-1", "Şəfəq lamp", "ŞƏF-10");
        await CreatedAsync("A-2", "Second lamp", " sef-10 ");
        await CreatedAsync("A-3", "Other", "SEF-11");

        var same = await SameAsync("Səf-10", except: null);

        Assert.False(same.GetProperty("uniqueArticle").GetBoolean());
        Assert.Equal(2, same.GetProperty("total").GetInt32());
        Assert.Equal(["A-1", "A-2"], Codes(same.GetProperty("products")));
        Assert.Equal(["A-2"], Codes((await SameAsync("şəf-10", first)).GetProperty("products")));
        Assert.Equal(0, (await SameAsync("  ", except: null)).GetProperty("total").GetInt32());
    }

    [Fact]
    public async Task A_warning_names_three_counts_the_rest_and_says_which_is_marked_for_deletion()
    {
        var marked = await CreatedAsync("B-1", "Old", "X1");
        foreach (var code in new[] { "B-2", "B-3", "B-4", "B-5" })
        {
            await CreatedAsync(code, code, "x1");
        }

        var mark = await _harness.PostJsonAsync($"/api/catalog/products/{marked}/mark-for-deletion", new { });
        Assert.Equal(HttpStatusCode.NoContent, mark.StatusCode);

        var same = await SameAsync("X1", except: null);

        Assert.Equal(5, same.GetProperty("total").GetInt32());
        Assert.Equal(["B-1", "B-2", "B-3"], Codes(same.GetProperty("products")));
        Assert.True(same.GetProperty("products")[0].GetProperty("markedForDeletion").GetBoolean());
        Assert.False(same.GetProperty("products")[1].GetProperty("markedForDeletion").GetBoolean());
    }

    [Fact]
    public async Task The_switch_lists_the_doubles_and_stays_off_until_they_are_gone()
    {
        await CreatedAsync("C-1", "One", "DUP");
        var second = await CreatedAsync("C-2", "Two", "dup");

        var refused = await SwitchAsync(true);

        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        var problem = await refused.Content.ReadFromJsonAsync<JsonElement>(Ct);
        Assert.Equal("catalog.article_doubles", problem.GetProperty("code").GetString());
        Assert.Equal(1, problem.GetProperty("total").GetInt32());
        Assert.Equal(["C-1", "C-2"], Codes(problem.GetProperty("doubles")[0].GetProperty("products")));
        Assert.False((await SettingAsync()).GetProperty("uniqueArticle").GetBoolean());

        await SavedAsync(second, 1, Product("C-2", "Two", "OTHER"));
        var on = await SwitchAsync(true);

        Assert.Equal(HttpStatusCode.OK, on.StatusCode);
        Assert.True((await SettingAsync()).GetProperty("uniqueArticle").GetBoolean());
    }

    [Fact]
    public async Task The_switch_names_ten_products_of_an_article_and_counts_them_all()
    {
        foreach (var number in Enumerable.Range(10, 12))
        {
            await CreatedAsync($"L-{number}", "Filler", "-");
        }

        await CreatedAsync("M-1", "One", "PAIR");
        await CreatedAsync("M-2", "Two", "pair");

        var problem = await (await SwitchAsync(true)).Content.ReadFromJsonAsync<JsonElement>(Ct);

        Assert.Equal(2, problem.GetProperty("total").GetInt32());
        var filler = problem.GetProperty("doubles")[0];
        Assert.Equal(12, filler.GetProperty("total").GetInt32());
        Assert.Equal(Enumerable.Range(10, 10).Select(number => $"L-{number}"), Codes(filler.GetProperty("products")));
        Assert.Equal(["M-1", "M-2"], Codes(problem.GetProperty("doubles")[1].GetProperty("products")));
    }

    /// <summary>
    /// The trigger holds its own copy of the folding, the column the shared one: letters added to the shared one later must reach
    /// the trigger too, or the rule silently stops holding for them.
    /// </summary>
    [Fact]
    public async Task The_trigger_folds_an_article_as_the_column_does()
    {
        await using var connection = new NpgsqlConnection(postgres.MigrationsConnectionString);
        await connection.OpenAsync(Ct);
        await using var command = new NpgsqlCommand("SELECT prosrc FROM pg_proc WHERE proname = 'guard_product_article'", connection);

        var source = Assert.IsType<string>(await command.ExecuteScalarAsync(Ct));

        Assert.Contains(LikePattern.SearchSql("NEW.article"), source, StringComparison.Ordinal);
    }

    [Fact]
    public async Task With_the_switch_on_a_create_and_a_changed_article_are_refused_and_name_the_product()
    {
        await CreatedAsync("D-1", "Şüşə", "GL-1");
        var second = await CreatedAsync("D-2", "Cup", "GL-2");
        Assert.Equal(HttpStatusCode.OK, (await SwitchAsync(true)).StatusCode);

        await AssertTakenAsync(await CreateAsync("D-3", "Third", "gl-1 "), "D-1");
        await AssertTakenAsync(await UpdateAsync(second, 1, Product("D-2", "Cup", "Gl-1")), "D-1");

        // Its own article, written otherwise, and a cleared one are not refused.
        await SavedAsync(second, 1, Product("D-2", "Cup", "gl-2"));
        await SavedAsync(second, 2, Product("D-2", "Cup", null));
        await CreatedAsync("D-4", "No article", null);
        await CreatedAsync("D-5", "No article either", "   ");

        var refused = await CreateAsync(null, "No code typed", "GL-1");
        await AssertTakenAsync(refused, "D-1");
    }

    [Fact]
    public async Task Another_company_may_carry_the_same_article()
    {
        await CreatedAsync("E-1", "Ours", "SHARED");
        Assert.Equal(HttpStatusCode.OK, (await SwitchAsync(true)).StatusCode);

        var other = $"article-{Guid.NewGuid():N}@example.com";
        await _harness.SignUpAsync(other, "Other");
        await _harness.ConfirmAsync(other);
        var browser = _harness.NewBrowser();
        await BffHarness.LoginAsync(browser, other);

        var same = await browser.GetFromJsonAsync<JsonElement>("/api/catalog/products/same-article?article=SHARED", Ct);
        Assert.Equal(0, same.GetProperty("total").GetInt32());
        var switched = await BffHarness.PutJsonAsync(browser, "/api/catalog/settings/article", new { uniqueArticle = true });
        Assert.Equal(HttpStatusCode.OK, switched.StatusCode);
        var created = await BffHarness.PostJsonAsync(browser, "/api/metadata/records/product", new { data = Product("E-1", "Theirs", "SHARED") });
        Assert.True(created.StatusCode == HttpStatusCode.Created, await created.Content.ReadAsStringAsync(Ct));
    }

    [Fact]
    public async Task Two_savings_at_once_of_one_article_leave_one_product_and_the_other_is_told_which()
    {
        Assert.Equal(HttpStatusCode.OK, (await SwitchAsync(true)).StatusCode);

        // Both pass the look-up and then wait on the company's setting lock, inside the database's rule.
        var answers = await TableLockRace.RunBehindAsync(
            postgres.MigrationsConnectionString,
            $"SELECT pg_advisory_xact_lock(hashtextextended('catalog.article-setting:{_tenant.Value}', 0))",
            Ct,
            () => CreateAsync("F-1", "First", "RACE"),
            () => CreateAsync("F-2", "Second", "race"));

        Assert.Equal(
            [HttpStatusCode.Created, HttpStatusCode.Conflict],
            answers.Select(answer => answer.StatusCode).Order());
        var lost = answers.Single(answer => answer.StatusCode == HttpStatusCode.Conflict);
        await AssertTakenAsync(lost, answers[0] == lost ? "F-2" : "F-1");
        Assert.Equal(1, (await SameAsync("race", except: null)).GetProperty("total").GetInt32());
    }

    [Fact]
    public async Task A_save_and_the_switch_at_once_never_leave_the_switch_on_over_a_double()
    {
        await CreatedAsync("G-1", "First", "ONCE");

        var answers = await TableLockRace.RunBehindAsync(
            postgres.MigrationsConnectionString,
            $"SELECT pg_advisory_xact_lock(hashtextextended('catalog.article-setting:{_tenant.Value}', 0))",
            Ct,
            () => CreateAsync("G-2", "Second", "once"),
            () => SwitchAsync(true));

        var on = (await SettingAsync()).GetProperty("uniqueArticle").GetBoolean();
        var total = (await SameAsync("once", except: null)).GetProperty("total").GetInt32();
        Assert.Equal(on ? 1 : 2, total);
        Assert.Equal(1, answers.Count(answer => answer.StatusCode == HttpStatusCode.Conflict));
    }

    private const string File = "Ad,Kod,Artikul,Vahid\nOne,N-1,old-1,C62\nTwo,N-2,NEW-1,C62\nThree,N-3,new-1,C62\nFour,N-4,fresh,C62\n";

    [Fact]
    public async Task A_file_is_warned_of_a_taken_or_repeated_article_and_still_loads()
    {
        await DefaultVatRateAsync();
        await CreatedAsync("H-1", "There", "OLD-1");

        var preview = await ImportTestHost.ImportAsync(_harness.Client, "product", File, apply: false);

        Assert.True(preview.Status == 200, preview.Body);
        Assert.Equal(["new", "new", "new", "new"], preview.Outcomes);
        Assert.Equal(["catalog.article_taken"], Warnings(preview, 0));
        Assert.Equal(["catalog.article_in_file"], Warnings(preview, 1));
        Assert.Equal([3], preview.Rows[2].GetProperty("warnings")[0].GetProperty("rows").EnumerateArray().Select(row => row.GetInt32()));
        Assert.Empty(Warnings(preview, 3));

        var applied = await ImportTestHost.ImportAsync(_harness.Client, "product", File, apply: true);
        Assert.Equal(["created", "created", "created", "created"], applied.Outcomes);
    }

    [Fact]
    public async Task With_the_switch_on_a_file_with_a_taken_or_repeated_article_loads_nothing()
    {
        await DefaultVatRateAsync();
        await CreatedAsync("H-1", "There", "OLD-1");
        Assert.Equal(HttpStatusCode.OK, (await SwitchAsync(true)).StatusCode);

        var preview = await ImportTestHost.ImportAsync(_harness.Client, "product", File, apply: false);

        Assert.Equal(["invalid", "invalid", "invalid", "new"], preview.Outcomes);
        Assert.Equal(["article:catalog.article_taken"], preview.Errors(0));
        Assert.Equal(["article:catalog.article_in_file"], preview.Errors(1));
        Assert.Equal("H-1", preview.Rows[0].GetProperty("errors")[0].GetProperty("products")[0].GetProperty("code").GetString());
        Assert.Equal("old-1", preview.Rows[0].GetProperty("errors")[0].GetProperty("article").GetString());
        Assert.Equal("NEW-1", preview.Rows[1].GetProperty("errors")[0].GetProperty("article").GetString());

        var applied = await ImportTestHost.ImportAsync(_harness.Client, "product", File, apply: true);
        Assert.Equal("metadata.import_rows_invalid", applied.Code);
        Assert.Equal(1, (await SameAsync("OLD-1", except: null)).GetProperty("total").GetInt32());
        Assert.Equal(0, (await SameAsync("fresh", except: null)).GetProperty("total").GetInt32());
    }

    [Fact]
    public async Task A_full_file_of_a_filler_article_on_thousands_of_products_is_checked_in_time()
    {
        await DefaultVatRateAsync();
        await using (var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct))
        {
            await TestDatabase.ExecuteAsync(
                owner,
                $$"""
                INSERT INTO catalog.products (id, tenant_id, code, name, article, kind, unit_code, vat_rate_code, is_active, custom, version, created_at, updated_at)
                SELECT gen_random_uuid(), '{{_tenant.Value}}', 'V' || lpad(n::text, 5, '0'), 'Widget', '-', 'goods', 'C62', '23', true, '{}', 1, now(), now()
                FROM generate_series(1, 5000) n
                """,
                Ct);
        }

        // 2000 rows are the most a file takes.
        var file = "Ad,Kod,Artikul,Vahid\n" + string.Concat(Enumerable.Range(1, 2_000).Select(n => $"Row,F-{n},-,C62\n"));
        var clock = Stopwatch.StartNew();

        var preview = await ImportTestHost.ImportAsync(_harness.Client, "product", file, apply: false);

        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(60), $"took {clock.Elapsed}");
        Assert.True(preview.Status == 200, preview.Body);
        var warnings = preview.Rows[0].GetProperty("warnings");
        Assert.Equal(5_000, warnings[0].GetProperty("total").GetInt32());
        Assert.Equal(["V00001", "V00002", "V00003"], Codes(warnings[0].GetProperty("products")));
        Assert.Equal(1_999, warnings[1].GetProperty("total").GetInt32());
        // The row numbers are the sheet's: the header is row 1.
        Assert.Equal(Enumerable.Range(3, 10), warnings[1].GetProperty("rows").EnumerateArray().Select(row => row.GetInt32()));
    }

    private static IEnumerable<string?> Warnings(Answer answer, int row) =>
        answer.Rows[row].GetProperty("warnings").EnumerateArray().Select(warning => warning.GetProperty("code").GetString());

    private async Task DefaultVatRateAsync()
    {
        var saved = await _harness.PutJsonAsync("/api/catalog/vat-rates/23", new { isEnabled = true, isDefault = true });
        Assert.True(saved.IsSuccessStatusCode, await saved.Content.ReadAsStringAsync(Ct));
    }

    private static Dictionary<string, object?> Product(string? code, string name, string? article) => new()
    {
        ["code"] = code,
        ["name"] = name,
        ["article"] = article,
        ["kind"] = "goods",
        ["unit"] = "C62",
        ["vatRate"] = "23",
        ["isActive"] = true,
    };

    private Task<HttpResponseMessage> CreateAsync(string? code, string name, string? article)
    {
        var data = Product(code, name, article);
        foreach (var empty in data.Where(field => field.Value is null).Select(field => field.Key).ToList())
        {
            data.Remove(empty);
        }

        return _harness.PostJsonAsync("/api/metadata/records/product", new { data });
    }

    private async Task<Guid> CreatedAsync(string code, string name, string? article)
    {
        var created = await CreateAsync(code, name, article);
        Assert.True(created.StatusCode == HttpStatusCode.Created, await created.Content.ReadAsStringAsync(Ct));
        return (await created.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();
    }

    private Task<HttpResponseMessage> UpdateAsync(Guid id, int version, Dictionary<string, object?> data)
    {
        foreach (var empty in data.Where(field => field.Value is null).Select(field => field.Key).ToList())
        {
            data.Remove(empty);
        }

        return _harness.PutJsonAsync($"/api/metadata/records/product/{id}", new { version, data });
    }

    private async Task SavedAsync(Guid id, int version, Dictionary<string, object?> data)
    {
        var saved = await UpdateAsync(id, version, data);
        Assert.True(saved.StatusCode == HttpStatusCode.OK, await saved.Content.ReadAsStringAsync(Ct));
    }

    private Task<HttpResponseMessage> SwitchAsync(bool uniqueArticle) =>
        _harness.PutJsonAsync("/api/catalog/settings/article", new { uniqueArticle });

    private Task<JsonElement> SettingAsync() => _harness.Client.GetFromJsonAsync<JsonElement>("/api/catalog/settings/article", Ct);

    private Task<JsonElement> SameAsync(string article, Guid? except) =>
        _harness.Client.GetFromJsonAsync<JsonElement>(
            $"/api/catalog/products/same-article?article={Uri.EscapeDataString(article)}" + (except is { } id ? $"&except={id}" : string.Empty),
            Ct);

    private static IEnumerable<string?> Codes(JsonElement products) =>
        products.EnumerateArray().Select(product => product.GetProperty("code").GetString());

    private static async Task AssertTakenAsync(HttpResponseMessage response, string holder)
    {
        Assert.True(response.StatusCode == HttpStatusCode.Conflict, await response.Content.ReadAsStringAsync(Ct));
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
        Assert.Equal("catalog.article_taken", problem.GetProperty("code").GetString());
        Assert.Equal(holder, problem.GetProperty("products")[0].GetProperty("code").GetString());
        Assert.NotEmpty(problem.GetProperty("errors").GetProperty("/article").EnumerateArray());
    }
}
