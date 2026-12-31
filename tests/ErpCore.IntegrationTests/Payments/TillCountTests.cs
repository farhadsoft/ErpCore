using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ErpCore.IntegrationTests.Auth;
using ErpCore.IntegrationTests.Sales;
using static ErpCore.IntegrationTests.Payments.RefundCompany;

namespace ErpCore.IntegrationTests.Payments;

/// <summary>
/// The count of a till (decision 208): the counted sum and what the program says are kept side by side, no money moves, and whoever
/// counted says once why they differ.
/// </summary>
public sealed class TillCountTests(PostgresFixture postgres, RefundHost host) : IAsyncLifetime, IClassFixture<RefundHost>, IClassFixture<PostgresFixture>
{
    private const string Counts = "/api/payments/till-counts";

    private static readonly string Day = Text(Today);

    private RefundCompany _company = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private SalesHarness Sales => _company.Sales;

    private HttpClient Admin => _company.Sales.Client;

    public async ValueTask InitializeAsync()
    {
        await host.EnsureStartedAsync(postgres);
        _company = await OpenAsync(host, "tillcount");
    }

    public async ValueTask DisposeAsync() => await _company.DisposeAsync();

    [Fact]
    public async Task A_count_stands_beside_what_the_till_holds_and_moves_nothing()
    {
        await Sales.MapExpensesAsync();
        var second = await Sales.CreateWarehouseAsync("SECOND");
        await Sales.TrackedAsync(async () =>
        {
            await FillAsync("80.00", _company.Shop);
            await FillAsync("33.00", second);
            var owed = await _company.OwedInvoiceAsync();
            await CreatedAsync(_company.RefundAsync(owed, "9.00", "cash", till: _company.Shop));
            await Sales.CreatedExpenseAsync(Day, "12.30", shop: _company.Shop);
            await CreatedAsync(Sales.TransferAsync(Place.Till(_company.Shop), Place.Till(second), "8.70", Day));
        });
        var before = await TillsAsync();
        var journals = await JournalsAsync();

        var count = await CountedAsync(Admin, "47.50", _company.Shop);

        Assert.Equal(("47.50", "50.00", "-2.50"), Figures(count));
        Assert.Equal(
            (_company.Shop, "Warehouse MAIN", Day, "PLN", true),
            (count.GetProperty("warehouseId").GetGuid(), Field(count, "warehouseName"), Field(count, "date"), Field(count, "currency"), CanExplain(count)));
        Assert.Equal(before, await TillsAsync());
        Assert.Contains("50.00", before, StringComparison.Ordinal);
        Assert.Equal(journals, await JournalsAsync());
        Assert.Equal(("41.70", "41.70", "0.00"), Figures(await CountedAsync(Admin, "41.7", second)));
    }

    [Fact]
    public async Task An_empty_drawer_and_a_till_below_zero_are_counted_too()
    {
        await Sales.MapExpensesAsync();
        Assert.Equal(("0.00", "0.00", "0.00"), Figures(await CountedAsync(Admin, "0", _company.Shop)));

        await Sales.SpentAsync(Day, "10.00", shop: _company.Shop);

        // The only shop of the company needs no name.
        Assert.Equal(("0.00", "-10.00", "10.00"), Figures(await CountedAsync(Admin, "0.00")));
    }

