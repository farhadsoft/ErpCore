using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ErpCore.Infrastructure.Tenancy;
using ErpCore.IntegrationTests.Auth;
using ErpCore.IntegrationTests.Sales;
using ErpCore.Modules.Inventory.Contracts;
using ErpCore.Modules.Reporting.Contracts;
using Microsoft.Extensions.DependencyInjection;
using static ErpCore.IntegrationTests.Auth.LocationScopeSetup;

namespace ErpCore.IntegrationTests.Inventory;

/// <summary>
/// The split of stock by series and state in the stock report, its export, the lookup and the dashboard's out-of-stock count
/// (plan 58, PR S6 and C5). No route changes a state yet, so these tests write what PR S3's state change will write.
/// </summary>
public sealed class StockSplitReadTests(PostgresFixture postgres, SharedHost host)
    : IAsyncLifetime, IClassFixture<SharedHost>, IClassFixture<PostgresFixture>
{
    private const string Receipts = "/api/inventory/receipts";

    private const string Issues = "/api/inventory/issues";

    private const string Transfers = "/api/inventory/transfers";

    private BffHarness _harness = null!;

    private SalesHarness _company = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private Guid Tenant => _company.Tenant.Value;

    public async ValueTask InitializeAsync()
    {
        _harness = await host.EnsureStartedAsync(postgres);
        _company = SalesHarness.OnHost(_harness, "split");
        await _company.InitializeAsync();
    }

    public async ValueTask DisposeAsync() => await _company.DisposeAsync();

    [Fact]
    public async Task The_report_the_export_and_the_lookup_split_stock_by_series_and_state()
    {
        var main = await _company.CreateWarehouseAsync();
        var second = await _company.CreateWarehouseAsync("SECOND");
        var series = await _company.CreateProductAsync("S-1");
        var stated = await _company.CreateProductAsync("P-2");
        var plain = await _company.CreateProductAsync("P-3");
        var defective = await StateAsync("Defective", canBeSold: false);
        await SwitchOnAsync();
        await OwnerExecuteAsync($"UPDATE catalog.products SET has_characteristics = true WHERE id = '{series}'");
        var ag = await ValueAsync(series, "Ag");
        var cu = await ValueAsync(series, "Cu");
        var yesterday = _company.TodayPlus(-1);
        await PostedAsync(Receipts, new
        {
            warehouseId = main,
            documentDate = yesterday,
            lines = new object[]
            {
                new { productId = series, quantity = "6", unitCost = "10", characteristicId = ag },
                new { productId = series, quantity = "4", unitCost = "10", characteristicId = cu },
                new { productId = stated, quantity = "10", unitCost = "10" },
                new { productId = plain, quantity = "5", unitCost = "10" },
            },
        });
        await PostedAsync(Receipts, new { warehouseId = second, lines = new[] { new { productId = stated, quantity = "5", unitCost = "10" } } });
        await ChangeStateAsync(main, stated, 3m, defective);
        await PostedAsync(Issues, new { warehouseId = main, lines = new[] { new { productId = series, quantity = "1", characteristicId = ag } } });
        await PostedAsync(Transfers, new { warehouseId = main, targetWarehouseId = second, lines = new[] { new { productId = series, quantity = "1", characteristicId = ag } } });
        await PostedAsync(Transfers, new { warehouseId = main, targetWarehouseId = second, lines = new[] { new { productId = stated, quantity = "2", stateId = defective } } });

        var whole = await ReadAsync("/api/reporting/stock");
        var report = await ReadAsync("/api/reporting/stock?split=true");

        AssertSplit(Row(report, series), "8", "8", "Ag|New|4|True", "Cu|New|4|True");
        AssertSplit(Row(report, stated), "13", "12", "-|New|12|True", "-|Defective|1|False");
        AssertNoSplit(Row(report, plain), "5");
        AssertSplit(Row(report, series, onTheWay: "to"), "1", "1", "Ag|New|1|True");
        AssertSplit(Row(report, stated, onTheWay: "to"), "2", "0", "-|Defective|2|False");
        Assert.DoesNotContain("\"parts\"", whole.GetRawText(), StringComparison.Ordinal);
        Assert.Equal(whole.GetProperty("totalQuantity").GetString(), report.GetProperty("totalQuantity").GetString());
        Assert.Equal(whole.GetProperty("totalValue").GetString(), report.GetProperty("totalValue").GetString());

        // A past date is split by the movements up to it: nothing had been issued, sent or found defective yet.
        var past = await ReadAsync($"/api/reporting/stock?split=true&asOf={yesterday}");
        AssertSplit(Row(past, series), "10", "10", "Ag|New|6|True", "Cu|New|4|True");
        AssertNoSplit(Row(past, stated), "10");

        var grouped = await ReadAsync("/api/reporting/stock?split=true&groupBy=warehouse");
        AssertSplit(Row(grouped, stated, warehouse: main), "8", "7", "-|New|7|True", "-|Defective|1|False");
        AssertNoSplit(Row(grouped, stated, warehouse: second), "5");
        var filtered = await ReadAsync($"/api/reporting/stock?split=true&warehouseId={main}");
        AssertSplit(Row(filtered, stated), "8", "7", "-|New|7|True", "-|Defective|1|False");

        var lookup = await ReadAsync($"/api/inventory/stock?productId={series}&productId={stated}&productId={plain}");
        AssertSplit(Looked(lookup, series, main), "8", "8", "Ag|New|4|True", "Cu|New|4|True");
        AssertSplit(Looked(lookup, stated, main), "8", "7", "-|New|7|True", "-|Defective|1|False");
        AssertNoSplit(Looked(lookup, stated, second), "5");
        AssertNoSplit(Looked(lookup, plain, main), "5");

        // The goods of a count are the same rows: the other warehouse's, and its parts, stay out.
        var goods = (await ReadAsync($"/api/inventory/stock/goods?warehouseId={main}")).EnumerateArray().ToList();
        JsonElement Held(Guid product) => Assert.Single(goods, row => row.GetProperty("productId").GetGuid() == product);
        Assert.Equal(3, goods.Count);
        AssertSplit(Held(series), "8", "8", "Ag|New|4|True", "Cu|New|4|True");
        AssertSplit(Held(stated), "8", "7", "-|New|7|True", "-|Defective|1|False");
        AssertNoSplit(Held(plain), "5");

        var file = await _company.Client.GetStringAsync("/api/reporting/stock/export?format=csv&split=true", Ct);
        Assert.Contains("Of which", file, StringComparison.Ordinal);
        Assert.Contains("Defective", file, StringComparison.Ordinal);
        Assert.Contains("Cu", file, StringComparison.Ordinal);
        var bare = await _company.Client.GetStringAsync("/api/reporting/stock/export?format=csv", Ct);
        Assert.DoesNotContain("Of which", bare, StringComparison.Ordinal);
        Assert.DoesNotContain("Defective", bare, StringComparison.Ordinal);

        // Each export's audit record says whether it was split.
        var trail = await ReadAsync("/api/audit/entries?entityType=reporting.export&action=export");
        Assert.Equal(
            [false, true],
            trail.GetProperty("items").EnumerateArray().Select(AskedForSplit).Order());
    }

    [Fact]
    public async Task Goods_going_back_and_stock_without_a_series_are_split_too()
    {
        var main = await _company.CreateWarehouseAsync();
        var second = await _company.CreateWarehouseAsync("SECOND");
        var product = await _company.CreateProductAsync();
        var defective = await StateAsync("Defective", canBeSold: false);
        await SwitchOnAsync();

        // Five come in before the product is kept by series, so they are of none.
        await _company.ReceiveAsync(main, product, 5m, 10m);
        await OwnerExecuteAsync($"UPDATE catalog.products SET has_characteristics = true WHERE id = '{product}'");
        var ag = await ValueAsync(product, "Ag");
        await PostedAsync(Receipts, new { warehouseId = main, lines = new[] { new { productId = product, quantity = "4", unitCost = "10", characteristicId = ag } } });
        await ChangeStateAsync(main, product, 1m, defective);
        var sent = await PostedAsync(Transfers, new { warehouseId = main, targetWarehouseId = second, lines = new[] { new { productId = product, quantity = "3", characteristicId = ag } } });

        // Of the three, one is taken in, one arrived damaged and is sent back, and one did not arrive.
        var received = await BffHarness.PostJsonAsync(
            _company.Client,
            $"/api/inventory/documents/{sent.GetProperty("documentId").GetGuid()}/receipts",
            new { lines = new[] { new { lineNo = 1, good = "1", damagedBack = "1" } } },
            new Dictionary<string, string> { ["Idempotency-Key"] = Guid.NewGuid().ToString() });
        Assert.True(received.IsSuccessStatusCode, await received.Content.ReadAsStringAsync(Ct));

        var report = await ReadAsync("/api/reporting/stock?split=true");
        AssertSplit(Row(report, product, onTheWay: "back"), "1", "1", "Ag|New|1|True");
        AssertSplit(Row(report, product, onTheWay: "to"), "1", "1", "Ag|New|1|True");

        // What is New and without a series, states or not: the part that names neither.
        var lookup = await ReadAsync($"/api/inventory/stock?productId={product}");
        AssertSplit(Looked(lookup, product, main), "6", "5", "-|New|4|True", "-|Defective|1|False", "Ag|New|1|True");
        var bare = Looked(lookup, product, main).GetProperty("parts")[0];
        Assert.Equal(
            (JsonValueKind.Null, JsonValueKind.Null),
            (bare.GetProperty("characteristicId").ValueKind, bare.GetProperty("stateId").ValueKind));
    }

    [Fact]
    public async Task Out_of_stock_counts_only_what_may_be_sold()
    {
        var main = await _company.CreateWarehouseAsync();
        var product = await _company.CreateProductAsync();
        var kept = await _company.CreateProductAsync("P-2");
        var defective = await StateAsync("Defective", canBeSold: false);
        await SwitchOnAsync();
        await _company.ReceiveAsync(main, product, 10m, 10m);
        await _company.ReceiveAsync(main, kept, 10m, 10m);
        await ChangeStateAsync(main, kept, 9m, defective);
        Assert.Equal(0, await OutOfStockAsync());

        await ChangeStateAsync(main, product, 10m, defective);

        Assert.Equal(1, await OutOfStockAsync());
    }

    /// <summary>The home page's read adds up in the database what the full report gives row by row (ERPCO-726).</summary>
    [Fact]
    public async Task The_summary_gives_the_figures_of_the_full_report_on_every_date()
    {
        var main = await _company.CreateWarehouseAsync();
        var second = await _company.CreateWarehouseAsync("SECOND");
        var held = await _company.CreateProductAsync("P-1");
        var soldOut = await _company.CreateProductAsync("P-2");
        var spoiled = await _company.CreateProductAsync("P-3");
        var opened = await _company.CreateProductAsync("P-4");
        await _company.CreateProductAsync("P-5");
        var defective = await StateAsync("Defective", canBeSold: false);
        var secondhand = await StateAsync("Second-hand", canBeSold: true);
        await SwitchOnAsync();
        var yesterday = _company.TodayPlus(-1);
        await PostedAsync(Receipts, new
        {
            warehouseId = main,
            documentDate = yesterday,
            lines = new object[]
            {
                new { productId = held, quantity = "7", unitCost = "3.33" },
                new { productId = soldOut, quantity = "4", unitCost = "10" },
                new { productId = spoiled, quantity = "5", unitCost = "2.50" },
                new { productId = opened, quantity = "6", unitCost = "1.10" },
            },
        });
        await PostedAsync(Receipts, new { warehouseId = second, lines = new[] { new { productId = spoiled, quantity = "2", unitCost = "2.75" } } });
        await PostedAsync(Issues, new { warehouseId = main, lines = new[] { new { productId = soldOut, quantity = "4" } } });
        await ChangeStateAsync(main, spoiled, 5m, defective);
        await ChangeStateAsync(second, spoiled, 2m, defective);
        await ChangeStateAsync(main, opened, 6m, secondhand);
        await PostedAsync(Transfers, new { warehouseId = main, targetWarehouseId = second, lines = new[] { new { productId = held, quantity = "2" } } });

        // One movement from before the date was stored: it belongs to the UTC day it was recorded on.
        await OwnerExecuteAsync(
            "SET session_replication_role = replica; UPDATE inventory.stock_movements "
            + $"SET movement_date = NULL, occurred_at = '{_company.TodayPlus(-3)} 23:30:00+00' "
            + $"WHERE tenant_id = '{Tenant}' AND product_id = '{held}' AND kind = 'receipt'");

        // Nothing yet; the old movement alone; the receipt; everything.
        Assert.Equal((0m, 0, 0), await SameFiguresAsync(-4));
        Assert.Equal((23.31m, 0, 0), await SameFiguresAsync(-3));
        Assert.Equal((82.41m, 0, 0), await SameFiguresAsync(-1));
        Assert.Equal((47.91m, 2, 1), await SameFiguresAsync(0));
    }

    [Fact]
    public async Task The_split_needs_stock_read_and_stays_inside_the_members_locations()
    {
        var main = await _company.CreateWarehouseAsync();
        var second = await _company.CreateWarehouseAsync("SECOND");
        var product = await _company.CreateProductAsync();
        var defective = await StateAsync("Defective", canBeSold: false);
        await SwitchOnAsync();
        await _company.ReceiveAsync(main, product, 10m, 10m);
        await _company.ReceiveAsync(second, product, 6m, 10m);
        await ChangeStateAsync(main, product, 3m, defective);
        await ChangeStateAsync(second, product, 2m, defective);

        var seller = await MemberAsync(_harness, _company.Client, "Sales");
        await RestrictAsync(_harness, seller.Email, main);
        var lookup = await seller.Browser.GetFromJsonAsync<JsonElement>($"/api/inventory/stock?productId={product}", Ct);
        AssertSplit(Looked(lookup, product, main), "10", "7", "-|New|7|True", "-|Defective|3|False");
        AssertNoSplit(Looked(lookup, product, second), "6");
        var named = await seller.Browser.GetFromJsonAsync<JsonElement>($"/api/inventory/stock?productId={product}&warehouseId={second}", Ct);
        AssertNoSplit(Looked(named, product, second), "6");

        // The stock report without the right to read stock: the report as before, asked to split or not.
        var reporter = await MemberAsync(_harness, _company.Client, "Sales");
        await GrantAsync(_harness, _company.Client, reporter.Email, [ReportingPermissions.StockReport]);
        var bare = await reporter.Browser.GetFromJsonAsync<JsonElement>("/api/reporting/stock?split=true", Ct);
        AssertNoSplit(Row(bare, product), "16");
        Assert.DoesNotContain("Defective", bare.GetRawText(), StringComparison.Ordinal);

        var reader = await MemberAsync(_harness, _company.Client, "Sales");
        await GrantAsync(_harness, _company.Client, reader.Email, [ReportingPermissions.StockReport, InventoryPermissions.Read]);
        var split = await reader.Browser.GetFromJsonAsync<JsonElement>("/api/reporting/stock?split=true", Ct);
        AssertSplit(Row(split, product), "16", "11", "-|New|11|True", "-|Defective|5|False");
    }

    private static bool AskedForSplit(JsonElement entry)
    {
        var filters = entry.GetProperty("changes").EnumerateArray().Single(change => change.GetProperty("field").GetString() == "filters");
        using var read = JsonDocument.Parse(filters.GetProperty("new").GetString()!);
        return read.RootElement.GetProperty("split").GetBoolean();
    }

    private static JsonElement Row(JsonElement report, Guid product, Guid? warehouse = null, string? onTheWay = null) =>
        Assert.Single(
            report.GetProperty("rows").EnumerateArray(),
            row => row.GetProperty("productId").GetGuid() == product
                && row.GetProperty("onTheWay").GetString() == onTheWay
                && (warehouse is null || row.GetProperty("warehouseId").GetGuid() == warehouse));

    private static JsonElement Looked(JsonElement lookup, Guid product, Guid warehouse) =>
        Assert.Single(
            lookup.EnumerateArray(),
            row => row.GetProperty("productId").GetGuid() == product && row.GetProperty("warehouseId").GetGuid() == warehouse);

    private static string Number(JsonElement element) =>
        decimal.Parse(element.GetString()!, CultureInfo.InvariantCulture).ToString("0.####", CultureInfo.InvariantCulture);

    /// <summary>A row's quantity, what of it may be sold, and its parts as "series|state|quantity|canBeSold".</summary>
    private static void AssertSplit(JsonElement row, string quantity, string sellable, params string[] parts)
    {
        Assert.Equal(quantity, Number(row.GetProperty("quantity")));
        Assert.Equal(sellable, Number(row.GetProperty("sellableQuantity")));
        Assert.Equal(
            parts,
            row.GetProperty("parts").EnumerateArray().Select(part =>
                $"{part.GetProperty("characteristic").GetString() ?? "-"}|{part.GetProperty("state").GetString()}|"
                + $"{Number(part.GetProperty("quantity"))}|{part.GetProperty("canBeSold").GetBoolean()}"));
    }

    private static void AssertNoSplit(JsonElement row, string quantity)
    {
        Assert.Equal(quantity, Number(row.GetProperty("quantity")));
        Assert.False(row.TryGetProperty("parts", out _), row.GetRawText());
        Assert.False(row.TryGetProperty("sellableQuantity", out _), row.GetRawText());
    }

    /// <summary>The value, the products out of stock and the rows on the way, after checking that both reads agree on them.</summary>
    private async Task<(decimal Value, int OutOfStock, int OnTheWay)> SameFiguresAsync(int days)
    {
        var asOf = DateOnly.Parse(_company.TodayPlus(days), CultureInfo.InvariantCulture);
        await using var scope = OpenScope();
        var stock = scope.ServiceProvider.GetRequiredService<IStockQuery>();
        var full = await stock.AsOfAsync(asOf, Ct);
        var summary = await stock.SummaryAsOfAsync(asOf, Ct);

        var notSellable = (full.Parts ?? []).Where(part => !part.Part.CanBeSold).ToLookup(part => part.ProductId, part => part.Part.Quantity);
        Assert.Equal(full.Value, summary.Value);
        Assert.Equal(full.Value, (await stock.BooksAsOfAsync(asOf, null, Ct)).Value);
        Assert.Equal(
            full.Rows.GroupBy(row => row.ProductId).Count(product => product.Sum(row => row.Quantity) - notSellable[product.Key].Sum() <= 0m),
            summary.OutOfStockProducts);
        Assert.Equal(full.OnTheWay.Select(row => (row.Key, row.Quantity, row.Value)), summary.OnTheWay.Select(row => (row.Key, row.Quantity, row.Value)));
        return (summary.Value.Amount, summary.OutOfStockProducts, summary.OnTheWay.Count);
    }

    private AsyncServiceScope OpenScope()
    {
        var scope = _harness.Factory.Services.CreateAsyncScope();
        var tenantContext = scope.ServiceProvider.GetRequiredService<TenantContext>();
        tenantContext.Current = _company.Tenant;
        tenantContext.UserId = Guid.CreateVersion7();
        return scope;
    }

    private async Task<int> OutOfStockAsync() =>
        (await ReadAsync("/api/reporting/dashboard")).GetProperty("stock").GetProperty("outOfStockProducts").GetInt32();

    private async Task<JsonElement> PostedAsync(string path, object body)
    {
        var response = await _company.PostJsonAsync(path, body);
        var answer = await response.Content.ReadAsStringAsync(Ct);
        Assert.True(response.StatusCode == HttpStatusCode.Created, $"{path}: {(int)response.StatusCode} {answer}");
        return JsonDocument.Parse(answer).RootElement.Clone();
    }

    private async Task<JsonElement> ReadAsync(string path) => await _company.Client.GetFromJsonAsync<JsonElement>(path, Ct);

    private async Task<Guid> StateAsync(string name, bool canBeSold)
    {
        var created = await _company.PostJsonAsync("/api/inventory/states", new { name, canBeSold, isActive = true });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        return (await created.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();
    }

    private async Task<Guid> ValueAsync(Guid product, string value)
    {
        var created = await _company.PostJsonAsync($"/api/catalog/products/{product}/characteristics", new { value });
        Assert.True(created.StatusCode == HttpStatusCode.Created, await created.Content.ReadAsStringAsync(Ct));
        return (await created.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();
    }

    /// <summary>Both switches, and transfers sent in two steps.</summary>
    private Task SwitchOnAsync() =>
        OwnerExecuteAsync(
            "INSERT INTO inventory.settings (id, tenant_id, allow_negative_stock, use_states, use_characteristics, require_transfer_receipt) "
            + $"VALUES ('{Guid.CreateVersion7()}', '{Tenant}', false, true, true, true) "
            + "ON CONFLICT (tenant_id) DO UPDATE SET use_states = true, use_characteristics = true, require_transfer_receipt = true");

    /// <summary>
    /// What PR S3's state change will write, dated today: two movements that move the quantity from New to the state, and the parts
    /// of the balance.
    /// </summary>
    private async Task ChangeStateAsync(Guid warehouse, Guid product, decimal quantity, Guid state)
    {
        var moved = SalesHarness.Text(quantity);
        await OwnerExecuteAsync(
            $"""
            SET session_replication_role = replica;
            INSERT INTO inventory.stock_movements
              (id, tenant_id, document_id, line_no, kind, warehouse_id, product_id, quantity, unit_cost, total_cost, occurred_at, movement_date, state_id)
            VALUES
              (gen_random_uuid(), '{Tenant}', gen_random_uuid(), 1, 'count_adjustment', '{warehouse}', '{product}', -{moved}, 0, 0, now(), '{_company.Today}', NULL),
              (gen_random_uuid(), '{Tenant}', gen_random_uuid(), 2, 'count_adjustment', '{warehouse}', '{product}', {moved}, 0, 0, now(), '{_company.Today}', '{state}');
            INSERT INTO inventory.stock_balance_parts (id, tenant_id, warehouse_id, product_id, state_id, quantity)
            SELECT gen_random_uuid(), balance.tenant_id, balance.warehouse_id, balance.product_id, balance.tenant_id, balance.quantity
              FROM inventory.stock_balances AS balance
             WHERE balance.tenant_id = '{Tenant}' AND balance.warehouse_id = '{warehouse}' AND balance.product_id = '{product}'
               AND NOT EXISTS (SELECT 1 FROM inventory.stock_balance_parts AS part
                                WHERE part.tenant_id = balance.tenant_id AND part.warehouse_id = balance.warehouse_id AND part.product_id = balance.product_id);
            UPDATE inventory.stock_balance_parts SET quantity = quantity - {moved}
             WHERE tenant_id = '{Tenant}' AND warehouse_id = '{warehouse}' AND product_id = '{product}' AND state_id = '{Tenant}' AND characteristic_id IS NULL;
            INSERT INTO inventory.stock_balance_parts (id, tenant_id, warehouse_id, product_id, state_id, quantity)
            VALUES (gen_random_uuid(), '{Tenant}', '{warehouse}', '{product}', '{state}', {moved});
            """);
    }

    private async Task OwnerExecuteAsync(string sql)
    {
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        await TestDatabase.ExecuteAsync(owner, sql, Ct);
    }
}
