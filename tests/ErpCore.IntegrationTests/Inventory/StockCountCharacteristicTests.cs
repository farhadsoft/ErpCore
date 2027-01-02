using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ErpCore.IntegrationTests.Auth;
using ErpCore.IntegrationTests.Sales;
using Npgsql;

namespace ErpCore.IntegrationTests.Inventory;

/// <summary>
/// A count of a product kept by series (plan 58, part B, PR C3): a line is one part, the product and its value, with its own book
/// quantity. No route ticks a product or switches the company on yet, so these tests do both in the database.
/// </summary>
public sealed class StockCountCharacteristicTests(PostgresFixture postgres, SharedHost host)
    : IAsyncLifetime, IClassFixture<SharedHost>, IClassFixture<PostgresFixture>
{
    private const string Counts = "/api/inventory/counts";

    private const string Issues = "/api/inventory/issues";

    private const string Receipts = "/api/inventory/receipts";

    private SalesHarness _company = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private Guid Tenant => _company.Tenant.Value;

    public async ValueTask InitializeAsync()
    {
        _company = SalesHarness.OnHost(await host.EnsureStartedAsync(postgres), "count-series");
        await _company.InitializeAsync();
    }

    public async ValueTask DisposeAsync() => await _company.DisposeAsync();

    [Fact]
    public async Task The_present_screens_calls_count_an_unticked_product_as_before()
    {
        var main = await _company.CreateWarehouseAsync();
        var product = await _company.CreateProductAsync();
        await SwitchOnAsync();
        await _company.ReceiveAsync(main, product, 10m, 10.00m);

        var created = await BffHarness.PostJsonAsync(
            _company.Client,
            Counts,
            new { warehouseId = main, lines = new[] { new { productId = product, countedQuantity = "9" } } },
            new Dictionary<string, string> { ["Idempotency-Key"] = Guid.NewGuid().ToString() });
        var draft = await ReadAsync(created, HttpStatusCode.Created);
        var count = draft.GetProperty("id").GetGuid();
        var saved = await ReadAsync(
            await _company.PutJsonAsync($"{Counts}/{count}/lines?version=1", new[] { new { productId = product, countedQuantity = "8" } }),
            HttpStatusCode.OK);
        var posted = await ReadAsync(await _company.PostJsonAsync($"{Counts}/{count}/post", new { version = 2 }), HttpStatusCode.OK);

        foreach (var answer in (JsonElement[])[draft, saved, posted])
        {
            Assert.DoesNotContain("characteristicId", answer.GetRawText(), StringComparison.Ordinal);
        }

        Assert.Equal(8m, await _company.StockAsync(main, product));
        Assert.Empty(await PartsAsync(main, product));
    }

    [Fact]
    public async Task A_count_measures_and_moves_each_value_apart()
    {
        var main = await _company.CreateWarehouseAsync();
        var product = await _company.CreateProductAsync();
        // Four held from before the company kept series, so without one.
        await _company.ReceiveAsync(main, product, 4m, 10.00m);
        await SwitchOnAsync();
        await TickAsync(product);
        var silver = await ValueAsync(product, "Ag");
        var black = await ValueAsync(product, "Qara");
        await ReceiveValueAsync(main, product, silver, "10");
        await ReceiveValueAsync(main, product, black, "5");

        var draft = await CreatedAsync(
            main,
            new { productId = product, countedQuantity = "8", characteristicId = silver },
            new { productId = product, countedQuantity = "7", characteristic = "QARA" },
            new { productId = product, countedQuantity = "2", characteristic = "Yeni" },
            new { productId = product, countedQuantity = "0" });
        var count = draft.GetProperty("id").GetGuid();
        var fresh = ValueOf(await OwnerRowsAsync($"SELECT id::text FROM catalog.product_characteristics WHERE product_id = '{product}' AND value = 'Yeni'"));
        Assert.All(draft.GetProperty("lines").EnumerateArray(), line => Assert.Equal(JsonValueKind.Null, line.GetProperty("expectedQuantity").ValueKind));

        var posted = await ReadAsync(await _company.PostJsonAsync($"{Counts}/{count}/post", new { }), HttpStatusCode.OK);

        var lines = posted.GetProperty("lines").EnumerateArray()
            .ToDictionary(
                line => line.TryGetProperty("characteristicId", out var id) ? id.GetGuid() : Guid.Empty,
                line => (Expected: Number(line, "expectedQuantity"), Difference: Number(line, "difference")));
        Assert.Equal((10m, -2m), lines[silver]);
        Assert.Equal((5m, 2m), lines[black]);
        Assert.Equal((0m, 2m), lines[fresh]);
        Assert.Equal((4m, -4m), lines[Guid.Empty]);
        Assert.Equal(["-|0", "Ag|8", "Qara|7", "Yeni|2"], await PartsAsync(main, product));
        Assert.Equal(17m, await _company.StockAsync(main, product));
        Assert.Equal(["-|-4", "Ag|-2", "Qara|2", "Yeni|2"], await AdjustedAsync(product));
        var reconciliation = (await _company.Client.GetFromJsonAsync<JsonElement>("/api/reporting/stock", Ct)).GetProperty("reconciliation");
        Assert.True(reconciliation.GetProperty("partsCheck").GetProperty("matches").GetBoolean(), reconciliation.GetRawText());
    }

    [Fact]
    public async Task Goods_without_a_value_are_only_counted_down_and_nothing_new_is_counted_without_one()
    {
        var main = await _company.CreateWarehouseAsync();
        var old = await _company.CreateProductAsync();
        var fresh = await _company.CreateProductAsync("P-2");
        await _company.ReceiveAsync(main, old, 4m, 10.00m);
        await SwitchOnAsync();
        await TickAsync(old);
        await TickAsync(fresh);
        await ReceiveValueAsync(main, fresh, await ValueAsync(fresh, "Ag"), "5");

        var nothing = await RefusedAsync(
            await _company.PostJsonAsync(Counts, Body(main, new { productId = fresh, countedQuantity = "3" })),
            "inventory.characteristic_required",
            HttpStatusCode.BadRequest);
        Assert.True(nothing.GetProperty("errors").TryGetProperty("/lines/0/characteristicId", out _), nothing.GetRawText());

        // A save does not say what the books hold; the post does the refusing.
        var count = (await CreatedAsync(main, new { productId = old, countedQuantity = "5" })).GetProperty("id").GetGuid();
        await RefusedAsync(await PostCountAsync(count), "inventory.characteristic_required", HttpStatusCode.BadRequest);
        Assert.Equal(4m, await _company.StockAsync(main, old));
        Assert.Empty(await AdjustedAsync(old));

        await SavedAsync(count, new { productId = old, countedQuantity = "3" });
        await ReadAsync(await PostCountAsync(count), HttpStatusCode.OK);
        Assert.Equal(3m, await _company.StockAsync(main, old));

        var away = (await CreatedAsync(main, new { productId = old, countedQuantity = "0" })).GetProperty("id").GetGuid();
        await ReadAsync(await PostCountAsync(away), HttpStatusCode.OK);
        await RefusedAsync(
            await _company.PostJsonAsync(Counts, Body(main, new { productId = old, countedQuantity = "0" })),
            "inventory.characteristic_required",
            HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task A_part_without_a_value_below_zero_is_brought_to_zero_and_no_further()
    {
        var main = await _company.CreateWarehouseAsync();
        var product = await _company.CreateProductAsync();
        await OwnerExecuteAsync(
            "INSERT INTO inventory.settings (id, tenant_id, allow_negative_stock) "
            + $"VALUES ('{Guid.CreateVersion7()}', '{Tenant}', true) ON CONFLICT (tenant_id) DO UPDATE SET allow_negative_stock = true");
        await ReadAsync(
            await _company.PostJsonAsync(Issues, new { warehouseId = main, lines = new[] { new { productId = product, quantity = "3" } } }),
            HttpStatusCode.Created);
        await SwitchOnAsync();
        await TickAsync(product);

        var count = (await CreatedAsync(main, new { productId = product, countedQuantity = "2" })).GetProperty("id").GetGuid();
        await RefusedAsync(await PostCountAsync(count), "inventory.characteristic_required", HttpStatusCode.BadRequest);
        await SavedAsync(count, new { productId = product, countedQuantity = "0" });
        await ReadAsync(await PostCountAsync(count), HttpStatusCode.OK);

        Assert.Equal(0m, await _company.StockAsync(main, product));
    }

    [Fact]
    public async Task Each_value_keeps_its_own_book_quantity_and_only_the_moved_one_is_counted_again()
    {
        var main = await _company.CreateWarehouseAsync();
        var product = await _company.CreateProductAsync();
        await SwitchOnAsync();
        await TickAsync(product);
        var silver = await ValueAsync(product, "Ag");
        var black = await ValueAsync(product, "Qara");
        await ReceiveValueAsync(main, product, silver, "10");
        await ReceiveValueAsync(main, product, black, "5");
        object Silver(string counted, bool recounted = false) =>
            new { productId = product, countedQuantity = counted, characteristicId = silver, recounted };
        var blackLine = new { productId = product, countedQuantity = "5", characteristicId = black };
        var draft = await CreatedAsync(main, Silver("10"), blackLine);
        var count = draft.GetProperty("id").GetGuid();
        var at = draft.GetProperty("lines").EnumerateArray().ToList()
            .FindIndex(line => line.GetProperty("characteristicId").GetGuid() == silver);
        await ReadAsync(
            await _company.PostJsonAsync(Issues, new { warehouseId = main, lines = new[] { new { productId = product, quantity = "1", characteristicId = silver } } }),
            HttpStatusCode.Created);

        var moved = await RefusedAsync(await PostCountAsync(count), "inventory.count_moved");
        Assert.Equal($"/lines/{at}/productId", Assert.Single(moved.GetProperty("errors").EnumerateObject()).Name);

        // Typed again but not counted again: the line keeps the ten it was first typed against.
        await SavedAsync(count, Silver("9"), blackLine);
        await RefusedAsync(await PostCountAsync(count), "inventory.count_moved");
        await SavedAsync(count, Silver("9", recounted: true), blackLine);
        await ReadAsync(await PostCountAsync(count), HttpStatusCode.OK);

        Assert.Equal(["-|0", "Ag|9", "Qara|5"], await PartsAsync(main, product));
        Assert.Empty(await AdjustedAsync(product));
    }

    [Fact]
    public async Task A_line_names_one_value_of_its_own_product_and_a_value_is_counted_once()
    {
        var main = await _company.CreateWarehouseAsync();
        var product = await _company.CreateProductAsync();
        var sibling = await _company.CreateProductAsync("P-2");
        var plain = await _company.CreateProductAsync("P-3");
        await SwitchOnAsync();
        await TickAsync(product);
        await TickAsync(sibling);
        var silver = await ValueAsync(product, "Ag");
        var siblings = await ValueAsync(sibling, "Ag");

        var twice = await RefusedAsync(
            await _company.PostJsonAsync(Counts, Body(
                main,
                new { productId = product, countedQuantity = "1", characteristicId = silver },
                new { productId = product, countedQuantity = "2", characteristic = "ag" })),
            "inventory.posting_invalid",
            HttpStatusCode.BadRequest);
        Assert.True(twice.GetProperty("errors").TryGetProperty("/lines/1/productId", out _), twice.GetRawText());
        await RefusedAsync(
            await _company.PostJsonAsync(Counts, Body(main, new { productId = product, countedQuantity = "1", characteristicId = siblings })),
            "inventory.characteristic_not_found",
            HttpStatusCode.NotFound);
        await RefusedAsync(
            await _company.PostJsonAsync(Counts, Body(main, new { productId = plain, countedQuantity = "1", characteristicId = silver })),
            "inventory.characteristic_not_tracked",
            HttpStatusCode.BadRequest);
        await RefusedAsync(
            await _company.PostJsonAsync(Counts, Body(main, new { productId = product, countedQuantity = "1", characteristicId = silver, characteristic = "Ag" })),
            "inventory.posting_invalid",
            HttpStatusCode.BadRequest);
        Assert.Empty(await OwnerRowsAsync($"SELECT id::text FROM inventory.stock_counts WHERE tenant_id = '{Tenant}'"));

        // A draft may be older than a change of the product's mark or of the company's switch.
        var count = (await CreatedAsync(main, new { productId = product, countedQuantity = "1", characteristicId = silver })).GetProperty("id").GetGuid();
        await OwnerExecuteAsync($"UPDATE catalog.products SET has_characteristics = false WHERE id = '{product}'");
        await RefusedAsync(await PostCountAsync(count), "inventory.characteristic_not_tracked", HttpStatusCode.BadRequest);
        await OwnerExecuteAsync($"UPDATE inventory.settings SET use_characteristics = false WHERE tenant_id = '{Tenant}'");
        await RefusedAsync(await PostCountAsync(count), "inventory.characteristics_off");
        await RefusedAsync(
            await _company.PostJsonAsync(Counts, Body(main, new { productId = product, countedQuantity = "1", characteristicId = silver })),
            "inventory.characteristics_off");
        var typed = await RefusedAsync(
            await _company.PostJsonAsync(Counts, Body(main, new { productId = product, countedQuantity = "1", characteristic = "Ag" })),
            "inventory.characteristics_off");
        Assert.True(typed.GetProperty("errors").TryGetProperty("/lines/0/characteristic", out _), typed.GetRawText());
    }

    [Fact]
    public async Task Nothing_is_counted_up_under_a_deactivated_value()
    {
        var main = await _company.CreateWarehouseAsync();
        var product = await _company.CreateProductAsync();
        await SwitchOnAsync();
        await TickAsync(product);
        var old = await ValueAsync(product, "Old");
        var deactivated = await _company.PutJsonAsync(
            $"/api/catalog/products/{product}/characteristics/{old}", new { value = "Old", isActive = false, version = 1 });
        Assert.Equal(HttpStatusCode.OK, deactivated.StatusCode);

        var typed = await _company.PostJsonAsync(Counts, Body(main, new { productId = product, countedQuantity = "2", characteristic = "Old" }));
        Assert.Equal("catalog.characteristic_inactive", await SalesHarness.CodeOf(typed));

        var count = (await CreatedAsync(main, new { productId = product, countedQuantity = "2", characteristicId = old })).GetProperty("id").GetGuid();
        await RefusedAsync(await PostCountAsync(count), "inventory.characteristic_inactive");
        await SavedAsync(count, new { productId = product, countedQuantity = "0", characteristicId = old });
        await ReadAsync(await PostCountAsync(count), HttpStatusCode.OK);

        Assert.Equal(0m, await _company.StockAsync(main, product));
    }

    [Fact]
    public async Task Every_faulty_line_of_a_count_is_refused_on_save_and_named()
    {
        var main = await _company.CreateWarehouseAsync();
        var plain = await _company.CreateProductAsync();
        var series = await _company.CreateProductAsync("P-2");
        var other = await _company.CreateProductAsync("P-3");
        await SwitchOnAsync();
        await TickAsync(series);
        var old = await ValueAsync(series, "Old");
        var deactivated = await _company.PutJsonAsync(
            $"/api/catalog/products/{series}/characteristics/{old}", new { value = "Old", isActive = false, version = 1 });
        Assert.Equal(HttpStatusCode.OK, deactivated.StatusCode);

        // Two bad lines: a series not named, and a quantity below zero.
        var refused = await RefusedAsync(
            await _company.PostJsonAsync(Counts, Body(
                main,
                new { productId = plain, countedQuantity = "1" },
                new { productId = series, countedQuantity = "3" },
                new { productId = other, countedQuantity = "-1" })),
            "inventory.characteristic_required",
            HttpStatusCode.BadRequest);

        Assert.Equal(["2|inventory.characteristic_required|P-2", "3|inventory.count_negative|P-3"], Faults(refused));
        Assert.Equal(
            ["/lines/1/characteristicId", "/lines/2/countedQuantity"],
            refused.GetProperty("errors").EnumerateObject().Select(error => error.Name).Order(StringComparer.Ordinal));
        var title = refused.GetProperty("title").GetString()!;
        Assert.StartsWith("The count is not saved.", title, StringComparison.Ordinal);
        Assert.Contains("Line 2, P-2 Widget: ", title, StringComparison.Ordinal);
        Assert.Contains("Line 3, P-3 Widget: ", title, StringComparison.Ordinal);
        Assert.Empty(await OwnerRowsAsync($"SELECT id::text FROM inventory.stock_counts WHERE tenant_id = '{Tenant}'"));

        // Quantities that are no numbers are read before anything else, and are all named too.
        var unread = await RefusedAsync(
            await _company.PostJsonAsync(Counts, Body(
                main,
                new { productId = plain, countedQuantity = "x" },
                new { productId = other, countedQuantity = "1" },
                new { productId = series, countedQuantity = "y" })),
            "inventory.posting_invalid",
            HttpStatusCode.BadRequest);
        Assert.Equal(
            ["/lines/0/countedQuantity", "/lines/2/countedQuantity"],
            unread.GetProperty("errors").EnumerateObject().Select(error => error.Name).Order(StringComparer.Ordinal));

        // A save of a draft names them all too, of whatever kind, and changes nothing.
        var count = (await CreatedAsync(main, new { productId = plain, countedQuantity = "7" })).GetProperty("id").GetGuid();
        var resaved = await RefusedAsync(
            await _company.PutJsonAsync($"{Counts}/{count}/lines", new object[]
            {
                new { productId = plain, countedQuantity = "1" },
                new { productId = plain, countedQuantity = "2" },
                new { productId = Guid.CreateVersion7(), countedQuantity = "1" },
                new { productId = series, countedQuantity = "1", characteristic = "Old" },
                new { productId = other, countedQuantity = "100000000000000" },
            }),
            "inventory.posting_invalid",
            HttpStatusCode.BadRequest);

        Assert.Equal(
            [
                "2|inventory.count_twice|P-1", "3|inventory.product_not_found|", "4|catalog.characteristic_inactive|P-2",
                "5|inventory.count_too_large|P-3",
            ],
            Faults(resaved));
        // What a line's sentence needs is on that line, whether or not it is the first fault.
        var listed = resaved.GetProperty("lineFaults");
        Assert.Equal(1, listed[0].GetProperty("first").GetInt32());
        Assert.Equal("99999999999999.9999", listed[3].GetProperty("max").GetString());
        Assert.Contains("on line 1", resaved.GetProperty("title").GetString()!, StringComparison.Ordinal);
        Assert.Equal(
            ["7.0000"],
            await OwnerRowsAsync($"SELECT counted_quantity::text FROM inventory.stock_count_lines WHERE stock_count_id = '{count}'"));

        static string[] Faults(JsonElement problem) =>
        [
            .. problem.GetProperty("lineFaults").EnumerateArray().Select(fault => string.Join(
                '|',
                fault.GetProperty("line").GetInt32(),
                fault.GetProperty("code").GetString(),
                fault.TryGetProperty("productCode", out var code) ? code.GetString() : null)),
        ];
    }

    [Fact]
    public async Task Every_faulty_line_of_a_count_is_refused_at_once_and_named()
    {
        var main = await _company.CreateWarehouseAsync();
        var unnamed = await _company.CreateProductAsync();
        var switchedOff = await _company.CreateProductAsync("P-2");
        var unticked = await _company.CreateProductAsync("P-3");
        var moving = await _company.CreateProductAsync("P-4");
        var movingSeries = await _company.CreateProductAsync("P-5");
        await _company.ReceiveAsync(main, unnamed, 4m, 10.00m);
        await _company.ReceiveAsync(main, moving, 4m, 10.00m);
        await SwitchOnAsync();
        await TickAsync(unnamed);
        await TickAsync(switchedOff);
        await TickAsync(unticked);
        var old = await ValueAsync(switchedOff, "Old");
        var ag = await ValueAsync(unticked, "Ag");
        await TickAsync(movingSeries);
        var copper = await ValueAsync(movingSeries, "Cu");
        await ReceiveValueAsync(main, movingSeries, copper, "4");

        var count = (await CreatedAsync(
            main,
            new { productId = unnamed, countedQuantity = "9" },
            new { productId = switchedOff, countedQuantity = "2", characteristicId = old },
            new { productId = unticked, countedQuantity = "1", characteristicId = ag },
            new { productId = moving, countedQuantity = "4" },
            new { productId = movingSeries, countedQuantity = "4", characteristicId = copper })).GetProperty("id").GetGuid();
        var deactivated = await _company.PutJsonAsync(
            $"/api/catalog/products/{switchedOff}/characteristics/{old}", new { value = "Old", isActive = false, version = 1 });
        Assert.Equal(HttpStatusCode.OK, deactivated.StatusCode);
        await OwnerExecuteAsync($"UPDATE catalog.products SET has_characteristics = false WHERE id = '{unticked}'");
        await ReadAsync(
            await _company.PostJsonAsync(Issues, new { warehouseId = main, lines = new[] { new { productId = moving, quantity = "1" } } }),
            HttpStatusCode.Created);
        await ReadAsync(
            await _company.PostJsonAsync(Issues, new { warehouseId = main, lines = new[] { new { productId = movingSeries, quantity = "1", characteristicId = copper } } }),
            HttpStatusCode.Created);

        var refused = await RefusedAsync(await PostCountAsync(count), "inventory.characteristic_required", HttpStatusCode.BadRequest);

        Assert.Equal(
            ["/lines/0/characteristicId", "/lines/1/characteristicId", "/lines/2/characteristicId", "/lines/3/productId", "/lines/4/productId"],
            refused.GetProperty("errors").EnumerateObject().Select(error => error.Name).Order(StringComparer.Ordinal));
        Assert.Equal(
            [
                "1|inventory.characteristic_required|P-1|",
                "2|inventory.characteristic_inactive|P-2|Old",
                "3|inventory.characteristic_not_tracked|P-3|Ag",
                "4|inventory.count_moved|P-4|",
                "5|inventory.count_moved|P-5|Cu",
            ],
            refused.GetProperty("lineFaults").EnumerateArray().Select(fault => string.Join(
                '|',
                fault.GetProperty("line").GetInt32(),
                fault.GetProperty("code").GetString(),
                fault.GetProperty("productCode").GetString(),
                fault.TryGetProperty("characteristic", out var series) ? series.GetString() : null)));
        var title = refused.GetProperty("title").GetString()!;
        foreach (var named in (string[])["P-1 Widget", "P-2 Widget, Old", "P-3 Widget, Ag", "P-4 Widget", "P-5 Widget, Cu"])
        {
            Assert.Contains(named, title, StringComparison.Ordinal);
        }

        Assert.Equal(4m, await _company.StockAsync(main, unnamed));
        Assert.Empty(await AdjustedAsync(unnamed));
    }

    // A count's lines are in the order the values were made, so both orders are tried.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Goods_that_a_count_moves_from_one_value_to_another_change_no_worth(bool foundFirst)
    {
        var main = await _company.CreateWarehouseAsync();
        var product = await _company.CreateProductAsync();
        await SwitchOnAsync();
        await TickAsync(product);
        var first = await ValueAsync(product, "A");
        var second = await ValueAsync(product, "B");
        var (found, lost) = foundFirst ? (first, second) : (second, first);
        await ReceiveValueAsync(main, product, lost, "10", "1");
        await ReceiveValueAsync(main, product, lost, "10", "3");

        var mixUp = (await CreatedAsync(
            main,
            new { productId = product, countedQuantity = "0", characteristicId = lost },
            new { productId = product, countedQuantity = "20", characteristicId = found })).GetProperty("id").GetGuid();
        await ReadAsync(await PostCountAsync(mixUp), HttpStatusCode.OK);

        Assert.Equal("20|40|3", await BalanceAsync(main, product));
        Assert.Equal(["0", "0"], await CountCostsAsync(product));

        // Moved back with fifteen missing: only those fifteen change the worth, at the average of 2.00.
        var short15 = (await CreatedAsync(
            main,
            new { productId = product, countedQuantity = "0", characteristicId = found },
            new { productId = product, countedQuantity = "5", characteristicId = lost })).GetProperty("id").GetGuid();
        await ReadAsync(await PostCountAsync(short15), HttpStatusCode.OK);

        Assert.Equal("5|10|3", await BalanceAsync(main, product));
        Assert.Equal(["-30", "0", "0", "0"], await CountCostsAsync(product));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_count_between_values_of_a_balance_below_zero_changes_no_worth(bool foundFirst)
    {
        var main = await _company.CreateWarehouseAsync();
        var product = await _company.CreateProductAsync();
        await OwnerExecuteAsync(
            "INSERT INTO inventory.settings (id, tenant_id, allow_negative_stock, use_characteristics) "
            + $"VALUES ('{Guid.CreateVersion7()}', '{Tenant}', true, true)");
        await TickAsync(product);
        var first = await ValueAsync(product, "A");
        var second = await ValueAsync(product, "B");
        var third = await ValueAsync(product, "C");
        var (found, held) = foundFirst ? (first, second) : (third, second);
        var below = foundFirst ? third : first;
        await ReceiveValueAsync(main, product, held, "1", "2");
        await ReadAsync(
            await _company.PostJsonAsync(Issues, new { warehouseId = main, lines = new[] { new { productId = product, quantity = "8", characteristicId = below } } }),
            HttpStatusCode.Created);
        await ReceiveValueAsync(main, product, held, "4", "3");
        var before = await BalanceAsync(main, product);
        Assert.StartsWith("-3|", before, StringComparison.Ordinal);

        var count = (await CreatedAsync(
            main,
            new { productId = product, countedQuantity = "0", characteristicId = held },
            new { productId = product, countedQuantity = "5", characteristicId = found })).GetProperty("id").GetGuid();
        await ReadAsync(await PostCountAsync(count), HttpStatusCode.OK);

        Assert.Equal(before, await BalanceAsync(main, product));
    }

    [Fact]
    public async Task A_count_that_empties_a_product_leaves_no_worth_behind()
    {
        var main = await _company.CreateWarehouseAsync();
        var product = await _company.CreateProductAsync();
        await SwitchOnAsync();
        await TickAsync(product);
        var silver = await ValueAsync(product, "Ag");
        var black = await ValueAsync(product, "Qara");
        await ReceiveValueAsync(main, product, silver, "20000", "1");
        await ReceiveValueAsync(main, product, black, "10000", "2");

        var count = (await CreatedAsync(
            main,
            new { productId = product, countedQuantity = "0", characteristicId = silver },
            new { productId = product, countedQuantity = "0", characteristicId = black })).GetProperty("id").GetGuid();
        await ReadAsync(await PostCountAsync(count), HttpStatusCode.OK);

        Assert.Equal("0|0|2", await BalanceAsync(main, product));
    }

    private static decimal Number(JsonElement line, string name) =>
        decimal.Parse(line.GetProperty(name).GetString()!, CultureInfo.InvariantCulture);

    private static Guid ValueOf(List<string> rows) => Guid.Parse(Assert.Single(rows));

    private static object Body(Guid warehouse, params object[] lines) => new { warehouseId = warehouse, lines };

    private async Task<JsonElement> CreatedAsync(Guid warehouse, params object[] lines) =>
        await ReadAsync(await _company.PostJsonAsync(Counts, Body(warehouse, lines)), HttpStatusCode.Created);

    private async Task<JsonElement> SavedAsync(Guid count, params object[] lines) =>
        await ReadAsync(await _company.PutJsonAsync($"{Counts}/{count}/lines", lines), HttpStatusCode.OK);

    private Task<HttpResponseMessage> PostCountAsync(Guid count) => _company.PostJsonAsync($"{Counts}/{count}/post", new { });

    private async Task ReceiveValueAsync(Guid warehouse, Guid product, Guid value, string quantity, string unitCost = "10") =>
        await ReadAsync(
            await _company.PostJsonAsync(
                Receipts,
                new { warehouseId = warehouse, lines = new[] { new { productId = product, quantity, unitCost, characteristicId = value } } }),
            HttpStatusCode.Created);

    /// <summary>One balance as "quantity|total cost|last unit cost".</summary>
    private async Task<string> BalanceAsync(Guid warehouse, Guid product) =>
        Assert.Single(await OwnerRowsAsync(
            $"""
            SELECT trim_scale(quantity)::text || '|' || trim_scale(total_cost)::text || '|' || trim_scale(last_unit_cost)::text
              FROM inventory.stock_balances
             WHERE tenant_id = '{Tenant}' AND warehouse_id = '{warehouse}' AND product_id = '{product}'
            """));

    /// <summary>The costs a count booked for a product, the smallest first.</summary>
    private Task<List<string>> CountCostsAsync(Guid product) =>
        OwnerRowsAsync(
            $"""
            SELECT trim_scale(total_cost)::text FROM inventory.stock_movements
             WHERE tenant_id = '{Tenant}' AND product_id = '{product}' AND kind = 'count_adjustment'
             ORDER BY total_cost
            """);

    private static async Task<JsonElement> ReadAsync(HttpResponseMessage response, HttpStatusCode status)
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
        var problem = await ReadAsync(response, status);
        Assert.Equal(code, problem.GetProperty("code").GetString());
        return problem;
    }

    /// <summary>What the product card will set once every screen can name a value (plan 58, PR C4).</summary>
    private Task TickAsync(Guid product) =>
        OwnerExecuteAsync($"UPDATE catalog.products SET has_characteristics = true WHERE id = '{product}'");

    /// <summary>What the company's settings screen will set.</summary>
    private Task SwitchOnAsync() =>
        OwnerExecuteAsync(
            "INSERT INTO inventory.settings (id, tenant_id, allow_negative_stock, use_characteristics) "
            + $"VALUES ('{Guid.CreateVersion7()}', '{Tenant}', false, true) ON CONFLICT (tenant_id) DO UPDATE SET use_characteristics = true");

    private async Task<Guid> ValueAsync(Guid product, string value)
    {
        var created = await _company.PostJsonAsync($"/api/catalog/products/{product}/characteristics", new { value });
        return (await ReadAsync(created, HttpStatusCode.Created)).GetProperty("id").GetGuid();
    }

    /// <summary>The parts of one balance as "value|quantity", "-" for goods without one, ordered by the value.</summary>
    private Task<List<string>> PartsAsync(Guid warehouse, Guid product) =>
        OwnerRowsAsync(
            $"""
            SELECT coalesce(value.value, '-') || '|' || trim_scale(part.quantity)::text
              FROM inventory.stock_balance_parts AS part
              LEFT JOIN catalog.product_characteristics AS value ON value.id = part.characteristic_id
             WHERE part.tenant_id = '{Tenant}' AND part.warehouse_id = '{warehouse}' AND part.product_id = '{product}'
             ORDER BY value.value COLLATE "C" NULLS FIRST
            """);

    /// <summary>The count adjustments of a product as "value|quantity", ordered by the value.</summary>
    private Task<List<string>> AdjustedAsync(Guid product) =>
        OwnerRowsAsync(
            $"""
            SELECT coalesce(value.value, '-') || '|' || trim_scale(movement.quantity)::text
              FROM inventory.stock_movements AS movement
              LEFT JOIN catalog.product_characteristics AS value ON value.id = movement.characteristic_id
             WHERE movement.tenant_id = '{Tenant}' AND movement.product_id = '{product}' AND movement.kind = 'count_adjustment'
             ORDER BY value.value COLLATE "C" NULLS FIRST
            """);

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
