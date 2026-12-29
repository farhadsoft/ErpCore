using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ErpCore.Infrastructure.Tenancy;
using ErpCore.IntegrationTests.Auth;
using ErpCore.IntegrationTests.Sales;
using ErpCore.Modules.Inventory.Contracts;
using ErpCore.Modules.Inventory.Infrastructure;
using ErpCore.SharedKernel;
using Microsoft.Extensions.DependencyInjection;

namespace ErpCore.IntegrationTests.Inventory;

/// <summary>
/// The stock report starts from the kept balances only while the last comparison found them equal to the movements (ERPCO-729): then it
/// shows what the movements show, on every date and after every kind of posting, and in every other case it adds up the movements.
/// </summary>
public sealed class StockKeptBalancesTests(PostgresFixture postgres, StockKeptBalancesTests.Host host)
    : IAsyncLifetime, IClassFixture<StockKeptBalancesTests.Host>, IClassFixture<PostgresFixture>
{
    private const string Receipts = "/api/inventory/receipts";

    private const string Openings = "/api/inventory/opening-stock";

    private SalesHarness _company = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private StockBalancesStatus Status => _company.Handler.Factory.Services.GetRequiredService<StockBalancesStatus>();

    private StockBalancesCheck Check => _company.Handler.Factory.Services.GetRequiredService<StockBalancesCheck>();

    private DateOnly Today => DateOnly.Parse(_company.Today, CultureInfo.InvariantCulture);

    public async ValueTask InitializeAsync()
    {
        _company = SalesHarness.OnHost(await host.StartedAsync(postgres), "kept", country: "AZ", currency: "AZN", taxId: "1400057421");
        await _company.InitializeAsync();
    }

    public async ValueTask DisposeAsync() => await _company.DisposeAsync();

    [Fact]
    public async Task Every_date_shows_the_same_from_the_balances_as_from_the_movements_after_every_kind_of_posting()
    {
        await using var other = SalesHarness.OnHost(_company.Handler, "kept-other");
        await other.InitializeAsync();
        await other.ReceiveAsync(await other.CreateWarehouseAsync(), await other.CreateProductAsync(), 70m, 7m);

        var main = await _company.CreateWarehouseAsync();
        var second = await _company.CreateWarehouseAsync("SECOND");
        var plain = await ProductAsync();
        var series = await ProductAsync("P-2");
        var opened = await ProductAsync("P-3");
        var undone = await ProductAsync("P-4");
        var old = await ProductAsync("P-5");
        var spoiled = await ProductAsync("P-6");
        var idle = await ProductAsync("P-7");
        var customer = await _company.CreateCustomerAsync();
        var defective = await StateAsync("Defective");
        await SwitchOnAsync();
        await OwnerAsync($"UPDATE catalog.products SET has_characteristics = true WHERE id = '{series}'");
        var ag = await ValueAsync(series, "Ag");
        var cu = await ValueAsync(series, "Cu");

        // Openings, one of them cancelled; receipts dated back, one of them cancelled. The first receipt brings the chart of accounts.
        await _company.TrackedAsync(() => _company.ReceiveAsync(second, plain, 1m, 1m));
        await PostedAsync(Openings, new { warehouseId = main, asOf = Day(-20), lines = new[] { new { productId = opened, quantity = "3", unitCost = "0.3333" } } });
        var opening = await PostedAsync(Openings, new { warehouseId = main, asOf = Day(-18), lines = new[] { new { productId = undone, quantity = "2", unitCost = "4.50" } } });
        await DoneAsync($"{Openings}/{Id(opening, "documentId")}/cancel", new { });
        await PostedAsync(Receipts, new { warehouseId = main, documentDate = Day(-10), lines = new[] { new { productId = plain, quantity = "20", unitCost = "3.33" } } });
        await PostedAsync(Receipts, new
        {
            warehouseId = main,
            documentDate = Day(-7),
            lines = new object[]
            {
                new { productId = series, quantity = "6", unitCost = "10", characteristicId = ag },
                new { productId = series, quantity = "4", unitCost = "10", characteristicId = cu },
            },
        });
        await PostedAsync(Receipts, new { warehouseId = second, documentDate = Day(-12), lines = new[] { new { productId = plain, quantity = "5", unitCost = "4.17" } } });
        var wrong = await PostedAsync(Receipts, new { warehouseId = second, documentDate = Day(-3), lines = new[] { new { productId = undone, quantity = "9", unitCost = "1.11" } } });
        await DoneAsync($"{Receipts}/{Id(wrong, "documentId")}/cancel", new { reason = "Typed twice" });

        // A sale and its return, an issue, a count.
        var invoice = await _company.DraftAsync(customer, main, plain, 3m, 20m, issueDate: Day(-2));
        var line = (await _company.PostAndReadAsync(invoice)).GetProperty("lines")[0].GetProperty("id").GetGuid();
        var credit = await PostedAsync($"/api/sales/invoices/{invoice}/credit-notes", new { issueDate = Day(-1), lines = new[] { new { invoiceLineId = line, quantity = "1" } } });
        await _company.PostAndReadAsync(Id(credit, "id"));
        // The sale's and the return's movements carry their documents' dates, not the day they were posted (GH #889).
        Assert.Equal([Day(-2)], await BackDatedStockTests.MovementDatesAsync(_company, "sales.invoice", invoice));
        Assert.Equal([Day(-1)], await BackDatedStockTests.MovementDatesAsync(_company, "sales.credit_note", Id(credit, "id")));
        await PostedAsync("/api/inventory/issues", new { warehouseId = main, lines = new[] { new { productId = plain, quantity = "2" } } });
        var count = await PostedAsync("/api/inventory/counts", new { warehouseId = second, lines = new[] { new { productId = plain, countedQuantity = "6" } } });
        await DoneAsync($"/api/inventory/counts/{Id(count, "id")}/post", new { });

        // Transfers: taken in, partly sent back, partly still on the way.
        await ChangeStateAsync(main, plain, 4m, defective);
        await SentAsync(main, second, new { productId = series, quantity = "3", characteristicId = ag }, new { lineNo = 1, good = "1", damagedBack = "1" });
        await SentAsync(main, second, new { productId = plain, quantity = "2", stateId = defective }, new { lineNo = 1, good = "2" });

        // Movements from before the date was stored, one of them older than the year the balances reach back; both late in the UTC day.
        await PostedAsync(Receipts, new { warehouseId = main, documentDate = Day(-6), lines = new[] { new { productId = old, quantity = "8", unitCost = "2.50" } } });
        await PostedAsync(Receipts, new { warehouseId = main, documentDate = Day(-5), lines = new[] { new { productId = old, quantity = "1", unitCost = "9" } } });
        // All of it defective, so nothing to sell; and a product that was only counted at nothing.
        await PostedAsync(Receipts, new { warehouseId = main, documentDate = Day(-8), lines = new[] { new { productId = spoiled, quantity = "5", unitCost = "2" } } });
        await ChangeStateAsync(main, spoiled, 5m, defective);
        await BalanceAsync(main, idle, 0m);

        await UndatedAsync(old, Day(-6), Today.AddYears(-1).AddDays(-1));
        await UndatedAsync(old, Day(-5), Today.AddDays(-4));

        // The last day itself is tested with a fixed clock (StockBalancesCheckTests): here midnight could pass between two calls.
        var limit = DateOnly.FromDateTime(DateTime.UtcNow).AddYears(-1);
        List<DateOnly> dates = [.. Enumerable.Range(-22, 24).Select(Today.AddDays), limit.AddDays(2), limit.AddDays(-1), limit.AddDays(-2)];
        Assert.True(await Check.RunAsync(Ct));
        Assert.True(Status.IsClean(_company.Tenant));
        foreach (var date in dates)
        {
            Status.Compared(_company.Tenant, clean: true);
            var balances = await FiguresAsync(date, fromBalances: date >= limit);
            Status.Compared(_company.Tenant, clean: false);
            var movements = await FiguresAsync(date, fromBalances: false);
            Assert.Equal(movements, balances);
        }

        // Not empty and not all alike, so the comparison above can fail.
        var now = await FiguresAsync(Today, fromBalances: false);
        Assert.Contains(now, figure => figure.StartsWith("part|", StringComparison.Ordinal) && figure.Contains("Ag", StringComparison.Ordinal));
        Assert.Contains(now, figure => figure.StartsWith("part|", StringComparison.Ordinal) && figure.Contains("Defective", StringComparison.Ordinal));
        Assert.Contains(now, figure => figure.StartsWith("way|", StringComparison.Ordinal));
        Assert.NotEqual(now, await FiguresAsync(Today.AddDays(-1), fromBalances: false));
        // The undone receipt and the defective goods; both were for sale until today.
        Assert.Contains("out of stock|2", now);
        Assert.Contains("out of stock|0", await FiguresAsync(Today.AddDays(-1), fromBalances: false));

        foreach (var query in (string[])["", "&groupBy=warehouse", "&groupBy=product", $"&warehouseId={main}", $"&warehouseId={second}&groupBy=warehouse", "&product=P-1"])
        {
            foreach (var date in (string[])[Day(0), Day(-1), Day(-6), Day(-30)])
            {
                await SameBothWaysAsync($"/api/reporting/stock?asOf={date}&split=true{query}");
            }
        }
    }

    /// <summary>The goods of a sale and of its return move on the documents' own dates (GH #889): both ways count them on those days.</summary>
    [Fact]
    public async Task A_back_dated_sale_and_its_return_count_on_their_own_days_from_the_balances_and_from_the_movements()
    {
        var main = await _company.CreateWarehouseAsync();
        var product = await ProductAsync();
        var customer = await _company.CreateCustomerAsync();
        await _company.TrackedAsync(() => _company.ReceiveAsync(main, product, 10m, 1m, Day(-10)));
        var invoice = await _company.DraftAsync(customer, main, product, 3m, 20m, issueDate: Day(-5));
        var line = (await _company.PostAndReadAsync(invoice)).GetProperty("lines")[0].GetProperty("id").GetGuid();
        var credit = await PostedAsync($"/api/sales/invoices/{invoice}/credit-notes", new { issueDate = Day(-2), lines = new[] { new { invoiceLineId = line, quantity = "1" } } });
        await _company.PostAndReadAsync(Id(credit, "id"));
        Assert.True(await Check.RunAsync(Ct));
        Assert.True(Status.IsClean(_company.Tenant));

        for (var day = -11; day <= 0; day++)
        {
            var date = Today.AddDays(day);
            var held = day < -10 ? 0 : day < -5 ? 10 : day < -2 ? 7 : 8;
            Status.Compared(_company.Tenant, clean: true);
            var balances = await FiguresAsync(date, fromBalances: true);
            Status.Compared(_company.Tenant, clean: false);
            var movements = await FiguresAsync(date, fromBalances: false);
            Assert.Equal(movements, balances);
            List<string> expected = held == 0 ? ["value|0", "out of stock|0"] : [$"value|{held}", $"row|{main}|{product}|{held}|{held}", "out of stock|0"];
            Assert.Equal(expected, balances);
        }
    }

    [Theory]
    [InlineData("quantity")]
    [InlineData("value")]
    [InlineData("part")]
    [InlineData("missing balance")]
    [InlineData("balance without movements")]
    public async Task The_comparison_finds_a_wrong_balance_and_the_report_adds_up_the_movements(string fault)
    {
        var main = await _company.CreateWarehouseAsync();
        var product = await ProductAsync();
        var idle = await ProductAsync("P-2");
        var defective = await StateAsync("Defective");
        await SwitchOnAsync();
        await _company.ReceiveAsync(main, product, 10m, 10m);
        await ChangeStateAsync(main, product, 3m, defective);

        // An empty balance without any movement is no difference.
        await BalanceAsync(main, idle, 0m);
        Assert.True(await Check.RunAsync(Ct));
        Assert.True(Status.IsClean(_company.Tenant));
        var right = await FiguresAsync(Today, fromBalances: true);

        await OwnerAsync("SET session_replication_role = replica; " + fault switch
        {
            "quantity" => $"UPDATE inventory.stock_balances SET quantity = quantity + 1 WHERE product_id = '{product}'",
            "value" => $"UPDATE inventory.stock_balances SET total_cost = total_cost + 0.01 WHERE product_id = '{product}'",
            "part" => $"UPDATE inventory.stock_balance_parts SET quantity = quantity + 1 WHERE product_id = '{product}' AND state_id = '{defective}'",
            "missing balance" => $"DELETE FROM inventory.stock_balances WHERE product_id = '{product}'",
            _ => $"UPDATE inventory.stock_balances SET quantity = 5 WHERE product_id = '{idle}'",
        });

        // Still held equal, the report does read the balances: the wrong one shows, so this test can fail.
        Assert.NotEqual(right, await FiguresAsync(Today, fromBalances: true));

        Assert.True(await Check.RunAsync(Ct));

        Assert.False(Status.IsClean(_company.Tenant));
        Assert.Equal(right, await FiguresAsync(Today, fromBalances: false));
    }

    [Theory]
    [InlineData("not compared yet")]
    [InlineData("not listed")]
    [InlineData("could not be compared")]
    public async Task Without_a_clean_comparison_the_report_adds_up_the_movements(string state)
    {
        var main = await _company.CreateWarehouseAsync();
        await _company.ReceiveAsync(main, await ProductAsync(), 10m, 10m);
        if (state != "not compared yet")
        {
            Status.Compared(_company.Tenant, clean: true);
            await FiguresAsync(Today, fromBalances: true);
        }

        switch (state)
        {
            case "not listed":
                Status.Fail();
                break;
            case "could not be compared":
                Status.Compared(_company.Tenant, clean: false);
                break;
        }

        await FiguresAsync(Today, fromBalances: false);
    }

    private static Guid Id(JsonElement answer, string name) => answer.GetProperty(name).GetGuid();

    private string Day(int days) => _company.TodayPlus(days);

    /// <summary>All the report's figures on a date as lines, without the rows that hold nothing; and which way they were read.</summary>
    private async Task<List<string>> FiguresAsync(DateOnly asOf, bool fromBalances)
    {
        await using var scope = _company.Handler.Factory.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<TenantContext>().Current = _company.Tenant;
        var stock = scope.ServiceProvider.GetRequiredService<IStockQuery>();
        var rows = await stock.AsOfAsync(asOf, Ct);
        var products = await stock.AsOfByProductAsync(asOf, Ct);
        Assert.Equal(fromBalances, scope.ServiceProvider.GetRequiredService<KeptBalances>().Reach(asOf));
        Assert.All(products.Rows, row => Assert.Null(row.WarehouseId));

        // One row per product is the sum of its warehouses, and nothing else differs between the two.
        Assert.Equal(
            Lines(rows with { Rows = [.. rows.Rows.GroupBy(row => row.ProductId).Select(product => new StockAsOfRow(
                null, product.Key, product.Sum(row => row.Quantity), new Money(product.Sum(row => row.Value.Amount), rows.Value.Currency)))] }),
            Lines(products));
        var summary = await stock.SummaryAsOfAsync(asOf, Ct);
        Assert.Equal((rows.Value, rows.OnTheWay.Count), (summary.Value, summary.OnTheWay.Count));
        return [.. Lines(rows), $"out of stock|{summary.OutOfStockProducts}"];
    }

    private static List<string> Lines(StockAsOfReport report)
    {
        static string Text(decimal number) => number.ToString("0.######", CultureInfo.InvariantCulture);
        return
        [
            $"value|{Text(report.Value.Amount)}",
            .. report.Rows.Where(row => row.Quantity != 0m || row.Value.Amount != 0m)
                .Select(row => $"row|{row.WarehouseId}|{row.ProductId}|{Text(row.Quantity)}|{Text(row.Value.Amount)}").Order(StringComparer.Ordinal),
            .. (report.Parts ?? []).Select(part =>
                $"part|{part.WarehouseId}|{part.ProductId}|{part.Part.Characteristic}|{part.Part.State}|{Text(part.Part.Quantity)}").Order(StringComparer.Ordinal),
            .. report.OnTheWay.Select(row => $"way|{row.Key}|{Text(row.Quantity)}|{Text(row.Value.Amount)}").Order(StringComparer.Ordinal),
        ];
    }

    private async Task SameBothWaysAsync(string path)
    {
        Status.Compared(_company.Tenant, clean: true);
        var balances = await _company.Client.GetAsync(path, Ct);
        Assert.Equal(HttpStatusCode.OK, balances.StatusCode);
        Status.Compared(_company.Tenant, clean: false);
        var movements = await _company.Client.GetAsync(path, Ct);
        Assert.Equal(await movements.Content.ReadAsStringAsync(Ct), await balances.Content.ReadAsStringAsync(Ct));
    }

    private async Task SentAsync(Guid from, Guid to, object line, object received)
    {
        var sent = await PostedAsync("/api/inventory/transfers", new { warehouseId = from, targetWarehouseId = to, lines = new[] { line } });
        var response = await BffHarness.PostJsonAsync(
            _company.Client,
            $"/api/inventory/documents/{Id(sent, "documentId")}/receipts",
            new { lines = new[] { received } },
            new Dictionary<string, string> { ["Idempotency-Key"] = Guid.NewGuid().ToString() });
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync(Ct));
    }

    private async Task<JsonElement> PostedAsync(string path, object body)
    {
        var response = await _company.PostJsonAsync(path, body);
        var answer = await response.Content.ReadAsStringAsync(Ct);
        Assert.True(response.StatusCode == HttpStatusCode.Created, $"{path}: {(int)response.StatusCode} {answer}");
        return JsonDocument.Parse(answer).RootElement.Clone();
    }

    private async Task DoneAsync(string path, object body)
    {
        var response = await _company.PostJsonAsync(path, body);
        Assert.True(response.IsSuccessStatusCode, $"{path}: {(int)response.StatusCode} {await response.Content.ReadAsStringAsync(Ct)}");
    }

    private Task<Guid> ProductAsync(string code = "P-1") => _company.CreateProductAsync(code, vatRate: "18");

    private async Task<Guid> StateAsync(string name) =>
        Id(await PostedAsync("/api/inventory/states", new { name, canBeSold = false, isActive = true }), "id");

    private async Task<Guid> ValueAsync(Guid product, string value) =>
        Id(await PostedAsync($"/api/catalog/products/{product}/characteristics", new { value }), "id");

    private Task SwitchOnAsync() =>
        OwnerAsync(
            "INSERT INTO inventory.settings (id, tenant_id, allow_negative_stock, use_states, use_characteristics, require_transfer_receipt) "
            + $"VALUES ('{Guid.CreateVersion7()}', '{_company.Tenant.Value}', false, true, true, true) "
            + "ON CONFLICT (tenant_id) DO UPDATE SET use_states = true, use_characteristics = true, require_transfer_receipt = true");

    private Task UndatedAsync(Guid product, string from, DateOnly to) =>
        OwnerAsync(
            "SET session_replication_role = replica; UPDATE inventory.stock_movements "
            + $"SET movement_date = NULL, occurred_at = '{to:yyyy-MM-dd} 23:30:00+00' WHERE product_id = '{product}' AND movement_date = '{from}'");

    private Task BalanceAsync(Guid warehouse, Guid product, decimal quantity) =>
        OwnerAsync(
            "SET session_replication_role = replica; "
            + "INSERT INTO inventory.stock_balances (id, tenant_id, warehouse_id, product_id, quantity, total_cost, last_unit_cost) "
            + $"VALUES (gen_random_uuid(), '{_company.Tenant.Value}', '{warehouse}', '{product}', {SalesHarness.Text(quantity)}, 0, 0)");

    /// <summary>No route changes a state yet: two movements dated today that move the quantity from New to the state, and the parts.</summary>
    private Task ChangeStateAsync(Guid warehouse, Guid product, decimal quantity, Guid state)
    {
        var (tenant, moved) = (_company.Tenant.Value, SalesHarness.Text(quantity));
        return OwnerAsync(
            $"""
            SET session_replication_role = replica;
            INSERT INTO inventory.stock_movements
              (id, tenant_id, document_id, line_no, kind, warehouse_id, product_id, quantity, unit_cost, total_cost, occurred_at, movement_date, state_id)
            VALUES
              (gen_random_uuid(), '{tenant}', gen_random_uuid(), 1, 'count_adjustment', '{warehouse}', '{product}', -{moved}, 0, 0, now(), '{_company.Today}', NULL),
              (gen_random_uuid(), '{tenant}', gen_random_uuid(), 2, 'count_adjustment', '{warehouse}', '{product}', {moved}, 0, 0, now(), '{_company.Today}', '{state}');
            INSERT INTO inventory.stock_balance_parts (id, tenant_id, warehouse_id, product_id, state_id, quantity)
            SELECT gen_random_uuid(), tenant_id, warehouse_id, product_id, tenant_id, quantity - {moved}
              FROM inventory.stock_balances WHERE warehouse_id = '{warehouse}' AND product_id = '{product}'
            UNION ALL
            SELECT gen_random_uuid(), tenant_id, warehouse_id, product_id, '{state}', {moved}
              FROM inventory.stock_balances WHERE warehouse_id = '{warehouse}' AND product_id = '{product}';
            """);
    }

    private async Task OwnerAsync(string sql)
    {
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        await TestDatabase.ExecuteAsync(owner, sql, Ct);
    }

    /// <summary>
    /// One host for the class. The harness leaves out the comparison that runs by itself after a start: it would change the status a
    /// test has just set. The tests that need a comparison run it themselves.
    /// </summary>
    public sealed class Host : IAsyncDisposable
    {
        private BffHarness? _harness;

        internal async ValueTask<BffHarness> StartedAsync(PostgresFixture postgres)
        {
            if (_harness is null)
            {
                var harness = new BffHarness(postgres);
                await harness.InitializeAsync();
                _harness = harness;
            }

            return _harness;
        }

        public async ValueTask DisposeAsync()
        {
            if (_harness is not null)
            {
                await _harness.DisposeAsync();
            }
        }
    }
}
