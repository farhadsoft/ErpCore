using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ErpCore.IntegrationTests.Auth;
using ErpCore.IntegrationTests.Sales;
using ErpCore.Modules.Identity.Infrastructure;
using Microsoft.Extensions.Caching.Hybrid;
using Microsoft.Extensions.DependencyInjection;
using static ErpCore.IntegrationTests.Payments.RefundCompany;

namespace ErpCore.IntegrationTests.Payments;

/// <summary>
/// What a shop manager may do with expenses (decision 133): record what the own shop paid from its till today, on the articles the administrator
/// opened for the shops, and see those rows. Not the bank, another day, another shop, another article, the full list, or an undo.
/// </summary>
public sealed class ShopExpenseTests(PostgresFixture postgres, RefundHost host) : IAsyncLifetime, IClassFixture<RefundHost>, IClassFixture<PostgresFixture>
{
    private const string Path = "/api/payments/shop-expenses";

    private static readonly string[] BothRoles = ["Sales", "Shop manager"];

    private static readonly string Day = Text(Today);

    private RefundCompany _company = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private SalesHarness Sales => _company.Sales;

    public async ValueTask InitializeAsync()
    {
        await host.EnsureStartedAsync(postgres);
        _company = await OpenAsync(host, "shopspend");
        await Sales.MapExpensesAsync();
        await Sales.OpenForShopsAsync("utilities");
    }

    public async ValueTask DisposeAsync() => await _company.DisposeAsync();

    [Fact]
    public async Task A_shop_manager_records_todays_cash_from_the_only_shop()
    {
        var (manager, user) = await _company.MemberAsync("shopspend", "Shop manager");

        var row = await CreatedAsync(SpendAsync(manager, comment: "Light bulb"));

        Assert.Equal((Day, "cash", "12.50", "utilities"), (Field(row, "date"), Field(row, "method"), Field(row, "amount"), Field(row, "category")));
        Assert.Equal((_company.Shop, user), (row.GetProperty("warehouseId").GetGuid(), row.GetProperty("createdBy").GetGuid()));
        var seen = await ListAsync(manager);
        Assert.Equal([Id(row)], Ids(seen));
        Assert.Equal("12.50", Field(seen, "total"));
        Assert.Equal([Id(row)], Ids(await Sales.ExpensesAsync()));
    }

    [Fact]
    public async Task A_date_or_a_method_in_the_body_changes_nothing()
    {
        var (manager, _) = await _company.MemberAsync("shopspend", "Shop manager");

        var row = await CreatedAsync(BffHarness.PostJsonAsync(
            manager,
            Path,
            new { category = "utilities", amount = "5.00", date = Text(Today.AddDays(-1)), method = "bank" },
            Key()));

        Assert.Equal((Day, "cash"), (Field(row, "date"), Field(row, "method")));
    }

    [Fact]
    public async Task Only_an_article_opened_for_the_shops_is_offered_and_accepted()
    {
        var tea = await Sales.AddArticleAsync("Tea", forShops: true);
        var hidden = await Sales.AddArticleAsync("Bonus", forShops: false);
        var (manager, _) = await _company.MemberAsync("shopspend", "Shop manager");

        Assert.Equal(["transport", "utilities", "other", tea], await OfferedAsync(manager));
        await CreatedAsync(SpendAsync(manager, tea));

        // The same answer for an article kept from the shops and for one that is not there.
        foreach (var category in new[] { "salary", "rent", hidden, "nothing" })
        {
            await RefusedAsync(SpendAsync(manager, category), HttpStatusCode.BadRequest, "payments.category_invalid");
        }

        await Sales.OpenForShopsAsync("utilities", active: false);
        await RefusedAsync(SpendAsync(manager), HttpStatusCode.Conflict, "payments.article_retired");
        Assert.Equal(["transport", "other", tea], await OfferedAsync(manager));
    }

    [Fact]
    public async Task A_shop_manager_sees_todays_cash_rows_of_the_own_shop_on_the_open_articles_only()
    {
        var second = await Sales.CreateWarehouseAsync("SECOND");
        var (manager, user) = await _company.MemberAsync("shopspend", "Shop manager");
        await LimitAsync(user, _company.Shop);

        var shown = Id(await Sales.CreatedExpenseAsync(Day, "1.00", "utilities", shop: _company.Shop));
        await Sales.CreatedExpenseAsync(Day, "2.00", "salary", shop: _company.Shop);
        await Sales.CreatedExpenseAsync(Day, "4.00", "utilities", shop: second);
        await Sales.CreatedExpenseAsync(Day, "8.00", "utilities", "bank");
        await Sales.CreatedExpenseAsync(Text(Today.AddDays(-1)), "16.00", "utilities", shop: _company.Shop);

        var seen = await ListAsync(manager);
        Assert.Equal([shown], Ids(seen));
        Assert.Equal("1.00", Field(seen, "total"));
        Assert.Equal("utilities", Field(Assert.Single(seen.GetProperty("totals").EnumerateArray()), "category"));
    }

