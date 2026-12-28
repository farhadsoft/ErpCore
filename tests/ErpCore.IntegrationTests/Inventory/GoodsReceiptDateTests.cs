using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ErpCore.IntegrationTests.Auth;
using ErpCore.IntegrationTests.Sales;
using Npgsql;

namespace ErpCore.IntegrationTests.Inventory;

/// <summary>
/// The date chosen for a goods receipt (GH #786), on a clock that stands at 20:30 UTC on 31 December: already 1 January in Baku,
/// still 31 December in Warsaw and in UTC.
/// </summary>
public sealed class GoodsReceiptDateTests(PostgresFixture postgres) : IAsyncLifetime, IClassFixture<PostgresFixture>
{
    // A New Year still to come: the sign-in cookie expires by this clock, and the test client reads that expiry by the real one.
    private static readonly int Year = DateTime.UtcNow.Year + 1;

    /// <summary>Baku's today.</summary>
    private static readonly DateOnly Today = new(Year + 1, 1, 1);

    private static readonly DateTimeOffset Now = new(Year, 12, 31, 20, 30, 0, TimeSpan.Zero);

    private BffHarness _harness = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _harness = new BffHarness(postgres, now: Now);
        await _harness.InitializeAsync();
    }

    public async ValueTask DisposeAsync() => await _harness.DisposeAsync();

    [Fact]
    public async Task A_receipt_dated_three_days_back_is_in_stock_and_in_the_books_from_that_day()
    {
        await using var company = await CompanyAsync();
        var warehouse = await company.CreateWarehouseAsync();
        var product = await company.CreateProductAsync(vatRate: "18");
        var date = Today.AddDays(-3);

        JsonElement posted = default;
        await company.TrackedAsync(async () => posted = await PostedAsync(company, warehouse, product, "5", "10", date));

        Assert.Equal(Text(date), posted.GetProperty("documentDate").GetString());
        Assert.Equal(0m, (await StockAsOfAsync(company, date.AddDays(-1))).Quantity);
        var stock = await StockAsOfAsync(company, date);
        Assert.Equal((5m, 50m), stock);

        await using var owner = await OwnerAsync();
        Assert.Equal(
            [$"{Text(date)}|{Text(date)}"],
            await TestDatabase.StringsAsync(
                owner,
                $"""
                SELECT m.movement_date::text || '|' || e.date::text
                  FROM inventory.stock_movements m
                  JOIN ledger.journal_entries e ON e.tenant_id = m.tenant_id AND e.source_event_id = m.id
                 WHERE m.tenant_id = '{company.Tenant.Value}'
                """,
                Ct));

        // The stock account is the one the receipt debits; its balance on that day is the value of the stock on that day.
        Assert.Equal(
            ["50.00"],
            await TestDatabase.StringsAsync(
                owner,
                $"""
                SELECT round(sum(l.debit - l.credit), 2)::text
                  FROM ledger.journal_lines l
                  JOIN ledger.journal_entries e ON e.id = l.entry_id
                 WHERE e.tenant_id = '{company.Tenant.Value}' AND e.date <= '{Text(date)}' AND l.debit + l.credit > 0
                   AND l.account_code IN (SELECT account_code FROM ledger.journal_lines WHERE entry_id = e.id AND debit > 0)
                """,
                Ct));

        var movement = Assert.Single((await company.Client.GetFromJsonAsync<JsonElement>("/api/inventory/movements", Ct))
            .GetProperty("items").EnumerateArray());
        Assert.Equal(Text(date), movement.GetProperty("documentDate").GetString());

        var export = await company.Client.GetStringAsync("/api/inventory/movements/export?format=csv", Ct);
        var lines = export.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var header = lines[0].Split(',');
        Assert.Equal("Date", header[1]);
        Assert.Equal(Text(date), lines[1].Split(',')[1]);
    }

    [Fact]
    public async Task A_receipt_dated_in_the_old_year_takes_that_years_number()
    {
        await using var company = await CompanyAsync();
        var warehouse = await company.CreateWarehouseAsync();
        var product = await company.CreateProductAsync(vatRate: "18");

        var today = await PostedAsync(company, warehouse, product, "1", "10", date: null);
        var earlier = await PostedAsync(company, warehouse, product, "1", "10", Today.AddDays(-1));

        Assert.Equal($"MD/{Year + 1}/0001", today.GetProperty("number").GetString());
        Assert.Equal($"MD/{Year}/0001", earlier.GetProperty("number").GetString());
    }

    [Fact]
    public async Task A_date_after_the_companys_today_or_before_2000_is_refused()
    {
        // At 20:30 UTC Baku is past midnight and Warsaw is not: the same date is today for one and the future for the other.
        foreach (var (country, currency, vatRate, today) in new[] { ("AZ", "AZN", "18", Today), ("PL", "PLN", "23", Today.AddDays(-1)) })
        {
            await using var company = await CompanyAsync(country, currency);
            var warehouse = await company.CreateWarehouseAsync();
            var product = await company.CreateProductAsync(vatRate: vatRate);

            await RefusedAsync(company, warehouse, product, today.AddDays(1), HttpStatusCode.BadRequest, "inventory.date_in_future");
            await RefusedAsync(
                company, warehouse, product, new DateOnly(1999, 12, 31), HttpStatusCode.BadRequest, "inventory.date_before_floor");
            await PostedAsync(company, warehouse, product, "1", "10", today);
            await PostedAsync(company, warehouse, product, "1", "10", new DateOnly(2000, 1, 1));
            Assert.Equal(2m, await company.StockAsync(warehouse, product));
        }
    }

    [Fact]
    public async Task An_issue_and_a_transfer_take_no_date()
    {
        await using var company = await CompanyAsync();
        var warehouse = await company.CreateWarehouseAsync();
        var other = await company.CreateWarehouseAsync("OTHER");
        var product = await company.CreateProductAsync(vatRate: "18");
        await PostedAsync(company, warehouse, product, "5", "10", date: null);

        foreach (var (route, target) in new[] { ("issues", (Guid?)null), ("transfers", other) })
        {
            var response = await company.PostJsonAsync(
                $"/api/inventory/{route}",
                new
                {
                    warehouseId = warehouse,
                    targetWarehouseId = target,
                    documentDate = Text(Today),
                    lines = new[] { new { productId = product, quantity = "1" } },
                });
            Assert.False(response.IsSuccessStatusCode, route);
        }

        Assert.Equal(5m, await company.StockAsync(warehouse, product));
    }

    [Fact]
    public async Task A_back_dated_receipt_recosts_nothing_already_issued_and_the_next_issue_takes_the_new_average()
    {
        await using var company = await CompanyAsync();
        var warehouse = await company.CreateWarehouseAsync();
        var product = await company.CreateProductAsync(vatRate: "18");
        await PostedAsync(company, warehouse, product, "5", "10", date: null);
        var first = await IssueAsync(company, warehouse, product);

        await PostedAsync(company, warehouse, product, "5", "20", Today.AddDays(-10));
        var second = await IssueAsync(company, warehouse, product);

        // An issue's movement carries its cost with the sign of its quantity.
        Assert.Equal(-10m, first);
        Assert.Equal(-15.56m, second);
        var costs = (await company.Client.GetFromJsonAsync<JsonElement>("/api/inventory/movements", Ct))
            .GetProperty("items").EnumerateArray()
            .Where(movement => movement.GetProperty("kind").GetString() == "issue")
            .Select(movement => SalesHarness.Amount(movement.GetProperty("totalCost").GetProperty("amount")))
            .Order();
        Assert.Equal([-15.56m, -10m], costs);
    }

    [Theory]
    [InlineData("5")] // the count matches the stock and posts no movement
    [InlineData("7")] // the count finds more and posts one
    public async Task A_receipt_dated_on_or_before_a_posted_count_is_refused(string counted)
    {
        await using var company = await CompanyAsync();
        var warehouse = await company.CreateWarehouseAsync();
        var other = await company.CreateWarehouseAsync("OTHER");
        var product = await company.CreateProductAsync(vatRate: "18");
        var uncounted = await company.CreateProductAsync("P-2", vatRate: "18");
        await PostedAsync(company, warehouse, product, "5", "10", date: null);
        await CountAsync(company, warehouse, product, counted);

        await RefusedAsync(company, warehouse, product, Today.AddDays(-1), HttpStatusCode.Conflict, "inventory.counted_since");
        var refusal = await (await ReceiptAsync(company, warehouse, product, "1", "10", Today.AddDays(-1)))
            .Content.ReadFromJsonAsync<JsonElement>(Ct);
        Assert.Equal("P-1", refusal.GetProperty("productCode").GetString());
        Assert.False(string.IsNullOrEmpty(refusal.GetProperty("productName").GetString()));
        Assert.Equal(Text(Today), refusal.GetProperty("countedOn").GetString());

        // Today stays open on the day of a count; the count speaks only for its own product and warehouse.
        await PostedAsync(company, warehouse, product, "1", "10", Today);
        await PostedAsync(company, warehouse, uncounted, "1", "10", Today.AddDays(-1));
        await PostedAsync(company, other, product, "1", "10", Today.AddDays(-1));

        // Another company has its own counts.
        await using var neighbour = await CompanyAsync();
        var theirs = await neighbour.CreateWarehouseAsync();
        var theirProduct = await neighbour.CreateProductAsync(vatRate: "18");
        await PostedAsync(neighbour, theirs, theirProduct, "1", "10", Today.AddDays(-1));
    }

    [Fact]
    public async Task A_covered_receipt_names_every_counted_line()
    {
        await using var company = await CompanyAsync();
        var warehouse = await company.CreateWarehouseAsync();
        var first = await company.CreateProductAsync(vatRate: "18");
        var uncounted = await company.CreateProductAsync("P-2", vatRate: "18");
        var last = await company.CreateProductAsync("P-3", vatRate: "18");
        await PostedAsync(company, warehouse, first, "5", "10", date: null);
        await PostedAsync(company, warehouse, last, "5", "10", date: null);
        await CountAsync(company, warehouse, first, "5");
        await CountAsync(company, warehouse, last, "5");

        var response = await company.PostJsonAsync("/api/inventory/receipts", new
        {
            warehouseId = warehouse,
            documentDate = Text(Today.AddDays(-1)),
            lines = new[] { first, uncounted, last }.Select(product => new { productId = product, quantity = "1", unitCost = "10" }),
        });

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var refusal = await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
        Assert.Equal("inventory.counted_since", refusal.GetProperty("code").GetString());
        Assert.Equal(
            ["/lines/0/productId", "/lines/2/productId"],
            refusal.GetProperty("errors").EnumerateObject().Select(field => field.Name));
        Assert.Equal(
            [(0, "P-1", Text(Today)), (2, "P-3", Text(Today))],
            refusal.GetProperty("covered").EnumerateArray().Select(line => (
                line.GetProperty("line").GetInt32(),
                line.GetProperty("productCode").GetString()!,
                line.GetProperty("countedOn").GetString()!)));
    }

    [Fact]
    public async Task Two_days_after_a_count_its_day_is_refused_and_the_day_after_is_accepted()
    {
        await using var company = await CompanyAsync();
        var warehouse = await company.CreateWarehouseAsync();
        var product = await company.CreateProductAsync(vatRate: "18");
        await PostedAsync(company, warehouse, product, "5", "10", date: null);
        await CountAsync(company, warehouse, product, "5");
        _harness.Clock.Advance(TimeSpan.FromDays(2));
        await company.SignInAgainAsync();

        await RefusedAsync(company, warehouse, product, Today, HttpStatusCode.Conflict, "inventory.counted_since");
        await PostedAsync(company, warehouse, product, "1", "10", Today.AddDays(1));
        Assert.Equal(6m, await company.StockAsync(warehouse, product));
    }

    private async Task<SalesHarness> CompanyAsync(string country = "AZ", string currency = "AZN")
    {
        var company = SalesHarness.OnHost(_harness, "receipt-date", country, currency);
        await company.InitializeAsync();
        return company;
    }

    private static string Text(DateOnly date) => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static Task<HttpResponseMessage> ReceiptAsync(
        SalesHarness company, Guid warehouse, Guid product, string quantity, string unitCost, DateOnly? date) =>
        company.PostJsonAsync(
            "/api/inventory/receipts",
            new
            {
                warehouseId = warehouse,
                documentDate = date is { } chosen ? Text(chosen) : null,
                lines = new[] { new { productId = product, quantity, unitCost } },
            });

    private static async Task<JsonElement> PostedAsync(
        SalesHarness company, Guid warehouse, Guid product, string quantity, string unitCost, DateOnly? date)
    {
        var response = await ReceiptAsync(company, warehouse, product, quantity, unitCost, date);
        Assert.True(response.StatusCode == HttpStatusCode.Created, await response.Content.ReadAsStringAsync(Ct));
        return await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
    }

    private static async Task RefusedAsync(
        SalesHarness company, Guid warehouse, Guid product, DateOnly date, HttpStatusCode status, string code)
    {
        var response = await ReceiptAsync(company, warehouse, product, "1", "10", date);
        Assert.Equal(code, await SalesHarness.CodeOf(response));
        Assert.Equal(status, response.StatusCode);
    }

    private static async Task<decimal> IssueAsync(SalesHarness company, Guid warehouse, Guid product)
    {
        var response = await company.PostJsonAsync(
            "/api/inventory/issues",
            new { warehouseId = warehouse, lines = new[] { new { productId = product, quantity = "1" } } });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var movement = (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("movements")[0];
        return SalesHarness.Amount(movement.GetProperty("totalCost").GetProperty("amount"));
    }

    private static async Task CountAsync(SalesHarness company, Guid warehouse, Guid product, string counted)
    {
        var created = await company.PostJsonAsync(
            "/api/inventory/counts",
            new { warehouseId = warehouse, lines = new[] { new { productId = product, countedQuantity = counted } } });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var id = (await created.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();
        var posted = await company.PostJsonAsync($"/api/inventory/counts/{id}/post", new { });
        Assert.Equal(HttpStatusCode.OK, posted.StatusCode);
    }

    private static async Task<(decimal Quantity, decimal Value)> StockAsOfAsync(SalesHarness company, DateOnly date)
    {
        var report = await company.Client.GetFromJsonAsync<JsonElement>($"/api/reporting/stock?asOf={Text(date)}", Ct);
        var rows = report.GetProperty("rows").EnumerateArray().ToList();
        return (
            rows.Sum(row => SalesHarness.Amount(row.GetProperty("quantity"))),
            rows.Sum(row => SalesHarness.Amount(row.GetProperty("value"))));
    }

    private Task<NpgsqlConnection> OwnerAsync() => TestDatabase.OpenOwnerConnectionAsync(_harness.OwnerConnectionString, Ct);
}
