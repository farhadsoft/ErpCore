using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ErpCore.IntegrationTests.Auth;
using ErpCore.IntegrationTests.Sales;
using static ErpCore.IntegrationTests.Payments.RefundCompany;

namespace ErpCore.IntegrationTests.Payments;

/// <summary>
/// The company's own list of what an expense is for: the five every company has, the ones it adds, renames, retires and brings back, who
/// may do that, and what an expense keeps of its article.
/// </summary>
public sealed class ExpenseArticleTests(PostgresFixture postgres, RefundHost host) : IAsyncLifetime, IClassFixture<RefundHost>, IClassFixture<PostgresFixture>
{
    private const string Path = "/api/payments/expense-articles";

    private static readonly string[] Five = ["rent", "salary", "transport", "utilities", "other"];

    private static readonly string Day = Text(Today);

    private RefundCompany _company = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private SalesHarness Sales => _company.Sales;

    public async ValueTask InitializeAsync()
    {
        await host.EnsureStartedAsync(postgres);
        _company = await OpenAsync(host, "article");
        await Sales.MapExpensesAsync();
    }

    public async ValueTask DisposeAsync() => await _company.DisposeAsync();

    [Fact]
    public async Task A_new_company_has_the_five_and_its_own_come_after_them_by_name()
    {
        var five = await ListAsync();
        Assert.Equal(Five, five.Select(Code));
        Assert.All(five, article => Assert.Equal((true, true, JsonValueKind.Null), (State(article).BuiltIn, State(article).Active, State(article).Name)));
        Assert.Equal(["transport", "utilities", "other"], five.Where(article => State(article).ForShops).Select(Code));

        var tea = await AddAsync("  Çay  ", forShops: true);
        var cleaning = await AddAsync("Cleaning");

        Assert.Equal("Çay", tea.GetProperty("name").GetString());
        Assert.Equal((false, true, true, JsonValueKind.String), State(tea));
        Assert.Equal((false, true, false, JsonValueKind.String), State(cleaning));
        Assert.Equal(16, Code(tea).Length);
        Assert.Equal([.. Five, Code(cleaning), Code(tea)], (await ListAsync()).Select(Code));
    }

    /// <summary>A company made before ERPCO-806 has no rows until its first use, and what it then gets is closed to shops.</summary>
    [Fact]
    public async Task A_company_made_earlier_gets_the_five_closed_to_shops()
    {
        await ForgetArticlesAsync();

        Assert.All(await ListAsync(), article => Assert.False(State(article).ForShops));
        Assert.Equal(Five, (await ListAsync()).Select(Code));
    }

    [Fact]
    public async Task Two_first_uses_at_once_leave_five_articles()
    {
        await ForgetArticlesAsync();

        var answers = await TableLockRace.RunBehindAsync(
            postgres.MigrationsConnectionString,
            $"SELECT pg_advisory_xact_lock(hashtext('payments.expense_articles:{Sales.Tenant.Value}'))",
            Ct,
            () => Sales.Client.GetAsync(Path, Ct),
            () => Sales.ExpenseAsync(Day));

        Assert.Equal([HttpStatusCode.OK, HttpStatusCode.Created], answers.Select(answer => answer.StatusCode));
        Assert.Equal(Five, (await ListAsync()).Select(Code));
    }

    [Fact]
    public async Task A_name_is_there_once_in_any_case_and_on_a_retired_article_too()
    {
        var tea = await AddAsync("Tea");
        await ChangedAsync(tea, "Tea", active: false);
        var coffee = await AddAsync("Coffee");

        await RefusedAsync(PostAsync("TEA"), HttpStatusCode.Conflict, "payments.article_exists");
        await RefusedAsync(PutAsync(coffee, "tea"), HttpStatusCode.Conflict, "payments.article_exists");
        Assert.Equal(7, (await ListAsync()).Count);

        // Another company may use the name.
        await using var stranger = await StrangerAsync();
        await CreatedAsync(stranger.PostJsonAsync(Path, new { name = "Tea" }));
    }

    [Fact]
    public async Task Of_two_clicks_at_the_same_moment_one_adds_the_article()
    {
        var answers = await TableLockRace.RunAsync(
            postgres.MigrationsConnectionString, "payments.expense_articles", Ct, () => PostAsync("Tea"), () => PostAsync("Tea"));

        Assert.Equal([HttpStatusCode.Created, HttpStatusCode.Conflict], answers.Select(answer => answer.StatusCode).Order());
        Assert.Equal("payments.article_exists", await SalesHarness.CodeOf(answers.Single(answer => answer.StatusCode == HttpStatusCode.Conflict)));
    }

