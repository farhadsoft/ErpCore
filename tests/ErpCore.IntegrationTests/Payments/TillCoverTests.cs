using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ErpCore.IntegrationTests.Auth;
using ErpCore.IntegrationTests.Sales;
using static ErpCore.IntegrationTests.Payments.RefundCompany;

namespace ErpCore.IntegrationTests.Payments;

/// <summary>
/// A member limited to shops pays out of a till no more cash than the program says is in it (decision 193). Whoever may undo payments
/// (the administrator and the accountant) and a member who is not limited are not stopped.
/// </summary>
public sealed class TillCoverTests(PostgresFixture postgres, RefundHost host) : IAsyncLifetime, IClassFixture<RefundHost>, IClassFixture<PostgresFixture>
{
    private const string NotEnough = "payments.till_not_enough";

    private static readonly string Day = Text(Today);

    private RefundCompany _company = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private SalesHarness Sales => _company.Sales;

    public async ValueTask InitializeAsync()
    {
        await host.EnsureStartedAsync(postgres);
        _company = await OpenAsync(host, "tillcover");
        await Sales.MapExpensesAsync();
        await Sales.OpenForShopsAsync("utilities");
    }

    public async ValueTask DisposeAsync() => await _company.DisposeAsync();

    [Fact]
    public async Task A_limited_seller_writes_no_more_than_the_till_holds()
    {
        var seller = await LimitedAsync([_company.Shop], "Cashier", "Shop expenses");
        await FillAsync("20.00");

        var told = await NotEnoughAsync(SpendAsync(seller, "20.01"));
        Assert.Equal(
            ("20.00", "20.01", "PLN", "Warehouse MAIN"),
            (Field(told, "available"), Field(told, "amount"), Field(told, "currency"), Field(told, "shopName")));

        await CreatedAsync(SpendAsync(seller, "20.00"));
        Assert.Equal("0.00", Field(await NotEnoughAsync(SpendAsync(seller, "0.01")), "available"));
    }

    [Fact]
    public async Task The_administrator_is_not_stopped_and_an_emptied_till_is_told_as_zero()
    {
        var seller = await LimitedAsync([_company.Shop], "Cashier", "Shop expenses");

        await Sales.SpentAsync(Day, "500.00", "utilities", shop: _company.Shop);

        Assert.Equal("0.00", Field(await NotEnoughAsync(SpendAsync(seller, "1.00")), "available"));
    }

    [Fact]
    public async Task A_seller_who_is_not_limited_is_not_stopped()
    {
        var (seller, user) = await _company.MemberAsync("tillcover", "Cashier");
        await RolesAsync(await MembershipAsync(user), "Cashier", "Shop expenses");

        await CreatedAsync(SpendAsync(seller, "12.50"));
    }