    [Fact]
    public async Task The_own_shop_is_the_one_the_member_is_limited_to()
    {
        var second = await Sales.CreateWarehouseAsync("SECOND");
        var third = await Sales.CreateWarehouseAsync("THIRD");
        var (manager, user) = await _company.MemberAsync("shopspend", "Shop manager");

        // Several shops and no limit: nothing says which one is the manager's, so naming one does not help.
        await RefusedAsync(SpendAsync(manager, shop: second), HttpStatusCode.Conflict, "payments.own_shop_unknown");
        await RefusedAsync(manager.GetAsync(Path, Ct), HttpStatusCode.Conflict, "payments.own_shop_unknown");

        // A limited member spends only what the till holds, so both tills get cash first.
        await Sales.MapOwnerMoneyAsync();
        await CreatedAsync(Sales.OwnerAsync("in", "100.00", shop: second));
        await CreatedAsync(Sales.OwnerAsync("in", "100.00", shop: third));

        await LimitAsync(user, second);
        Assert.Equal(second, (await CreatedAsync(SpendAsync(manager))).GetProperty("warehouseId").GetGuid());
        await RefusedAsync(SpendAsync(manager, shop: third), HttpStatusCode.Forbidden, "access.out_of_scope");

        await LimitAsync(user, second, third);
        await RefusedAsync(SpendAsync(manager), HttpStatusCode.BadRequest, "payments.till_required");
        Assert.Equal(third, (await CreatedAsync(SpendAsync(manager, shop: third))).GetProperty("warehouseId").GetGuid());
        Assert.Equal(2, Ids(await ListAsync(manager)).Count);

        await LimitAsync(user);
        await RefusedAsync(SpendAsync(manager), HttpStatusCode.Conflict, "payments.own_shop_unknown");
    }

