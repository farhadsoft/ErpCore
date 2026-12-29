using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ErpCore.IntegrationTests.Auth;
using ErpCore.IntegrationTests.Sales;
using Npgsql;

namespace ErpCore.IntegrationTests.Inventory;

/// <summary>
/// The company's date on documents, entries, figures and defaults (GH #53), on a clock that stands at 20:30 UTC on 31 December:
/// already 1 January in Baku, still the old year in Warsaw and in UTC.
/// </summary>
public sealed class CompanyDateTests(PostgresFixture postgres) : IAsyncLifetime, IClassFixture<PostgresFixture>
{
    // A New Year still to come: the sign-in cookie expires by this clock, and the test client reads that expiry by the real one.
    private static readonly int Year = DateTime.UtcNow.Year + 1;

    private static readonly string Before = $"{Year}-12-31";

    private static readonly string After = $"{Year + 1}-01-01";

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
    public async Task A_night_receipt_is_dated_numbered_and_booked_on_each_companys_own_day()
    {
        foreach (var (country, currency, vatRate, date) in new[] { ("AZ", "AZN", "18", After), ("PL", "PLN", "23", Before) })
        {
            await using var company = await CompanyAsync(country, currency);
            var warehouse = await company.CreateWarehouseAsync();
            var product = await company.CreateProductAsync(vatRate: vatRate);

            JsonElement posted = default;
            await company.TrackedAsync(async () => posted = await ReceiveAsync(company, warehouse, product));

            Assert.Equal(date, posted.GetProperty("documentDate").GetString());
            Assert.Equal($"MD/{date[..4]}/0001", posted.GetProperty("number").GetString());

            await using var owner = await OwnerAsync();
            Assert.Equal(
                [$"{date}|{date}"],
                await TestDatabase.StringsAsync(
                    owner,
                    $"""
                    SELECT m.movement_date::text || '|' || e.date::text
                      FROM inventory.stock_movements m
                      JOIN ledger.journal_entries e ON e.tenant_id = m.tenant_id AND e.source_event_id = m.id
                     WHERE m.tenant_id = '{company.Tenant.Value}'
                    """,
                    Ct));
        }
    }

    [Fact]
    public async Task In_baku_an_invoice_dated_the_local_today_posts_and_tomorrows_is_refused()
    {
        await using var company = await CompanyAsync("AZ", "AZN");
        var (warehouse, customer, product) = await StockedAsync(company, "18");

        var tomorrow = await company.DraftAsync(customer, warehouse, product, 1m, 20.00m, issueDate: $"{Year + 1}-01-02");
        var refused = await company.PostAsync(tomorrow);
        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        Assert.Equal("sales.issue_date_out_of_order", await SalesHarness.CodeOf(refused));

        var today = await company.DraftAsync(customer, warehouse, product, 1m, 20.00m, issueDate: After);
        Assert.Equal(HttpStatusCode.OK, (await company.PostAsync(today)).StatusCode);
    }

    [Fact]
    public async Task In_warsaw_at_the_same_instant_the_next_year_is_still_tomorrow()
    {
        await using var company = await CompanyAsync("PL", "PLN");
        var (warehouse, customer, product) = await StockedAsync(company, "23");

        var invoice = await company.DraftAsync(customer, warehouse, product, 1m, 20.00m, issueDate: After);

        Assert.Equal("sales.issue_date_out_of_order", await SalesHarness.CodeOf(await company.PostAsync(invoice)));
    }