    [Fact]
    public async Task A_wrong_name_is_refused()
    {
        var tea = await AddAsync("Tea");
        foreach (var name in new[] { null, "  ", "two\nlines", "a\u202Eb", "a\u200Bb", "a\0b", new string('x', 101) })
        {
            await RefusedAsync(PostAsync(name), HttpStatusCode.BadRequest, "payments.article_name_invalid");
            await RefusedAsync(PutAsync(tea, name), HttpStatusCode.BadRequest, "payments.article_name_invalid");
        }

        await AddAsync(new string('x', 100));
        Assert.Equal("Tea", Name((await ListAsync()).Single(article => Id(article) == Id(tea))));
    }

    [Fact]
    public async Task One_of_the_five_is_retired_and_opened_for_the_shops_but_never_renamed_and_salaries_stay_closed()
    {
        var five = (await ListAsync()).ToDictionary(Code);

        await RefusedAsync(PutAsync(five["rent"], "Icarə"), HttpStatusCode.BadRequest, "payments.article_builtin");
        await RefusedAsync(PutAsync(five["salary"], null, forShops: true), HttpStatusCode.BadRequest, "payments.article_not_for_shops");
        Assert.Equal((true, true, true, JsonValueKind.Null), State(await ChangedAsync(five["utilities"], null, forShops: true)));
        Assert.Equal((true, false, false, JsonValueKind.Null), State(await ChangedAsync(five["rent"], null, active: false)));

        await RefusedAsync(Sales.ExpenseAsync(Day, category: "rent"), HttpStatusCode.Conflict, "payments.article_retired");
        Assert.Equal(Five, (await ListAsync()).Select(Code));
    }

    [Fact]
    public async Task A_change_says_whether_the_article_is_active_and_for_the_shops()
    {
        var tea = await AddAsync("Tea");
        foreach (var body in new object[] { new { name = "Coffee" }, new { name = "Coffee", active = true }, new { name = "Coffee", forShops = true } })
        {
            await RefusedAsync(Sales.PutJsonAsync($"{Path}/{Id(tea)}", body), HttpStatusCode.BadRequest, "payments.article_incomplete");
        }

        Assert.Equal("Tea", Name((await ListAsync())[^1]));
    }

    [Fact]
    public async Task An_expense_keeps_the_name_of_its_article_and_the_list_adds_up_and_filters_by_it()
    {
        var tea = await AddAsync("Tea");
        var expense = await Sales.SpentAsync(Day, "12.00", Code(tea));
        await Sales.SpentAsync(Day, "3.00", "rent");
        await Sales.SpentAsync(Day, "4.00", "transport");
        Assert.Equal(["403=15.00", "412=4.00"], await SpentByAccountAsync());

        await ChangedAsync(tea, "Tea and coffee", active: false);

        // Retired: nothing new on it, and what is there is still listed, added up, filtered and undone.
        await RefusedAsync(Sales.ExpenseAsync(Day, category: Code(tea)), HttpStatusCode.Conflict, "payments.article_retired");
        var list = await Sales.ExpensesAsync();
        Assert.Equal("19.00", list.GetProperty("total").GetString());
        Assert.Equal(["rent//3.00", "transport//4.00", $"{Code(tea)}/Tea and coffee/12.00"], Totals(list));
        var filtered = await Sales.ExpensesAsync($"?category={Code(tea)}");
        var row = Assert.Single(filtered.GetProperty("rows").EnumerateArray());
        Assert.Equal((expense, Code(tea), "Tea"), (Id(row), row.GetProperty("category").GetString(), row.GetProperty("categoryName").GetString()));
        Assert.Equal("12.00", filtered.GetProperty("total").GetString());

        var undo = await CreatedAsync(Sales.UndoExpenseAsync(expense, Day));
        Assert.Equal((Code(tea), "Tea"), (undo.GetProperty("category").GetString(), undo.GetProperty("categoryName").GetString()));

        await ChangedAsync(tea, "Tea", active: true);
        await CreatedAsync(Sales.ExpenseAsync(Day, category: Code(tea)));
    }

    [Fact]
    public async Task Another_company_neither_sees_uses_nor_changes_an_article()
    {
        var tea = await AddAsync("Tea");
        await using var stranger = await StrangerAsync();

        var seen = await stranger.Client.GetFromJsonAsync<JsonElement>(Path, Ct);
        Assert.Equal(Five, seen.GetProperty("rows").EnumerateArray().Select(Code));
        await RefusedAsync(stranger.ExpenseAsync(Day, category: Code(tea)), HttpStatusCode.BadRequest, "payments.category_invalid");
        await RefusedAsync(
            stranger.PutJsonAsync($"{Path}/{Id(tea)}", new { name = "Mine", active = true, forShops = false }),
            HttpStatusCode.NotFound,
            "payments.article_not_found");
        Assert.Equal("Tea", Name((await ListAsync())[^1]));
    }