    [Fact]
    public async Task The_reason_is_given_once_by_whoever_counted_and_only_for_a_difference()
    {
        var cashier = await LimitedAsync(_company.Shop);
        var count = await CountedAsync(cashier, "5.00", _company.Shop);
        var id = Id(count);

        await ReasonRefusedAsync(ExplainAsync(Admin, id, "Mine"), HttpStatusCode.Forbidden, "payments.count_not_yours", count);
        await RefusedAsync(ExplainAsync(cashier, id, "  "), HttpStatusCode.BadRequest, "payments.reason_invalid");
        await RefusedAsync(ExplainAsync(cashier, id, "two\nlines"), HttpStatusCode.BadRequest, "payments.reason_invalid");
        Assert.Null(Field(Assert.Single(await RowsAsync(cashier)), "reason"));

        var explained = await CreatedAsync(ExplainAsync(cashier, id, " Change left by Aysel "));
        Assert.Equal((id, "Change left by Aysel", false), (Id(explained), Field(explained, "reason"), CanExplain(explained)));
        Assert.Equal(("5.00", "0.00", "5.00"), Figures(explained));
        await ReasonRefusedAsync(ExplainAsync(cashier, id, "Another"), HttpStatusCode.Conflict, "payments.count_reason_exists", count);
        var row = Assert.Single(await RowsAsync(cashier));
        Assert.Equal(("Change left by Aysel", false), (Field(row, "reason"), CanExplain(row)));

        var equal = await CountedAsync(cashier, "0.00", _company.Shop);
        Assert.False(CanExplain(equal));
        await ReasonRefusedAsync(ExplainAsync(cashier, Id(equal), "Nothing"), HttpStatusCode.Conflict, "payments.count_matches", equal);
        await RefusedAsync(ExplainAsync(cashier, Guid.CreateVersion7(), "Nothing"), HttpStatusCode.NotFound, "payments.count_not_found");

        // The reason may name a person: the audit log knows that it was given, not what it says.
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        var trail = $"SELECT count(*) FROM audit.entries WHERE tenant_id = '{Sales.Tenant.Value}' AND entity_type = 'TillCountReason'";
        Assert.Equal(1, await TestDatabase.CountAsync(owner, trail, Ct));
        Assert.Equal(0, await TestDatabase.CountAsync(owner, $"{trail} AND changes::text LIKE '%Aysel%'", Ct));
    }