    [Theory]
    [InlineData("AZ", "AZN", "18", 1)]
    [InlineData("PL", "PLN", "23", 0)]
    public async Task A_payment_is_taken_on_the_companys_today_and_refused_for_its_tomorrow(
        string country, string currency, string vatRate, int daysAfterOldYear)
    {
        await using var company = await CompanyAsync(country, currency);
        var (warehouse, customer, product) = await StockedAsync(company, vatRate);
        var invoice = await company.DraftAsync(customer, warehouse, product, 1m, 20.00m, issueDate: Before);
        await company.PostAndReadAsync(invoice);

        Task<HttpResponseMessage> PayAsync(int day) => company.PostJsonAsync(
            "/api/payments/payments",
            new
            {
                invoiceId = invoice,
                amount = "1.00",
                method = "bank",
                paymentDate = new DateOnly(Year, 12, 31).AddDays(day).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            });

        var refused = await PayAsync(daysAfterOldYear + 1);
        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        Assert.Equal("payments.date_future", await SalesHarness.CodeOf(refused));
        Assert.Equal(HttpStatusCode.Created, (await PayAsync(daysAfterOldYear)).StatusCode);
    }

    [Fact]
    public async Task Stock_as_of_a_date_and_the_movement_filter_use_the_stored_day_and_the_utc_day_for_old_rows()
    {
        await using var company = await CompanyAsync("AZ", "AZN");
        var warehouse = await company.CreateWarehouseAsync();
        var product = await company.CreateProductAsync(vatRate: "18");
        await ReceiveAsync(company, warehouse, product);
        var recorded = Assert.Single(await MovementsAsync(company, string.Empty));

        // A row as an older build wrote it: the same instant, no stored day. The table is append-only, so it is inserted, not edited.
        var old = Guid.CreateVersion7();
        await using (var owner = await OwnerAsync())
        {
            await TestDatabase.ExecuteAsync(
                owner,
                $"""
                INSERT INTO inventory.stock_movements
                    (id, tenant_id, document_id, line_no, kind, warehouse_id, product_id, quantity, unit_cost, total_cost, occurred_at)
                SELECT '{old}', tenant_id, '{Guid.CreateVersion7()}', 1, kind, warehouse_id, product_id, 7, unit_cost, 70, occurred_at
                  FROM inventory.stock_movements WHERE id = '{recorded}'
                """,
                Ct);
        }

        Assert.Equal(7m, await StockAsOfAsync(company, Before));
        Assert.Equal(12m, await StockAsOfAsync(company, After));
        Assert.Equal([old], await MovementsAsync(company, $"?from={Before}&to={Before}"));
        Assert.Equal([recorded], await MovementsAsync(company, $"?from={After}&to={After}"));

        // A later change of zone moves no figure of a past day.
        var changed = await company.PutJsonAsync("/api/identity/company/time-zone", new { timeZone = "UTC" });
        Assert.Equal(HttpStatusCode.NoContent, changed.StatusCode);
        Assert.Equal(7m, await StockAsOfAsync(company, Before));
        Assert.Equal([recorded], await MovementsAsync(company, $"?from={After}&to={After}"));
    }

    [Fact]
    public async Task The_counts_list_filters_on_the_companys_day_of_the_start()
    {
        await using var company = await CompanyAsync("AZ", "AZN");
        var warehouse = await company.CreateWarehouseAsync();
        var product = await company.CreateProductAsync(vatRate: "18");
        var created = await company.PostJsonAsync(
            "/api/inventory/counts",
            new { warehouseId = warehouse, lines = new[] { new { productId = product, countedQuantity = "1" } } });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);

        async Task<int> CountAsync(string query) =>
            (await company.Client.GetFromJsonAsync<JsonElement>($"/api/inventory/counts{query}", Ct)).GetArrayLength();