    [Fact]
    public async Task A_member_who_may_not_read_payments_is_not_told_what_the_till_holds()
    {
        var seller = await LimitedAsync([_company.Shop], "Shop expenses");
        await FillAsync("20.00");

        var told = await NotEnoughAsync(SpendAsync(seller, "21.00"));

        Assert.False(told.TryGetProperty("available", out _));
        Assert.DoesNotContain("20.00", told.GetRawText(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Two_at_once_cannot_both_be_paid_from_the_same_money()
    {
        var first = await LimitedAsync([_company.Shop], "Cashier", "Shop expenses");
        var second = await LimitedAsync([_company.Shop], "Cashier", "Shop expenses");
        await FillAsync("20.00");

        var answers = await Task.WhenAll(
            Enumerable.Range(0, 6).Select(number => SpendAsync(number % 2 == 0 ? first : second, "15.00")));

        Assert.Single(answers, answer => answer.StatusCode == HttpStatusCode.Created);
        foreach (var refused in answers.Where(answer => answer.StatusCode != HttpStatusCode.Created))
        {
            Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
            Assert.Equal(NotEnough, await SalesHarness.CodeOf(refused));
        }
    }

    [Fact]
    public async Task A_limited_cashier_gives_back_no_more_cash_than_the_till_holds()
    {
        var cashier = await LimitedAsync([_company.Shop], "Cashier");
        var invoice = await _company.OwedInvoiceAsync(paidBy: "cash");
        await Sales.SpentAsync(Day, "90.00", "utilities", shop: _company.Shop);

        var told = await NotEnoughAsync(RefundAsync(cashier, invoice, "25.00", "cash", till: _company.Shop));
        Assert.Equal("10.00", Field(told, "available"));

        await CreatedAsync(RefundAsync(cashier, invoice, "10.00", "cash", till: _company.Shop));
    }

    [Fact]
    public async Task Money_taken_on_an_order_is_not_given_back_out_of_an_emptied_till()
    {
        await Sales.StopVatAsync("2026-01-01");
        await Sales.MapAdvancesAsync();
        var cashier = await LimitedAsync([_company.Shop], "Cashier");
        var order = await Sales.AdvanceOrderAsync(_company.Customer, _company.Shop, _company.Product);
        await Sales.TakenAsync(order, "20.00", "cash", _company.Shop);
        await Sales.SpentAsync(Day, "15.00", "utilities", shop: _company.Shop);

        var told = await NotEnoughAsync(AdvanceCalls.GiveBackAsync(cashier, order, "20.00", "cash", till: _company.Shop));
        Assert.Equal("5.00", Field(told, "available"));

        await CreatedAsync(AdvanceCalls.GiveBackAsync(cashier, order, "5.00", "cash", till: _company.Shop));
    }

    [Fact]
    public async Task Whoever_pays_money_out_but_may_not_undo_it_is_stopped_at_the_till_too()
    {
        await Sales.MapOwnerMoneyAsync();
        var second = await Sales.CreateWarehouseAsync("SECOND");
        await AddRoleAsync("Till keeper", "payments.read", "payments.out");
        var keeper = await LimitedAsync([_company.Shop, second], "Till keeper");
        await FillAsync("20.00");

        await NotEnoughAsync(ExpenseCalls.ExpenseAsync(keeper, Day, "20.01", shop: _company.Shop));
        await NotEnoughAsync(PostAsync(
            keeper,
            MoneyMoveCalls.Transfers,
            MoneyMoveCalls.TransferBody(Place.Till(_company.Shop), Place.Till(second), "20.01", Day)));
        await NotEnoughAsync(PostAsync(
            keeper,
            MoneyMoveCalls.OwnerMoney,
            new { date = Day, direction = "out", method = "cash", warehouseId = _company.Shop, amount = "20.01" }));

        // Money put in is not money paid out.
        await CreatedAsync(PostAsync(
            keeper,
            MoneyMoveCalls.OwnerMoney,
            new { date = Day, direction = "in", method = "cash", warehouseId = second, amount = "500.00" }));
        await CreatedAsync(PostAsync(
            keeper,
            MoneyMoveCalls.Transfers,
            MoneyMoveCalls.TransferBody(Place.Till(_company.Shop), Place.Till(second), "20.00", Day)));
        Assert.Equal("0.00", Field(await NotEnoughAsync(ExpenseCalls.ExpenseAsync(keeper, Day, "0.01", shop: _company.Shop)), "available"));
    }

    private static string? Field(JsonElement body, string name) => body.GetProperty(name).GetString();

    private static Task<HttpResponseMessage> PostAsync(HttpClient browser, string path, object body) =>
        BffHarness.PostJsonAsync(browser, path, body, new Dictionary<string, string> { ["Idempotency-Key"] = Guid.NewGuid().ToString("N") });

    private static Task<HttpResponseMessage> SpendAsync(HttpClient browser, string amount) =>
        PostAsync(browser, "/api/payments/shop-expenses", new { category = "utilities", amount });

    /// <summary>The body of the refusal.</summary>
    private static async Task<JsonElement> NotEnoughAsync(Task<HttpResponseMessage> call)
    {
        var response = await call;
        Assert.True(
            response.StatusCode == HttpStatusCode.Conflict,
            $"answered {(int)response.StatusCode}: {await response.Content.ReadAsStringAsync(Ct)}");
        Assert.Equal(NotEnough, await SalesHarness.CodeOf(response));
        return await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
    }

    /// <summary>Cash into the shop's till, taken on an invoice by the administrator.</summary>
    private async Task FillAsync(string amount)
    {
        var invoice = await _company.InvoiceAsync();
        await CreatedAsync(_company.PayAsync(invoice, amount, "cash", Today, _company.Shop));
    }

    /// <summary>A member with the roles, limited to the shops by the administrator.</summary>
    private async Task<HttpClient> LimitedAsync(Guid[] shops, params string[] roles)
    {
        var (browser, user) = await _company.MemberAsync("tillcover", "Cashier");
        var membership = await MembershipAsync(user);
        await RolesAsync(membership, roles);
        var scoped = await Sales.PutJsonAsync(
            $"/api/identity/members/{membership}/scope", new { restrictLocations = true, warehouseIds = shops });
        Assert.True(scoped.StatusCode == HttpStatusCode.NoContent, await scoped.Content.ReadAsStringAsync(Ct));
        return browser;
    }

    private async Task RolesAsync(Guid membership, params string[] roles)
    {
        var given = await Sales.PutJsonAsync($"/api/identity/members/{membership}/roles", new { roles });
        Assert.True(given.StatusCode == HttpStatusCode.NoContent, await given.Content.ReadAsStringAsync(Ct));
    }

    private async Task<Guid> MembershipAsync(Guid user)
    {
        var members = await Sales.Client.GetFromJsonAsync<JsonElement>("/api/identity/members", Ct);
        return members.EnumerateArray().Single(member => member.GetProperty("userId").GetGuid() == user).GetProperty("membershipId").GetGuid();
    }

    /// <summary>A role no company starts with, written as the table owner.</summary>
    private async Task AddRoleAsync(string name, params string[] permissions)
    {
        var tenant = Sales.Tenant.Value;
        var role = Guid.CreateVersion7();
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        await TestDatabase.ExecuteAsync(owner, $"SELECT set_config('app.tenant_id', '{tenant}', false)", Ct);
        await TestDatabase.ExecuteAsync(
            owner, $"INSERT INTO identity.tenant_roles (id, tenant_id, name) VALUES ('{role}', '{tenant}', '{name}')", Ct);
        foreach (var permission in permissions)
        {
            await TestDatabase.ExecuteAsync(
                owner,
                $"INSERT INTO identity.tenant_role_permissions (role_id, permission, tenant_id) VALUES ('{role}', '{permission}', '{tenant}')",
                Ct);
        }
    }
}