    [Fact]
    public async Task Only_the_administrator_writes_the_list_the_accountant_reads_it_and_a_seller_does_neither()
    {
        var tea = await AddAsync("Tea");
        foreach (var (role, read) in new[] { ("Accountant", HttpStatusCode.OK), ("Sales", HttpStatusCode.Forbidden) })
        {
            var (member, _) = await _company.MemberAsync($"article-{role}", role);
            Assert.Equal(read, (await member.GetAsync(Path, Ct)).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await BffHarness.PostJsonAsync(member, Path, new { name = "Coffee" })).StatusCode);
            Assert.Equal(
                HttpStatusCode.Forbidden,
                (await BffHarness.PutJsonAsync(member, $"{Path}/{Id(tea)}", new { name = "Coffee", active = true, forShops = false })).StatusCode);
        }

        Assert.Equal([null, null, null, null, null, "Tea"], (await ListAsync()).Select(Name));
    }

    [Fact]
    public async Task The_audit_trail_holds_the_old_and_the_new_name()
    {
        var tea = await AddAsync("Tea");
        await ChangedAsync(tea, "Coffee");

        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        var trail = await TestDatabase.StringsAsync(
            owner,
            $"SELECT changes::text FROM audit.entries WHERE tenant_id = '{Sales.Tenant.Value}' AND entity_type = 'ExpenseArticle' AND entity_id = '{Id(tea)}'",
            Ct);
        Assert.Equal(2, trail.Count);
        Assert.Contains(trail, changes => changes.Contains("Tea", StringComparison.Ordinal) && changes.Contains("Coffee", StringComparison.Ordinal));
    }

    private static Guid Id(JsonElement row) => row.GetProperty("id").GetGuid();

    private static string Code(JsonElement article) => article.GetProperty("code").GetString()!;

    private static string? Name(JsonElement article) => article.GetProperty("name").GetString();

    private static (bool BuiltIn, bool Active, bool ForShops, JsonValueKind Name) State(JsonElement article) =>
        (article.GetProperty("builtIn").GetBoolean(),
            article.GetProperty("active").GetBoolean(),
            article.GetProperty("forShops").GetBoolean(),
            article.GetProperty("name").ValueKind);

    private static IEnumerable<string> Totals(JsonElement list) => list.GetProperty("totals").EnumerateArray().Select(total =>
        $"{total.GetProperty("category").GetString()}/{total.GetProperty("categoryName").GetString()}/{total.GetProperty("amount").GetString()}");

    /// <summary>Leaves the company without articles, as one made before sign-up added them.</summary>
    private async Task ForgetArticlesAsync()
    {
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(Sales.Handler.OwnerConnectionString, Ct);
        Assert.Equal(5, await TestDatabase.ExecuteAsync(
            owner, $"DELETE FROM payments.expense_articles WHERE tenant_id = '{Sales.Tenant.Value}'", Ct));
    }

    private async Task<List<JsonElement>> ListAsync() =>
        [.. (await _company.ReadAsync(Path)).GetProperty("rows").EnumerateArray()];

    private Task<HttpResponseMessage> PostAsync(string? name, bool? forShops = null) => Sales.PostJsonAsync(Path, new { name, forShops });

    private Task<JsonElement> AddAsync(string name, bool? forShops = null) => CreatedAsync(PostAsync(name, forShops));

    private Task<HttpResponseMessage> PutAsync(JsonElement article, string? name, bool active = true, bool forShops = false) =>
        Sales.PutJsonAsync($"{Path}/{Id(article)}", new { name, active, forShops });

    private async Task<JsonElement> ChangedAsync(JsonElement article, string? name, bool active = true, bool forShops = false)
    {
        var response = await PutAsync(article, name, active, forShops);
        Assert.True(response.StatusCode == HttpStatusCode.OK, await response.Content.ReadAsStringAsync(Ct));
        return await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
    }

    /// <summary>A second company, without a warehouse.</summary>
    private async Task<SalesHarness> StrangerAsync()
    {
        var stranger = SalesHarness.OnHost(host.Harness, "article-stranger");
        await stranger.InitializeAsync();
        return stranger;
    }

    /// <summary>What the journal has on each account for the company's expenses: account=amount.</summary>
    private async Task<List<string>> SpentByAccountAsync()
    {
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        return await TestDatabase.StringsAsync(
            owner,
            $"""
             SELECT line.account_code || '=' || sum(line.debit)
             FROM ledger.journal_lines line JOIN ledger.journal_entries entry ON entry.id = line.entry_id
             WHERE entry.tenant_id = '{Sales.Tenant.Value}' AND entry.source_type = 'payments.expense' AND line.debit > 0
             GROUP BY line.account_code ORDER BY line.account_code
             """,
            Ct);
    }
}