        Assert.Equal(1, await CountAsync($"?from={After}&to={After}"));
        Assert.Equal(0, await CountAsync($"?to={Before}"));
    }

    [Fact]
    public async Task Report_price_and_export_defaults_are_the_companys_today()
    {
        await using var company = await CompanyAsync("AZ", "AZN");
        var product = await company.CreateProductAsync(vatRate: "18");

        var report = await company.Client.GetFromJsonAsync<JsonElement>("/api/reporting/stock", Ct);
        Assert.Equal(After, report.GetProperty("asOf").GetString());

        var list = await company.PostJsonAsync("/api/catalog/price-lists", new { name = "Retail", isDefault = true });
        Assert.Equal(HttpStatusCode.Created, list.StatusCode);
        var id = (await list.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();
        var item = await company.PutJsonAsync($"/api/catalog/price-lists/{id}/items", new { productId = product, unitPrice = "10.00" });
        Assert.Equal(HttpStatusCode.OK, item.StatusCode);
        Assert.Equal(After, (await item.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("validFrom").GetString());

        var export = await company.Client.GetAsync("/api/catalog/vat-rates/export", Ct);
        Assert.Equal(HttpStatusCode.OK, export.StatusCode);
        Assert.Contains($"vat-rates-{After}", export.Content.Headers.ContentDisposition!.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task After_a_move_west_the_series_waits_for_the_day_of_its_latest_invoice()
    {
        // Away from New Year: the order rule is per year's series, so 31 December would go into another series.
        var earlier = $"{Year + 1}-01-30";
        var latest = $"{Year + 1}-01-31";
        _harness.Clock.Advance(TimeSpan.FromDays(30));
        await using var company = await CompanyAsync("AZ", "AZN");
        var (warehouse, customer, product) = await StockedAsync(company, "18");
        await company.PostAndReadAsync(await company.DraftAsync(customer, warehouse, product, 1m, 20.00m, issueDate: latest));
        var changed = await company.PutJsonAsync("/api/identity/company/time-zone", new { timeZone = "UTC" });
        Assert.Equal(HttpStatusCode.NoContent, changed.StatusCode);

        foreach (var (date, code) in new[] { (earlier, "sales.issue_date_before_last"), (latest, "sales.issue_date_out_of_order") })
        {
            var invoice = await company.DraftAsync(customer, warehouse, product, 1m, 20.00m, issueDate: date);
            Assert.Equal(code, await SalesHarness.CodeOf(await company.PostAsync(invoice)));
        }

        _harness.Clock.Advance(TimeSpan.FromHours(4));
        var next = await company.DraftAsync(customer, warehouse, product, 1m, 20.00m, issueDate: latest);
        Assert.Equal(HttpStatusCode.OK, (await company.PostAsync(next)).StatusCode);
    }

    private async Task<SalesHarness> CompanyAsync(string country, string currency)
    {
        var company = SalesHarness.OnHost(_harness, "company-date", country, currency);
        await company.InitializeAsync();
        return company;
    }

    private static async Task<(Guid Warehouse, Guid Customer, Guid Product)> StockedAsync(SalesHarness company, string vatRate)
    {
        var warehouse = await company.CreateWarehouseAsync();
        var customer = await company.CreateCustomerAsync();
        var product = await company.CreateProductAsync(vatRate: vatRate);
        // Received before the sales of the old year's last day: an invoice's goods leave on its date (GH #889).
        await ReceiveAsync(company, warehouse, product, "2026-01-01");
        return (warehouse, customer, product);
    }

    private static async Task<JsonElement> ReceiveAsync(SalesHarness company, Guid warehouse, Guid product, string? date = null)
    {
        var response = await company.PostJsonAsync(
            "/api/inventory/receipts",
            new { warehouseId = warehouse, documentDate = date, lines = new[] { new { productId = product, quantity = "5", unitCost = "10" } } });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
    }

    private static async Task<IReadOnlyList<Guid>> MovementsAsync(SalesHarness company, string query)
    {
        var movements = await company.Client.GetFromJsonAsync<JsonElement>($"/api/inventory/movements{query}", Ct);
        return [.. movements.GetProperty("items").EnumerateArray().Select(movement => movement.GetProperty("id").GetGuid())];
    }

    private static async Task<decimal> StockAsOfAsync(SalesHarness company, string date)
    {
        var report = await company.Client.GetFromJsonAsync<JsonElement>($"/api/reporting/stock?asOf={date}", Ct);
        return report.GetProperty("rows").EnumerateArray()
            .Sum(row => decimal.Parse(row.GetProperty("quantity").GetString()!, CultureInfo.InvariantCulture));
    }

    private Task<NpgsqlConnection> OwnerAsync() => TestDatabase.OpenOwnerConnectionAsync(_harness.OwnerConnectionString, Ct);
}