    [Fact]
    public async Task A_shop_manager_has_neither_the_full_list_nor_the_undo_and_the_accountant_no_shop_route()
    {
        var (manager, _) = await _company.MemberAsync("shopspend", "Shop manager");
        var expense = Id(await CreatedAsync(SpendAsync(manager)));

        Assert.Equal(HttpStatusCode.Forbidden, (await manager.GetAsync(ExpenseCalls.Path, Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await ExpenseCalls.ExpenseAsync(manager, Day)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await ExpenseCalls.UndoExpenseAsync(manager, expense, Day)).StatusCode);

        var (accountant, _) = await _company.MemberAsync("shopspend", "Accountant");
        Assert.Equal(HttpStatusCode.Forbidden, (await SpendAsync(accountant)).StatusCode);
        Assert.Equal([expense], Ids(await Sales.ExpensesAsync()));
    }

    [Fact]
    public async Task An_ordinary_seller_has_no_shop_route_until_the_administrator_gives_the_role()
    {
        var (seller, user) = await _company.MemberAsync("shopspend", "Sales");

        foreach (var path in new[] { Path, $"{Path}/articles" })
        {
            Assert.Equal(HttpStatusCode.Forbidden, (await seller.GetAsync(path, Ct)).StatusCode);
        }

        Assert.Equal(HttpStatusCode.Forbidden, (await SpendAsync(seller)).StatusCode);
        Assert.Empty(Ids(await Sales.ExpensesAsync()));

        var given = await BffHarness.PutJsonAsync(
            Sales.Client, $"/api/identity/members/{await MembershipAsync(user)}/roles", new { roles = BothRoles });
        Assert.Equal(HttpStatusCode.NoContent, given.StatusCode);

        Assert.Equal([Id(await CreatedAsync(SpendAsync(seller)))], Ids(await ListAsync(seller)));
    }

    [Fact]
    public async Task A_shop_expense_is_posted_and_an_undo_by_the_office_lowers_the_shops_total()
    {
        var (manager, _) = await _company.MemberAsync("shopspend", "Shop manager");
        var expense = Guid.Empty;
        await Sales.TrackedAsync(async () => expense = Id(await CreatedAsync(SpendAsync(manager))));
        Assert.Equal("posted", Field(Assert.Single((await ListAsync(manager)).GetProperty("rows").EnumerateArray()), "books"));

        await CreatedAsync(Sales.UndoExpenseAsync(expense, Day));

        var seen = await ListAsync(manager);
        Assert.Equal(2, Ids(seen).Count);
        Assert.Equal("0.00", Field(seen, "total"));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task What_the_member_wrote_today_stays_listed_with_its_undo_when_the_article_is_closed(bool active)
    {
        var (manager, _) = await _company.MemberAsync("shopspend", "Shop manager");
        var (colleague, _) = await _company.MemberAsync("shopspend", "Shop manager");
        var office = await Sales.SpentAsync(Day, "3.00", "utilities", shop: _company.Shop);
        var expense = Guid.Empty;
        await Sales.TrackedAsync(async () => expense = Id(await CreatedAsync(SpendAsync(manager))));
        Assert.Equal(2, Ids(await ListAsync(manager)).Count);

        await Sales.CloseForShopsAsync("utilities", active);

        var kept = await ListAsync(manager);
        Assert.Equal([expense], Ids(kept));
        Assert.Equal("12.50", Field(kept, "total"));
        Assert.Empty(Ids(await ListAsync(colleague)));

        // The undo follows the row it undoes, not the one who wrote it: the office's own row stays hidden with its undo.
        var undo = Id(await CreatedAsync(Sales.UndoExpenseAsync(expense, Day)));
        await CreatedAsync(Sales.UndoExpenseAsync(office, Day));

        var after = await ListAsync(manager);
        Assert.Equal(new[] { expense, undo }.Order(), Ids(after).Order());
        Assert.Equal("0.00", Field(after, "total"));
        Assert.Empty(Ids(await ListAsync(colleague)));
    }

    [Fact]
    public async Task The_undo_of_an_earlier_days_expense_is_not_todays_business_of_the_shop()
    {
        var (manager, _) = await _company.MemberAsync("shopspend", "Shop manager");
        var earlier = await Sales.SpentAsync(Text(Today.AddDays(-1)), "40.00", "utilities", shop: _company.Shop);
        var expense = Id(await CreatedAsync(SpendAsync(manager)));

        var undo = Id(await CreatedAsync(Sales.UndoExpenseAsync(earlier, Day)));

        var seen = await ListAsync(manager);
        Assert.Equal([expense], Ids(seen));
        Assert.Equal("12.50", Field(seen, "total"));
        Assert.Contains(undo, Ids(await Sales.ExpensesAsync()));
    }

    [Fact]
    public async Task A_shop_expense_needs_a_key_and_a_good_amount()
    {
        var (manager, _) = await _company.MemberAsync("shopspend", "Shop manager");

        await RefusedAsync(BffHarness.PostJsonAsync(manager, Path, new { category = "utilities", amount = "1.00" }), HttpStatusCode.BadRequest, "payments.key_required");
        await RefusedAsync(SpendAsync(manager, amount: "one"), HttpStatusCode.BadRequest, "payments.amount_format");
        await RefusedAsync(SpendAsync(manager, amount: "0"), HttpStatusCode.BadRequest, "payments.amount_invalid");
        Assert.Empty(Ids(await ListAsync(manager)));
    }

    private static Guid Id(JsonElement row) => row.GetProperty("id").GetGuid();

    private static string? Field(JsonElement row, string name) => row.GetProperty(name).GetString();

    private static List<Guid> Ids(JsonElement list) => [.. list.GetProperty("rows").EnumerateArray().Select(Id)];

    private static Dictionary<string, string> Key() => new() { ["Idempotency-Key"] = Guid.NewGuid().ToString("N") };

    private static Task<HttpResponseMessage> SpendAsync(
        HttpClient browser, string category = "utilities", string amount = "12.50", Guid? shop = null, string? comment = null) =>
        BffHarness.PostJsonAsync(browser, Path, new { category, amount, warehouseId = shop, comment }, Key());

    private static async Task<JsonElement> ListAsync(HttpClient browser)
    {
        var response = await browser.GetAsync(Path, Ct);
        Assert.True(response.StatusCode == HttpStatusCode.OK, await response.Content.ReadAsStringAsync(Ct));
        return await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
    }

    private static async Task<List<string>> OfferedAsync(HttpClient browser) =>
        [.. (await browser.GetFromJsonAsync<JsonElement>($"{Path}/articles", Ct)).GetProperty("rows").EnumerateArray().Select(row => Field(row, "code")!)];

    /// <summary>
    /// Limits the member to the shops by writing the rows, and drops the member's
    /// cached access.
    /// </summary>
    private async Task LimitAsync(Guid user, params Guid[] shops)
    {
        var membership = await MembershipAsync(user);
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        await TestDatabase.ExecuteAsync(owner, $"DELETE FROM identity.membership_locations WHERE membership_id = '{membership}'", Ct);
        await TestDatabase.ExecuteAsync(owner, $"DELETE FROM identity.membership_scopes WHERE membership_id = '{membership}'", Ct);
        await TestDatabase.ExecuteAsync(
            owner,
            $"INSERT INTO identity.membership_scopes (membership_id, tenant_id, restrict_locations) VALUES ('{membership}', '{Sales.Tenant.Value}', true)",
            Ct);
        foreach (var shop in shops)
        {
            await TestDatabase.ExecuteAsync(
                owner,
                $"INSERT INTO identity.membership_locations (membership_id, warehouse_id, tenant_id) VALUES ('{membership}', '{shop}', '{Sales.Tenant.Value}')",
                Ct);
        }

        await host.Harness.Factory.Services.GetRequiredService<HybridCache>().RemoveAsync(AccessCache.Key(user, Sales.Tenant), Ct);
    }

    private async Task<Guid> MembershipAsync(Guid user)
    {
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        return Guid.Parse(Assert.Single(await TestDatabase.StringsAsync(
            owner, $"SELECT id::text FROM identity.tenant_memberships WHERE tenant_id = '{Sales.Tenant.Value}' AND user_id = '{user}'", Ct)));
    }
}
