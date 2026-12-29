using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace ErpCore.IntegrationTests.Sales;

/// <summary>
/// The goods of a back-dated invoice leave on the invoice's date, and those of its return come back on the credit note's date
/// (GH #889, decision 190). An earlier date is refused when some day from it to today would hold fewer than none, or when the goods
/// were counted or opened since.
/// </summary>
public sealed class BackDatedStockTests(PostgresFixture postgres) : IAsyncLifetime, IClassFixture<PostgresFixture>
{
    private SalesHarness _sales = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _sales = new SalesHarness(postgres, "sales-back-dated");
        await _sales.InitializeAsync();
    }

    public async ValueTask DisposeAsync() => await _sales.DisposeAsync();

    [Fact]
    public async Task Stock_of_every_day_follows_the_invoice_date_and_then_the_date_of_its_return()
    {
        var warehouse = await _sales.CreateWarehouseAsync();
        var customer = await _sales.CreateCustomerAsync();
        var product = await _sales.CreateProductAsync();
        await ReceivedAsync(warehouse, product, "10", -10);
        var invoice = await _sales.DraftAsync(customer, warehouse, product, 3m, 20.00m, issueDate: _sales.TodayPlus(-5));
        var posted = await _sales.PostAndReadAsync(invoice);

        // A posted invoice is undone by a return: its goods come back on the credit note's date, the sale stays where it was.
        var note = await ReturnDraftAsync(invoice, posted.GetProperty("lines")[0].GetProperty("id").GetGuid(), "1", -2);
        await _sales.PostAndReadAsync(note);

        for (var day = -11; day <= 0; day++)
        {
            var expected = day < -10 ? 0m : day < -5 ? 10m : day < -2 ? 7m : 8m;
            var (quantity, value) = await StockAsOfAsync(_sales, day);
            Assert.True(expected == quantity, $"day {day}: {quantity} in stock, {expected} expected");
            Assert.Equal(expected * 10m, value);
        }

        Assert.Equal(8m, await _sales.StockAsync(warehouse, product));
        Assert.Equal([_sales.TodayPlus(-5)], await MovementDatesAsync(_sales, "sales.invoice", invoice));
        Assert.Equal([_sales.TodayPlus(-2)], await MovementDatesAsync(_sales, "sales.credit_note", note));
    }

    [Fact]
    public async Task Enough_in_stock_today_does_not_help_when_a_day_since_the_invoice_date_had_too_little()
    {
        var warehouse = await _sales.CreateWarehouseAsync();
        var customer = await _sales.CreateCustomerAsync();
        var product = await _sales.CreateProductAsync();
        await ReceivedAsync(warehouse, product, "5", -10);
        await _sales.PostAndReadAsync(await _sales.DraftAsync(customer, warehouse, product, 5m, 20.00m, issueDate: _sales.TodayPlus(-6)));
        await ReceivedAsync(warehouse, product, "5", -2);
        var invoice = await _sales.DraftAsync(customer, warehouse, product, 1m, 20.00m, issueDate: _sales.TodayPlus(-5));

        var refusal = await RefusedAsync(_sales, invoice, "inventory.short_on_date");

        Assert.Equal("P-1", refusal.GetProperty("productCode").GetString());
        Assert.Equal("Widget", refusal.GetProperty("productName").GetString());
        Assert.Equal("0", refusal.GetProperty("available").GetString());
        Assert.Equal("1", refusal.GetProperty("requested").GetString());
        Assert.Equal("1", refusal.GetProperty("missing").GetString());
        Assert.Equal(_sales.TodayPlus(-5), refusal.GetProperty("onDate").GetString());
        Assert.Equal(_sales.TodayPlus(-2), refusal.GetProperty("enoughFrom").GetString());
        Assert.Equal(_sales.TodayPlus(-5), refusal.GetProperty("issueDate").GetString());
        Assert.False(refusal.GetProperty("creditNote").GetBoolean());
        Assert.True(refusal.GetProperty("receiptByDate").GetBoolean());
        Assert.Equal(["/lines/0/quantity"], Pointers(refusal));
        Assert.Equal(5m, await _sales.StockAsync(warehouse, product));
        Assert.Empty(await MovementDatesAsync(_sales, "sales.invoice", invoice));

        // From the day the refusal names, the same sale is accepted.
        var later = await _sales.DraftAsync(customer, warehouse, product, 1m, 20.00m, issueDate: _sales.TodayPlus(-2));
        await _sales.PostAndReadAsync(later);
        Assert.Equal(4m, await _sales.StockAsync(warehouse, product));
    }

    [Fact]
    public async Task Every_short_line_is_named_with_what_is_missing_and_the_date_that_would_do()
    {
        var warehouse = await _sales.CreateWarehouseAsync();
        var shop = await _sales.CreateWarehouseAsync("SHOP");
        var customer = await _sales.CreateCustomerAsync();
        var service = await _sales.CreateProductAsync("S-1", kind: "service");
        var moved = await _sales.CreateProductAsync();
        var late = await _sales.CreateProductAsync("P-2");
        await ReceivedAsync(warehouse, moved, "10", -10);
        await ReceivedAsync(warehouse, late, "3", -3);

        // Six of the ten left today, so a sale dated before today may take only the four that remain.
        var transfer = await _sales.PostJsonAsync(
            "/api/inventory/transfers",
            new { warehouseId = warehouse, targetWarehouseId = shop, lines = new[] { new { productId = moved, quantity = "6" } } });
        Assert.Equal(HttpStatusCode.Created, transfer.StatusCode);
        var invoice = await DraftLinesAsync(_sales, customer, warehouse, -5, (service, "1"), (moved, "3"), (late, "1"), (moved, "2"));

        var refusal = await RefusedAsync(_sales, invoice, "inventory.short_on_date");

        Assert.Equal(["/lines/2/quantity", "/lines/3/quantity"], Pointers(refusal));
        Assert.Equal(
            [
                (2, "P-2", "0", "1", "1", _sales.TodayPlus(-5), _sales.TodayPlus(-3)),
                (3, "P-1", "1", "2", "1", _sales.Today, null),
            ],
            refusal.GetProperty("dateFaults").EnumerateArray().Select(fault => (
                fault.GetProperty("line").GetInt32(),
                fault.GetProperty("productCode").GetString()!,
                fault.GetProperty("available").GetString()!,
                fault.GetProperty("requested").GetString()!,
                fault.GetProperty("missing").GetString()!,
                fault.GetProperty("onDate").GetString()!,
                fault.GetProperty("enoughFrom").GetString())));
    }

    [Fact]
    public async Task A_sale_and_a_return_dated_before_a_count_are_refused_and_todays_are_accepted()
    {
        var warehouse = await _sales.CreateWarehouseAsync();
        var customer = await _sales.CreateCustomerAsync();
        var product = await _sales.CreateProductAsync();
        await ReceivedAsync(warehouse, product, "10", -10);
        var sold = await _sales.DraftAsync(customer, warehouse, product, 2m, 20.00m, issueDate: _sales.TodayPlus(-6));
        var line = (await _sales.PostAndReadAsync(sold)).GetProperty("lines")[0].GetProperty("id").GetGuid();
        await CountedAsync(warehouse, product, "8");
        var invoice = await _sales.DraftAsync(customer, warehouse, product, 1m, 20.00m, issueDate: _sales.TodayPlus(-4));

        var refusal = await RefusedAsync(_sales, invoice, "inventory.sold_before_count");

        Assert.Equal("P-1", refusal.GetProperty("productCode").GetString());
        Assert.Equal(_sales.Today, refusal.GetProperty("countedOn").GetString());
        Assert.True(refusal.GetProperty("countedToday").GetBoolean());
        Assert.EndsWith("Date the invoice today.", Message(refusal, "/lines/0/productId"), StringComparison.Ordinal);
        Assert.Equal(["/lines/0/productId"], Pointers(refusal));

        var early = await ReturnDraftAsync(sold, line, "1", -4);
        var refusedReturn = await RefusedAsync(_sales, early, "inventory.sold_before_count");
        Assert.True(refusedReturn.GetProperty("creditNote").GetBoolean());

        await _sales.PostAndReadAsync(await _sales.DraftAsync(customer, warehouse, product, 1m, 20.00m, issueDate: _sales.Today));
        await _sales.PostAndReadAsync(await ReturnDraftAsync(sold, line, "1", 0));
        Assert.Equal(8m, await _sales.StockAsync(warehouse, product));
    }

    [Fact]
    public async Task A_sale_dated_before_the_opening_stock_is_refused_and_the_opening_day_is_accepted()
    {
        await using var company = SalesHarness.OnHost(_sales.Handler, "sales-back-opening", "AZ", "AZN");
        await company.InitializeAsync();
        var warehouse = await company.CreateWarehouseAsync();
        var customer = await company.CreateCustomerAsync();
        var product = await company.CreateProductAsync(vatRate: "18");
        var opening = await company.PostJsonAsync(
            "/api/inventory/opening-stock",
            new { warehouseId = warehouse, asOf = company.TodayPlus(-2), lines = new[] { new { productId = product, quantity = "5", unitCost = "10" } } });
        Assert.True(opening.StatusCode == HttpStatusCode.Created, await opening.Content.ReadAsStringAsync(Ct));
        var invoice = await company.DraftAsync(customer, warehouse, product, 1m, 20.00m, issueDate: company.TodayPlus(-4));

        var refusal = await RefusedAsync(company, invoice, "inventory.sold_before_opening");

        Assert.Equal(company.TodayPlus(-2), refusal.GetProperty("openedOn").GetString());
        Assert.Equal(["/lines/0/productId"], Pointers(refusal));

        var onTheDay = await company.DraftAsync(customer, warehouse, product, 1m, 20.00m, issueDate: company.TodayPlus(-2));
        await company.PostAndReadAsync(onTheDay);
        Assert.Equal(0m, (await StockAsOfAsync(company, -3)).Quantity);
        Assert.Equal(4m, (await StockAsOfAsync(company, -2)).Quantity);
    }

    [Fact]
    public async Task A_company_that_allows_negative_stock_sells_on_an_earlier_date_without_it()
    {
        var saved = await _sales.PutJsonAsync("/api/inventory/settings", new { allowNegativeStock = true });
        Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
        var warehouse = await _sales.CreateWarehouseAsync();
        var customer = await _sales.CreateCustomerAsync();
        var product = await _sales.CreateProductAsync();
        var invoice = await _sales.DraftAsync(customer, warehouse, product, 1m, 20.00m, issueDate: _sales.TodayPlus(-3));

        await _sales.PostAndReadAsync(invoice);

        Assert.Equal([_sales.TodayPlus(-3)], await MovementDatesAsync(_sales, "sales.invoice", invoice));
        Assert.Equal(0m, (await StockAsOfAsync(_sales, -4)).Quantity);
        Assert.Equal(-1m, (await StockAsOfAsync(_sales, -3)).Quantity);
    }

    [Fact]
    public async Task A_series_that_arrived_after_the_invoice_date_is_refused_and_no_state_is_named_without_states()
    {
        var warehouse = await _sales.CreateWarehouseAsync();
        var customer = await _sales.CreateCustomerAsync();
        var product = await _sales.CreateProductAsync();
        await OwnerAsync(
            "INSERT INTO inventory.settings (id, tenant_id, allow_negative_stock, use_states, use_characteristics, require_transfer_receipt) "
            + $"VALUES ('{Guid.CreateVersion7()}', '{_sales.Tenant.Value}', false, false, true, false) "
            + "ON CONFLICT (tenant_id) DO UPDATE SET use_characteristics = true");
        await OwnerAsync($"UPDATE catalog.products SET has_characteristics = true WHERE id = '{product}'");
        var early = await SeriesAsync(product, "A");
        var late = await SeriesAsync(product, "B");
        await ReceivedAsync(warehouse, product, "5", -10, early);
        await ReceivedAsync(warehouse, product, "5", -2, late);

        var refusal = await RefusedAsync(
            _sales, await DraftSeriesAsync(customer, warehouse, product, -5, early, late), "inventory.short_on_date");

        Assert.Equal(["/lines/1/quantity"], Pointers(refusal));
        Assert.Equal("B", refusal.GetProperty("characteristic").GetString());
        Assert.Equal("0", refusal.GetProperty("available").GetString());
        Assert.Equal(_sales.TodayPlus(-2), refusal.GetProperty("enoughFrom").GetString());
        Assert.Equal(JsonValueKind.Null, refusal.GetProperty("state").ValueKind);
        Assert.False(refusal.GetProperty("newState").GetBoolean());
        Assert.DoesNotContain("in state", Message(refusal, "/lines/1/quantity"), StringComparison.Ordinal);

        await _sales.PostAndReadAsync(await DraftSeriesAsync(customer, warehouse, product, -5, early));
    }

    [Fact]
    public async Task A_sale_dated_before_the_records_start_is_not_advised_a_receipt_of_that_date()
    {
        var warehouse = await _sales.CreateWarehouseAsync();
        var customer = await _sales.CreateCustomerAsync();
        var product = await _sales.CreateProductAsync();
        await OwnerAsync(
            "INSERT INTO payments.money_starts (id, tenant_id, start_date, set_at, set_by) "
            + $"VALUES (gen_random_uuid(), '{_sales.Tenant.Value}', '{_sales.TodayPlus(-3)}', now(), gen_random_uuid())");
        var invoice = await _sales.DraftAsync(customer, warehouse, product, 1m, 20.00m, issueDate: _sales.TodayPlus(-5));

        var refusal = await RefusedAsync(_sales, invoice, "inventory.short_on_date");

        Assert.False(refusal.GetProperty("receiptByDate").GetBoolean());
        Assert.EndsWith(
            "First enter the goods with a receipt and date the invoice on its date or later, or remove the line.",
            Message(refusal, "/lines/0/quantity"),
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_movement_without_a_stored_date_counts_on_the_utc_day_it_was_recorded()
    {
        var warehouse = await _sales.CreateWarehouseAsync();
        var customer = await _sales.CreateCustomerAsync();
        var product = await _sales.CreateProductAsync();
        await ReceivedAsync(warehouse, product, "1", -2);
        await OwnerAsync(
            "SET LOCAL session_replication_role = replica; "
            + $"UPDATE inventory.stock_movements SET movement_date = NULL, occurred_at = '{_sales.TodayPlus(-2)} 12:00+00' WHERE product_id = '{product}'");

        var refusal = await RefusedAsync(
            _sales, await _sales.DraftAsync(customer, warehouse, product, 1m, 20.00m, issueDate: _sales.TodayPlus(-3)), "inventory.short_on_date");

        Assert.Equal(_sales.TodayPlus(-2), refusal.GetProperty("enoughFrom").GetString());
        await _sales.PostAndReadAsync(await _sales.DraftAsync(customer, warehouse, product, 1m, 20.00m, issueDate: _sales.TodayPlus(-2)));
    }

    private async Task<Guid> SeriesAsync(Guid product, string value)
    {
        var created = await _sales.PostJsonAsync($"/api/catalog/products/{product}/characteristics", new { value });
        Assert.True(created.StatusCode == HttpStatusCode.Created, await created.Content.ReadAsStringAsync(Ct));
        return (await created.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();
    }

    private async Task<Guid> DraftSeriesAsync(Guid customer, Guid warehouse, Guid product, int day, params Guid[] series)
    {
        var created = await _sales.PostJsonAsync("/api/sales/invoices", new
        {
            customerId = customer,
            issueDate = _sales.TodayPlus(day),
            warehouseId = warehouse,
            lines = series.Select(one => new { productId = product, characteristicId = one, quantity = "1", unitPrice = "20", discountPercent = "0" }),
        });
        Assert.True(created.StatusCode == HttpStatusCode.Created, await created.Content.ReadAsStringAsync(Ct));
        return (await created.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();
    }

    private async Task OwnerAsync(string sql)
    {
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        await TestDatabase.ExecuteAsync(owner, sql, Ct);
    }

    private async Task ReceivedAsync(Guid warehouse, Guid product, string quantity, int day, Guid? series = null)
    {
        var response = await _sales.PostJsonAsync(
            "/api/inventory/receipts",
            new
            {
                warehouseId = warehouse,
                documentDate = _sales.TodayPlus(day),
                lines = new[] { new { productId = product, quantity, unitCost = "10", characteristicId = series } },
            });
        Assert.True(response.StatusCode == HttpStatusCode.Created, await response.Content.ReadAsStringAsync(Ct));
    }

    private async Task CountedAsync(Guid warehouse, Guid product, string counted)
    {
        var created = await _sales.PostJsonAsync(
            "/api/inventory/counts",
            new { warehouseId = warehouse, lines = new[] { new { productId = product, countedQuantity = counted } } });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var id = (await created.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();
        var posted = await _sales.PostJsonAsync($"/api/inventory/counts/{id}/post", new { });
        Assert.Equal(HttpStatusCode.OK, posted.StatusCode);
    }

    private async Task<Guid> ReturnDraftAsync(Guid invoice, Guid line, string quantity, int day)
    {
        var created = await _sales.PostJsonAsync(
            $"/api/sales/invoices/{invoice}/credit-notes",
            new { issueDate = _sales.TodayPlus(day), lines = new[] { new { invoiceLineId = line, quantity } } });
        Assert.True(created.StatusCode == HttpStatusCode.Created, await created.Content.ReadAsStringAsync(Ct));
        return (await created.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();
    }

    private static async Task<Guid> DraftLinesAsync(
        SalesHarness company, Guid customer, Guid warehouse, int day, params (Guid Product, string Quantity)[] lines)
    {
        var created = await company.PostJsonAsync("/api/sales/invoices", new
        {
            customerId = customer,
            issueDate = company.TodayPlus(day),
            warehouseId = warehouse,
            lines = lines.Select(line => new { productId = line.Product, quantity = line.Quantity, unitPrice = "20", discountPercent = "0" }),
        });
        Assert.True(created.StatusCode == HttpStatusCode.Created, await created.Content.ReadAsStringAsync(Ct));
        return (await created.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();
    }

    private static async Task<JsonElement> RefusedAsync(SalesHarness company, Guid invoice, string code)
    {
        var response = await company.PostAsync(invoice);
        var body = await response.Content.ReadAsStringAsync(Ct);
        Assert.True(response.StatusCode == HttpStatusCode.Conflict, body);
        var refusal = JsonSerializer.Deserialize<JsonElement>(body);
        Assert.Equal(code, refusal.GetProperty("code").GetString());
        return refusal;
    }

    private static List<string> Pointers(JsonElement refusal) =>
        refusal.GetProperty("errors").EnumerateObject().Select(field => field.Name).ToList();

    private static string Message(JsonElement refusal, string pointer) =>
        refusal.GetProperty("errors").GetProperty(pointer)[0].GetString()!;

    private static async Task<(decimal Quantity, decimal Value)> StockAsOfAsync(SalesHarness company, int day)
    {
        var report = await company.Client.GetFromJsonAsync<JsonElement>($"/api/reporting/stock?asOf={company.TodayPlus(day)}", Ct);
        var rows = report.GetProperty("rows").EnumerateArray().ToList();
        return (
            rows.Sum(row => SalesHarness.Amount(row.GetProperty("quantity"))),
            rows.Sum(row => SalesHarness.Amount(row.GetProperty("value"))));
    }

    internal static async Task<List<string>> MovementDatesAsync(SalesHarness company, string sourceType, Guid sourceId)
    {
        var movements = await company.Client.GetFromJsonAsync<JsonElement>(
            string.Create(CultureInfo.InvariantCulture, $"/api/inventory/movements?sourceType={sourceType}&sourceId={sourceId}"), Ct);
        return movements.GetProperty("items").EnumerateArray()
            .Select(movement => movement.GetProperty("documentDate").GetString()!)
            .ToList();
    }
}