    /// <summary>A refused reason says which till and which day it is about (decision 174).</summary>
    private static async Task ReasonRefusedAsync(Task<HttpResponseMessage> answer, HttpStatusCode status, string code, JsonElement count)
    {
        var refused = await answer;
        Assert.Equal((status, code), (refused.StatusCode, await SalesHarness.CodeOf(refused)));
        var problem = await refused.Content.ReadFromJsonAsync<JsonElement>(Ct);
        Assert.Equal(("Warehouse MAIN", Field(count, "date")), (Field(problem, "shopName"), Field(problem, "date")));
        Assert.Contains(
            $"the till of Warehouse MAIN on {Field(count, "date")}",
            problem.GetProperty("errors").GetProperty("/reason")[0].GetString()!,
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task Of_two_reasons_at_once_one_is_kept()
    {
        var id = Id(await CountedAsync(Admin, "5.00", _company.Shop));

        var answers = await Task.WhenAll(Enumerable.Range(0, 6).Select(number => ExplainAsync(Admin, id, $"Reason {number}")));

        Assert.Single(answers, answer => answer.StatusCode == HttpStatusCode.Created);
        foreach (var refused in answers.Where(answer => answer.StatusCode != HttpStatusCode.Created))
        {
            Assert.Equal((HttpStatusCode.Conflict, "payments.count_reason_exists"), (refused.StatusCode, await SalesHarness.CodeOf(refused)));
        }
    }

    [Theory]
    [InlineData(null, "payments.count_missing")]
    [InlineData(" ", "payments.count_missing")]
    [InlineData("12,50", "payments.amount_format")]
    [InlineData("-0.01", "payments.count_negative")]
    [InlineData("1.005", "payments.count_decimals")]
    [InlineData("10000000000000000", "payments.count_too_large")]
    public async Task A_sum_that_cannot_be_counted_is_refused_by_the_name_of_its_till(string? counted, string code)
    {
        var refused = await CountAsync(Admin, counted, _company.Shop);

        Assert.Equal((HttpStatusCode.BadRequest, code), (refused.StatusCode, await SalesHarness.CodeOf(refused)));
        var problem = await refused.Content.ReadFromJsonAsync<JsonElement>(Ct);
        Assert.Equal("Warehouse MAIN", Field(problem, "shopName"));
        Assert.Contains("Warehouse MAIN", problem.GetProperty("errors").GetProperty("/counted")[0].GetString()!, StringComparison.Ordinal);
        Assert.Empty(await RowsAsync(Admin));
    }

    [Fact]
    public async Task The_till_is_named_when_there_are_several_and_a_closed_one_is_not_counted()
    {
        var second = await Sales.CreateWarehouseAsync("SECOND");
        await RefusedAsync(CountAsync(Admin, "1.00"), HttpStatusCode.BadRequest, "payments.till_required");
        await RefusedAsync(CountAsync(Admin, "1.00", Guid.CreateVersion7()), HttpStatusCode.NotFound, "payments.till_not_found");
        await RefusedAsync(Admin.GetAsync($"{Counts}?warehouseId={Guid.CreateVersion7()}", Ct), HttpStatusCode.NotFound, "payments.till_not_found");
        await CountedAsync(Admin, "1.00", second);

        await _company.DeactivateAsync(second, "SECOND");

        var closed = await CountAsync(Admin, "1.00", second);
        Assert.Equal((HttpStatusCode.Conflict, "payments.count_till_closed"), (closed.StatusCode, await SalesHarness.CodeOf(closed)));
        Assert.Equal("Warehouse SECOND", Field(await closed.Content.ReadFromJsonAsync<JsonElement>(Ct), "shopName"));

        // What was counted while it was in use stays readable.
        Assert.Single(await RowsAsync(Admin, $"?warehouseId={second}"));
    }

    [Fact]
    public async Task A_limited_member_counts_their_own_till_and_sees_every_count_of_it()
    {
        var second = await Sales.CreateWarehouseAsync("SECOND");
        var cashier = await LimitedAsync(_company.Shop);
        var admins = Id(await CountedAsync(Admin, "1.00", _company.Shop));
        var others = Id(await CountedAsync(Admin, "2.00", second));

        // Their only shop needs no name.
        var own = await CountedAsync(cashier, "3.00");
        Assert.Equal(_company.Shop, own.GetProperty("warehouseId").GetGuid());

        await RefusedAsync(CountAsync(cashier, "3.00", second), HttpStatusCode.Forbidden, "access.out_of_scope");
        await RefusedAsync(ExplainAsync(cashier, others, "Mine"), HttpStatusCode.Forbidden, "access.out_of_scope");
        await RefusedAsync(cashier.GetAsync($"{Counts}?warehouseId={second}", Ct), HttpStatusCode.Forbidden, "access.out_of_scope");
        var seen = await RowsAsync(cashier);
        Assert.Equal([Id(own), admins], seen.Select(Id));
        Assert.Equal([true, false], seen.Select(CanExplain));
    }

    [Fact]
    public async Task A_member_without_the_right_to_money_paid_out_sees_only_what_they_counted()
    {
        var (seller, user) = await _company.MemberAsync("tillcount", "Cashier");
        var admins = Id(await CountedAsync(Admin, "1.00", _company.Shop));
        var own = await CountedAsync(seller, "2.00", _company.Shop);
        Assert.Equal(user, own.GetProperty("createdBy").GetGuid());

        Assert.Equal([Id(own)], (await RowsAsync(seller)).Select(Id));
        Assert.Equal([Id(own)], (await RowsAsync(seller, $"?warehouseId={_company.Shop}")).Select(Id));
        Assert.Equal([Id(own), admins], (await RowsAsync(Admin)).Select(Id));
    }

    [Fact]
    public async Task Another_company_neither_sees_a_count_nor_explains_it()
    {
        var id = Id(await CountedAsync(Admin, "1.00", _company.Shop));
        await using var other = await OpenAsync(host, "tillcountb");

        Assert.Empty(await RowsAsync(other.Sales.Client));
        await RefusedAsync(ExplainAsync(other.Sales.Client, id, "Mine"), HttpStatusCode.NotFound, "payments.count_not_found");
        await RefusedAsync(CountAsync(other.Sales.Client, "1.00", _company.Shop), HttpStatusCode.NotFound, "payments.till_not_found");
    }

    [Fact]
    public async Task The_list_comes_in_pages_newest_first()
    {
        // The clock of this host stands still, so all five carry one moment and the pages have only the ids to go by.
        var made = new List<Guid>();
        for (var number = 1; number <= 5; number++)
        {
            made.Add(Id(await CountedAsync(Admin, $"{number}.00", _company.Shop)));
        }

        var seen = new List<Guid>();
        var pages = 0;
        string? cursor = null;
        do
        {
            var response = await Admin.GetAsync($"{Counts}?limit=2{(cursor is null ? string.Empty : $"&cursor={cursor}")}", Ct);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            seen.AddRange((await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("rows").EnumerateArray().Select(Id));
            cursor = response.Headers.TryGetValues("Next-Cursor", out var next) ? Assert.Single(next) : null;
            pages++;
        }
        while (cursor is not null && pages < 5);

        Assert.Equal((3, 5), (pages, seen.Count));
        Assert.Equal(Enumerable.Reverse(made), seen);
        await RefusedAsync(Admin.GetAsync($"{Counts}?cursor=nonsense", Ct), HttpStatusCode.BadRequest, "payments.cursor_invalid");
    }

    [Fact]
    public async Task A_company_without_a_shop_counts_its_one_till_on_its_own_day()
    {
        await using var company = SalesHarness.OnHost(host.Harness, "tillcountn");
        await company.InitializeAsync();
        await company.MapExpensesAsync();
        await company.SpentAsync(Day, "4.00");
        Assert.True((await company.PutJsonAsync("/api/identity/company/time-zone", new { timeZone = "Asia/Baku" })).IsSuccessStatusCode);

        var count = await CountedAsync(company.Client, "1.00");

        Assert.Equal(("1.00", "-4.00", "5.00"), Figures(count));
        Assert.Equal((null, null), (Field(count, "warehouseId"), Field(count, "warehouseName")));

        // 20:30 UTC is after midnight in Baku.
        Assert.Equal(Text(Today.AddDays(1)), Field(count, "date"));
        var refused = await CountAsync(company.Client, "-1");
        Assert.Equal("payments.count_negative", await SalesHarness.CodeOf(refused));
        Assert.False((await refused.Content.ReadFromJsonAsync<JsonElement>(Ct)).TryGetProperty("shopName", out _));
    }

    private static string? Field(JsonElement body, string name) => body.GetProperty(name).GetString();

    private static Guid Id(JsonElement count) => count.GetProperty("id").GetGuid();

    private static bool CanExplain(JsonElement count) => count.GetProperty("canGiveReason").GetBoolean();

    private static (string? Counted, string? Expected, string? Difference) Figures(JsonElement count) =>
        (Field(count, "counted"), Field(count, "expected"), Field(count, "difference"));

    private static Task<HttpResponseMessage> CountAsync(HttpClient browser, string? counted, Guid? shop = null) =>
        PostAsync(browser, Counts, new { warehouseId = shop, counted });

    private static Task<JsonElement> CountedAsync(HttpClient browser, string counted, Guid? shop = null) =>
        CreatedAsync(CountAsync(browser, counted, shop));

    private static Task<HttpResponseMessage> ExplainAsync(HttpClient browser, Guid count, string reason) =>
        PostAsync(browser, $"{Counts}/{count}/reason", new { reason });

    private static Task<HttpResponseMessage> PostAsync(HttpClient browser, string path, object body) =>
        BffHarness.PostJsonAsync(browser, path, body, new Dictionary<string, string> { ["Idempotency-Key"] = Guid.NewGuid().ToString("N") });

    private static async Task<List<JsonElement>> RowsAsync(HttpClient browser, string query = "") =>
        [.. (await browser.GetFromJsonAsync<JsonElement>($"{Counts}{query}", Ct)).GetProperty("rows").EnumerateArray()];

    /// <summary>Everything the screens show of the tills, as text.</summary>
    private async Task<string> TillsAsync() =>
        await Admin.GetStringAsync("/api/payments/tills", Ct) + await Admin.GetStringAsync("/api/payments/tills/today", Ct);

    private async Task<long> JournalsAsync()
    {
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        return await TestDatabase.CountAsync(owner, $"SELECT count(*) FROM ledger.journal_entries WHERE tenant_id = '{Sales.Tenant.Value}'", Ct);
    }

    private async Task FillAsync(string amount, Guid shop) =>
        await CreatedAsync(_company.PayAsync(await _company.InvoiceAsync(), amount, "cash", Today, shop));

    /// <summary>A cashier the administrator limited to the shop.</summary>
    private async Task<HttpClient> LimitedAsync(Guid shop)
    {
        var (browser, user) = await _company.MemberAsync("tillcount", "Cashier");
        var members = await Admin.GetFromJsonAsync<JsonElement>("/api/identity/members", Ct);
        var membership = members.EnumerateArray().Single(member => member.GetProperty("userId").GetGuid() == user).GetProperty("membershipId").GetGuid();
        var scoped = await Sales.PutJsonAsync(
            $"/api/identity/members/{membership}/scope", new { restrictLocations = true, warehouseIds = new[] { shop } });
        Assert.True(scoped.StatusCode == HttpStatusCode.NoContent, await scoped.Content.ReadAsStringAsync(Ct));
        return browser;
    }
}
