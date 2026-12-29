using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ErpCore.IntegrationTests.Auth;
using Npgsql;
using static ErpCore.IntegrationTests.Auth.LocationScopeSetup;

namespace ErpCore.IntegrationTests.Sales;

/// <summary>
/// An order and a sale of a product kept by series (plan 58, part B, PR C4): a line names its series, stock and reservations are
/// counted per series, and the document prints it. These tests tick the product and switch the company on in the database;
/// the routes for that are tested in <c>CharacteristicSwitchTests</c>.
/// </summary>
public sealed class SeriesSaleTests(PostgresFixture postgres, SharedHost host)
    : IAsyncLifetime, IClassFixture<SharedHost>, IClassFixture<PostgresFixture>
{
    private const string Invoices = "/api/sales/invoices";

    private const string Orders = "/api/sales/orders";

    private const string Stocked = "/api/inventory/stock/characteristics";

    private SalesHarness _company = null!;

    private Guid _warehouse;

    private Guid _customer;

    private Guid _product;

    private Guid _silver;

    private Guid _black;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private Guid Tenant => _company.Tenant.Value;

    public async ValueTask InitializeAsync()
    {
        _company = SalesHarness.OnHost(await host.EnsureStartedAsync(postgres), "sale-series");
        await _company.InitializeAsync();
        _warehouse = await _company.CreateWarehouseAsync();
        _customer = await _company.CreateCustomerAsync();
        _product = await _company.CreateProductAsync();
        await OwnerExecuteAsync(
            "INSERT INTO inventory.settings (id, tenant_id, allow_negative_stock, use_characteristics) "
            + $"VALUES ('{Guid.CreateVersion7()}', '{Tenant}', false, true) ON CONFLICT (tenant_id) DO UPDATE SET use_characteristics = true");
        await TickAsync(_product);
        _silver = await ValueAsync(_product, "Ag");
        _black = await ValueAsync(_product, "Qara");
        await ReceiveValueAsync(_silver, "5");
        await ReceiveValueAsync(_black, "5");
    }

    public async ValueTask DisposeAsync() => await _company.DisposeAsync();

    [Fact]
    public async Task Two_series_of_one_product_are_sold_apart_and_keep_the_name_they_had_at_posting()
    {
        var draft = await DraftAsync(Line("3", _silver), Line("2", _black));
        var invoice = draft.GetProperty("id").GetGuid();
        Assert.Equal(["Ag|3", "Qara|2"], SeriesOf(draft));
        var preview = await _company.Client.GetAsync($"{Invoices}/{invoice}/pdf-preview", Ct);
        Assert.Equal(HttpStatusCode.OK, preview.StatusCode);
        var printed = Text(await preview.Content.ReadAsByteArrayAsync(Ct));
        Assert.Contains("Seria:Ag", printed);
        Assert.Contains("Seria:Qara", printed);

        // The draft follows a rename; the posted document does not.
        await RenameAsync(_silver, "Gumus", version: 1);
        var posted = await _company.PostAndReadAsync(invoice);
        await RenameAsync(_silver, "Silver", version: 2);

        Assert.Equal(["Gumus|3", "Qara|2"], SeriesOf(posted));
        Assert.Equal(["Gumus|3", "Qara|2"], SeriesOf(await ReadAsync($"{Invoices}/{invoice}")));
        var pdf = await _company.Client.GetByteArrayAsync($"{Invoices}/{invoice}/pdf", Ct);
        Assert.Contains("Seria:Gumus", Text(pdf));
        Assert.Equal(
            ["Qara|-2", "Silver|-3"],
            await OwnerRowsAsync(
                $"""
                SELECT value.value || '|' || trim_scale(movement.quantity)::text
                  FROM inventory.stock_movements AS movement
                  JOIN catalog.product_characteristics AS value ON value.id = movement.characteristic_id
                 WHERE movement.tenant_id = '{Tenant}' AND movement.kind = 'issue'
                 ORDER BY value.value COLLATE "C"
                """));
        Assert.Equal(5m, await _company.StockAsync(_warehouse, _product));
    }

    [Fact]
    public async Task The_stock_check_asks_for_a_missing_series_as_posting_does()
    {
        // A draft saved before the product was kept by series, whose goods are all held by one now.
        var product = await _company.CreateProductAsync("P-2");
        var line = new { productId = product, quantity = "1", unitPrice = "10", discountPercent = "0" };
        var draft = (await DraftAsync(line)).GetProperty("id").GetGuid();
        await TickAsync(product);
        await ReceiveValueAsync(await ValueAsync(product, "Ag"), "5", product: product);

        var stored = await RefusedAsync(
            await _company.PostJsonAsync($"{Invoices}/{draft}/stock-check", new { }),
            "inventory.characteristic_required",
            HttpStatusCode.BadRequest);
        await RefusedAsync(
            await _company.PostJsonAsync($"{Invoices}/stock-check", Invoice(line)),
            "inventory.characteristic_required",
            HttpStatusCode.BadRequest);
        var posting = await RefusedAsync(
            await _company.PostAsync(draft), "inventory.characteristic_required", HttpStatusCode.BadRequest);

        Assert.Equal(posting.GetProperty("errors").GetRawText(), stored.GetProperty("errors").GetRawText());
    }

    [Fact]
    public async Task A_credit_note_names_the_series_as_its_invoice_printed_it()
    {
        var invoice = (await DraftAsync(Line("3", _silver))).GetProperty("id").GetGuid();
        var line = Assert.Single((await _company.PostAndReadAsync(invoice)).GetProperty("lines").EnumerateArray()).GetProperty("id").GetGuid();
        await RenameAsync(_silver, "Gumus", version: 1);

        var note = await JsonAsync(
            await _company.PostJsonAsync(
                $"{Invoices}/{invoice}/credit-notes",
                new { kind = "price", lines = new[] { new { invoiceLineId = line, newUnitPrice = "8" } } }),
            HttpStatusCode.Created);
        var noteId = note.GetProperty("id").GetGuid();
        var posted = await _company.PostAndReadAsync(noteId);

        Assert.Equal(["Ag|3"], SeriesOf(note));
        Assert.Equal(["Ag|3"], SeriesOf(posted));
        Assert.Contains("Seria:Ag", Text(await _company.Client.GetByteArrayAsync($"{Invoices}/{noteId}/pdf", Ct)));
    }

    [Fact]
    public async Task A_return_puts_its_series_back_even_when_that_series_is_deactivated()
    {
        var (invoice, line) = await SoldAsync(Line("5", _silver));
        await JsonAsync(
            await _company.PutJsonAsync(
                $"/api/catalog/products/{_product}/characteristics/{_silver}", new { value = "Gumus", isActive = false, version = 1 }),
            HttpStatusCode.OK);

        await RefusedAsync(
            await _company.PostJsonAsync(
                $"{Invoices}/{invoice}/credit-notes",
                new { lines = new[] { new { invoiceLineId = line, quantity = "2", characteristicId = _black } } }),
            "sales.lines_invalid",
            HttpStatusCode.BadRequest);
        var note = await ReturnAsync(invoice, line, "2");

        // The note keeps the name its invoice printed; the stock is the value, whatever it is called now.
        Assert.Equal(["Ag|2"], SeriesOf(note));
        Assert.Equal(["Gumus|2"], await ReturnedAsync());
        Assert.Equal(
            ["Gumus|2", "Qara|5"],
            (await StockedAsync(_company.Client, $"{Stocked}?productId={_product}", _warehouse))
                .Select(row => row[(row.IndexOf('|') + 1)..]));
    }

    [Fact]
    public async Task A_sale_made_before_the_product_was_kept_by_series_returns_with_none()
    {
        var product = await _company.CreateProductAsync("P-2");
        await _company.ReceiveAsync(_warehouse, product, 5m, 4m);
        var (invoice, line) = await SoldAsync(new { productId = product, quantity = "3", unitPrice = "10", discountPercent = "0" });
        await TickAsync(product);

        await ReturnAsync(invoice, line, "1");

        Assert.Equal(["-|1"], await ReturnedAsync());
        Assert.Equal(3m, await _company.StockAsync(_warehouse, product));
    }

    [Theory]
    [InlineData("UPDATE inventory.settings SET use_characteristics = false WHERE tenant_id = '{0}'")]
    [InlineData("UPDATE catalog.products SET has_characteristics = false WHERE tenant_id = '{0}'")]
    public async Task A_return_comes_back_with_no_series_once_the_company_keeps_none(string since)
    {
        var (invoice, line) = await SoldAsync(Line("3", _silver));
        await OwnerExecuteAsync(string.Format(CultureInfo.InvariantCulture, since, Tenant));

        var note = await ReturnAsync(invoice, line, "1");

        // The note still says what was sold.
        Assert.Equal(["Ag|1"], SeriesOf(note));
        Assert.Equal(["-|1"], await ReturnedAsync());
    }

    [Fact]
    public async Task An_order_and_a_draft_name_the_series_of_a_product_kept_by_them_and_none_of_another()
    {
        var plain = await _company.CreateProductAsync("P-2");
        var other = await _company.CreateProductAsync("P-3");
        await TickAsync(other);
        var others = await ValueAsync(other, "Ag");

        var missing = new { productId = _product, quantity = "1", unitPrice = "10", discountPercent = "0" };
        var refused = await RefusedAsync(
            await _company.PostJsonAsync(Invoices, Invoice(missing)), "inventory.characteristic_required", HttpStatusCode.BadRequest);
        Assert.True(refused.GetProperty("errors").TryGetProperty("/lines/0/characteristicId", out _), refused.GetRawText());
        await RefusedAsync(
            await _company.PostJsonAsync(Orders, Order(missing)), "inventory.characteristic_required", HttpStatusCode.BadRequest);
        await RefusedAsync(
            await _company.PostJsonAsync(Invoices, Invoice(Line("1", _silver, plain))),
            "inventory.characteristic_not_tracked",
            HttpStatusCode.BadRequest);
        await RefusedAsync(
            await _company.PostJsonAsync(Orders, Order(Line("1", others))),
            "inventory.characteristic_not_found",
            HttpStatusCode.NotFound);

        // A preview only prices: it is asked while a series is still to be picked.
        Assert.Equal(HttpStatusCode.OK, (await _company.PostJsonAsync($"{Invoices}/preview", Invoice(missing))).StatusCode);

        await OwnerExecuteAsync($"UPDATE inventory.settings SET use_characteristics = false WHERE tenant_id = '{Tenant}'");
        await RefusedAsync(await _company.PostJsonAsync(Invoices, Invoice(Line("1", _silver))), "inventory.characteristics_off");
        Assert.Equal(HttpStatusCode.Created, (await _company.PostJsonAsync(Invoices, Invoice(missing))).StatusCode);
    }

    [Fact]
    public async Task Stock_on_hand_and_reservations_are_counted_per_series()
    {
        var created = await _company.PostJsonAsync(Orders, Order(Line("4", _silver)));
        var order = await JsonAsync(created, HttpStatusCode.Created);
        var orderId = order.GetProperty("id").GetGuid();
        var orderLine = Assert.Single(order.GetProperty("lines").EnumerateArray());
        Assert.Equal("Ag", orderLine.GetProperty("characteristic").GetString());
        var draft = (await DraftAsync(Line("3", _silver), Line("3", _black))).GetProperty("id").GetGuid();

        Assert.Equal(["Ag|3|5|4|1|True", "Qara|3|5|0|5|False"], await AvailabilityAsync(draft));

        // One of the four is handed over as the other series: the order holds three of its own, the sale one of the other.
        var sold = await _company.PostJsonAsync(
            $"{Orders}/{orderId}/invoice",
            new
            {
                issueDate = _company.Today,
                lines = new[] { new { orderLineId = orderLine.GetProperty("id").GetGuid(), quantity = "1", characteristicId = _black } },
            });
        var fromOrder = await JsonAsync(sold, HttpStatusCode.Created);

        Assert.Equal(["Qara|1"], SeriesOf(fromOrder));
        Assert.Equal(["Ag|3|5|3|2|True", "Qara|3|5|1|4|False"], await AvailabilityAsync(draft));
        Assert.Equal(["Qara|1|5|0|5|False"], await AvailabilityAsync(fromOrder.GetProperty("id").GetGuid()));
        var left = Assert.Single((await ReadAsync($"{Orders}/{orderId}")).GetProperty("lines").EnumerateArray());
        Assert.Equal(3m, SalesHarness.Amount(left.GetProperty("openQuantity")));
    }

    [Fact]
    public async Task The_stock_per_series_is_shown_within_the_members_warehouses()
    {
        var branch = await _company.CreateWarehouseAsync("BRANCH");
        await ReceiveValueAsync(_silver, "2", branch);
        var all = $"{Stocked}?productId={_product}";

        Assert.Equal(["BRANCH|Ag|2", "MAIN|Ag|5", "MAIN|Qara|5"], await StockedAsync(_company.Client, all, branch));
        Assert.Equal(["MAIN|Ag|5", "MAIN|Qara|5"], await StockedAsync(_company.Client, $"{all}&warehouseId={_warehouse}", branch));

        var member = await MemberAsync(_company.Handler, _company.Client, "Warehouse");
        await RestrictAsync(_company.Handler, member.Email, branch);

        Assert.Equal(["BRANCH|Ag|2"], await StockedAsync(member.Browser, all, branch));
        Assert.Equal(["BRANCH|Ag|2"], await StockedAsync(member.Browser, $"{all}&warehouseId={branch}", branch));
        var outside = await member.Browser.GetAsync($"{all}&warehouseId={_warehouse}", Ct);
        Assert.Equal(HttpStatusCode.Forbidden, outside.StatusCode);
        Assert.Equal("access.out_of_scope", await SalesHarness.CodeOf(outside));
    }

    private async Task<(Guid Invoice, Guid Line)> SoldAsync(object line)
    {
        var invoice = (await DraftAsync(line)).GetProperty("id").GetGuid();
        var posted = await _company.PostAndReadAsync(invoice);
        return (invoice, Assert.Single(posted.GetProperty("lines").EnumerateArray()).GetProperty("id").GetGuid());
    }

    private async Task<JsonElement> ReturnAsync(Guid invoice, Guid line, string quantity)
    {
        var draft = await JsonAsync(
            await _company.PostJsonAsync(
                $"{Invoices}/{invoice}/credit-notes", new { lines = new[] { new { invoiceLineId = line, quantity } } }),
            HttpStatusCode.Created);
        return await _company.PostAndReadAsync(draft.GetProperty("id").GetGuid());
    }

    private Task<List<string>> ReturnedAsync() =>
        OwnerRowsAsync(
            $"""
            SELECT coalesce(value.value, '-') || '|' || trim_scale(movement.quantity)::text
              FROM inventory.stock_movements AS movement
              LEFT JOIN catalog.product_characteristics AS value ON value.id = movement.characteristic_id
             WHERE movement.tenant_id = '{Tenant}' AND movement.source_key LIKE 'sales:credit:%'
            """);

    private static object Line(string quantity, Guid series, Guid productId) =>
        new { productId, quantity, unitPrice = "10", discountPercent = "0", characteristicId = series };

    private object Line(string quantity, Guid series) => Line(quantity, series, _product);

    private object Invoice(params object[] lines) =>
        new { customerId = _customer, issueDate = _company.Today, warehouseId = _warehouse, lines };

    private object Order(params object[] lines) =>
        new { customerId = _customer, orderDate = _company.Today, warehouseId = _warehouse, lines };

    private async Task<JsonElement> DraftAsync(params object[] lines) =>
        await JsonAsync(await _company.PostJsonAsync(Invoices, Invoice(lines)), HttpStatusCode.Created);

    private static string[] SeriesOf(JsonElement invoice) =>
    [
        .. invoice.GetProperty("lines").EnumerateArray()
            .Select(line => $"{line.GetProperty("characteristic").GetString()}|{Number(line, "quantity")}")
            .Order(StringComparer.Ordinal),
    ];

    private async Task<string[]> AvailabilityAsync(Guid invoice) =>
    [
        .. (await ReadAsync($"{Invoices}/{invoice}/availability")).GetProperty("lines").EnumerateArray()
            .Select(line => string.Join(
                '|',
                line.GetProperty("characteristic").GetString(),
                Number(line, "requested"),
                Number(line, "onHand"),
                Number(line, "reservedByOthers"),
                Number(line, "free"),
                line.GetProperty("short").GetBoolean()))
            .Order(StringComparer.Ordinal),
    ];

    private static async Task<string[]> StockedAsync(HttpClient browser, string path, Guid branch)
    {
        var rows = await browser.GetFromJsonAsync<JsonElement>(path, Ct);
        return
        [
            .. rows.EnumerateArray()
                .Select(row => string.Join(
                    '|',
                    row.GetProperty("warehouseId").GetGuid() == branch ? "BRANCH" : "MAIN",
                    row.GetProperty("characteristic").GetString(),
                    Number(row, "quantity")))
                .Order(StringComparer.Ordinal),
        ];
    }

    private static string Number(JsonElement element, string name) =>
        SalesHarness.Amount(element.GetProperty(name)).ToString("0.####", CultureInfo.InvariantCulture);

    private static string Text(byte[] pdf)
    {
        using var document = UglyToad.PdfPig.PdfDocument.Open(pdf);
        return string.Concat(document.GetPages().SelectMany(page => page.Letters).Select(letter => letter.Value)).Replace(" ", "");
    }

    private async Task<JsonElement> ReadAsync(string path) =>
        await JsonAsync(await _company.Client.GetAsync(path, Ct), HttpStatusCode.OK);

    private static async Task<JsonElement> JsonAsync(HttpResponseMessage response, HttpStatusCode status)
    {
        var answer = await response.Content.ReadAsStringAsync(Ct);
        Assert.True(response.StatusCode == status, $"{response.RequestMessage!.RequestUri!.AbsolutePath}: {(int)response.StatusCode} {answer}");
        return JsonDocument.Parse(answer).RootElement.Clone();
    }

    private static async Task<JsonElement> RefusedAsync(
        HttpResponseMessage response,
        string code,
        HttpStatusCode status = HttpStatusCode.Conflict)
    {
        var problem = await JsonAsync(response, status);
        Assert.Equal(code, problem.GetProperty("code").GetString());
        return problem;
    }

    /// <summary>What the product card will set.</summary>
    private Task TickAsync(Guid product) =>
        OwnerExecuteAsync($"UPDATE catalog.products SET has_characteristics = true WHERE id = '{product}'");

    private async Task<Guid> ValueAsync(Guid product, string value)
    {
        var created = await _company.PostJsonAsync($"/api/catalog/products/{product}/characteristics", new { value });
        return (await JsonAsync(created, HttpStatusCode.Created)).GetProperty("id").GetGuid();
    }

    private async Task RenameAsync(Guid value, string name, int version) =>
        await JsonAsync(
            await _company.PutJsonAsync(
                $"/api/catalog/products/{_product}/characteristics/{value}", new { value = name, isActive = true, version }),
            HttpStatusCode.OK);

    private async Task ReceiveValueAsync(Guid value, string quantity, Guid? warehouse = null, Guid? product = null) =>
        await JsonAsync(
            await _company.PostJsonAsync(
                "/api/inventory/receipts",
                new
                {
                    warehouseId = warehouse ?? _warehouse,
                    lines = new[] { new { productId = product ?? _product, quantity, unitCost = "4", characteristicId = value } },
                }),
            HttpStatusCode.Created);

    private async Task<List<string>> OwnerRowsAsync(string sql)
    {
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        return await TestDatabase.StringsAsync(owner, sql, Ct);
    }

    private async Task OwnerExecuteAsync(string sql)
    {
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        await TestDatabase.ExecuteAsync(owner, sql, Ct);
    }
}
