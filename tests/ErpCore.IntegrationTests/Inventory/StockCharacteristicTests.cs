using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ErpCore.IntegrationTests.Auth;
using ErpCore.IntegrationTests.Sales;
using Npgsql;

namespace ErpCore.IntegrationTests.Inventory;

/// <summary>
/// The characteristic (a series, say) in the stock core (plan 58, part B, PR C2): the parts of a balance by value, the lines that name
/// one, and a value that is held. No route ticks a product or switches the company on yet, so these tests do both in the database.
/// </summary>
public sealed class StockCharacteristicTests(PostgresFixture postgres, SharedHost host)
    : IAsyncLifetime, IClassFixture<SharedHost>, IClassFixture<PostgresFixture>
{
    private const string Issues = "/api/inventory/issues";

    private const string Transfers = "/api/inventory/transfers";

    private const string Receipts = "/api/inventory/receipts";

    private const string Opening = "/api/inventory/opening-stock";

    private BffHarness _harness = null!;

    private SalesHarness _company = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private Guid Tenant => _company.Tenant.Value;

    public async ValueTask InitializeAsync()
    {
        _harness = await host.EnsureStartedAsync(postgres);
        _company = SalesHarness.OnHost(_harness, "series");
        await _company.InitializeAsync();
    }

    public async ValueTask DisposeAsync() => await _company.DisposeAsync();

    [Fact]
    public async Task With_the_switch_off_a_ticked_product_takes_the_old_bodies_and_gets_no_part()
    {
        var main = await _company.CreateWarehouseAsync();
        var second = await _company.CreateWarehouseAsync("SECOND");
        var product = await _company.CreateProductAsync();
        await TickAsync(product);

        var received = await PostedAsync(Receipts, new { warehouseId = main, lines = new[] { new { productId = product, quantity = "10", unitCost = "10" } } });
        var issued = await PostedAsync(Issues, new { warehouseId = main, lines = new[] { new { productId = product, quantity = "2" } } });
        var moved = await PostedAsync(Transfers, new { warehouseId = main, targetWarehouseId = second, lines = new[] { new { productId = product, quantity = "3" } } });

        foreach (var answer in (JsonElement[])[received, issued, moved, await DocumentAsync(issued), await MovementsAsync(product)])
        {
            Assert.DoesNotContain("characteristicId", answer.GetRawText(), StringComparison.Ordinal);
        }

        Assert.Empty(await OwnerRowsAsync($"SELECT id::text FROM inventory.stock_balance_parts WHERE tenant_id = '{Tenant}'"));

        var named = await RefusedAsync(Issues, Take(main, (product, "1", Guid.CreateVersion7())), "inventory.characteristics_off");
        Assert.True(named.GetProperty("errors").TryGetProperty("/lines/0/characteristicId", out _), named.GetRawText());
        var typed = await RefusedAsync(Receipts, Typed(main, (product, "1", "Ag")), "inventory.characteristics_off");
        Assert.True(typed.GetProperty("errors").TryGetProperty("/lines/0/characteristic", out _), typed.GetRawText());
        Assert.Equal(5m, await _company.StockAsync(main, product));
    }

    [Fact]
    public async Task The_parts_follow_the_value_through_every_posting()
    {
        var main = await _company.CreateWarehouseAsync();
        var second = await _company.CreateWarehouseAsync("SECOND");
        var product = await _company.CreateProductAsync();
        var plain = await _company.CreateProductAsync("P-2");

        // Received before the company kept series: these pieces stay without one.
        await _company.ReceiveAsync(main, product, 4m, 10.00m);
        await SwitchOnAsync();
        await TickAsync(product);
        Assert.Empty(await OwnerRowsAsync($"SELECT id::text FROM inventory.stock_balance_parts WHERE tenant_id = '{Tenant}'"));
        await _company.ReceiveAsync(main, plain, 1m, 1.00m);
        Assert.Empty(await OwnerRowsAsync($"SELECT id::text FROM inventory.stock_balance_parts WHERE tenant_id = '{Tenant}'"));

        var received = await PostedAsync(Receipts, Typed(main, (product, "10", "Ag")));
        var silver = Assert.Single(received.GetProperty("movements").EnumerateArray()).GetProperty("characteristicId").GetGuid();
        Assert.Equal(["-|4", "Ag|10"], await PartsAsync(main, product));

        // The same value by its id and by its text in other letters.
        await PostedAsync(Receipts, new { warehouseId = main, lines = new[] { new { productId = product, quantity = "1", unitCost = "10", characteristicId = silver } } });
        await PostedAsync(Receipts, Typed(main, (product, "1", "ag")));
        Assert.Equal(["-|4", "Ag|12"], await PartsAsync(main, product));

        var issued = await PostedAsync(Issues, Take(main, (product, "2", silver)));
        Assert.Equal(["-|4", "Ag|10"], await PartsAsync(main, product));
        var movement = Assert.Single(issued.GetProperty("movements").EnumerateArray());
        Assert.Equal(silver, movement.GetProperty("characteristicId").GetGuid());
        var line = Assert.Single((await DocumentAsync(issued)).GetProperty("lines").EnumerateArray());
        Assert.Equal(silver, line.GetProperty("characteristicId").GetGuid());
        Assert.Contains(silver.ToString(), (await MovementsAsync(product)).GetRawText(), StringComparison.Ordinal);

        var moved = await PostedAsync(Transfers, Transfer(main, second, (product, "3", silver)));
        Assert.All(moved.GetProperty("movements").EnumerateArray(), entry => Assert.Equal(silver, entry.GetProperty("characteristicId").GetGuid()));
        Assert.Equal(["-|4", "Ag|7"], await PartsAsync(main, product));
        Assert.Equal(["-|0", "Ag|3"], await PartsAsync(second, product));

        Assert.Equal(11m, await _company.StockAsync(main, product));
        Assert.Equal(3m, await _company.StockAsync(second, product));
        var check = (await ReconciliationAsync()).GetProperty("partsCheck");
        Assert.True(check.GetProperty("matches").GetBoolean(), check.GetRawText());
    }

    [Fact]
    public async Task A_value_is_not_taken_beyond_what_it_holds_though_the_product_has_more()
    {
        var main = await _company.CreateWarehouseAsync();
        var product = await _company.CreateProductAsync();
        await SwitchOnAsync();
        await TickAsync(product);
        var silver = await ValueAsync(product, "Ag");
        var black = await ValueAsync(product, "Qara");
        await PostedAsync(Receipts, Named(main, (product, "1", silver), (product, "9", black)));

        var refused = await RefusedAsync(Issues, Take(main, (product, "2", silver)), "inventory.insufficient_stock");

        Assert.Equal("1", refused.GetProperty("available").GetString());
        Assert.Equal(silver, refused.GetProperty("characteristicId").GetGuid());
        Assert.Equal("Ag", refused.GetProperty("characteristic").GetString());
        Assert.Contains("(Ag)", refused.GetProperty("title").GetString(), StringComparison.Ordinal);
        Assert.Equal(["-|0", "Ag|1", "Qara|9"], await PartsAsync(main, product));
        Assert.Equal(10m, await _company.StockAsync(main, product));
    }

    [Fact]
    public async Task Parallel_issues_of_the_last_of_a_value_let_one_through()
    {
        var main = await _company.CreateWarehouseAsync();
        var product = await _company.CreateProductAsync();
        await SwitchOnAsync();
        await TickAsync(product);
        var silver = await ValueAsync(product, "Ag");
        var black = await ValueAsync(product, "Qara");
        await PostedAsync(Receipts, Named(main, (product, "1", silver), (product, "8", black)));

        // Both wait behind the balance row, then go: without that lock both would read the one piece.
        await using var holder = await OwnerAsync();
        await using var transaction = await holder.BeginTransactionAsync(Ct);
        await TestDatabase.ExecuteAsync(
            holder,
            $"SELECT 1 FROM inventory.stock_balances WHERE warehouse_id = '{main}' AND product_id = '{product}' FOR UPDATE",
            Ct);
        var running = Enumerable.Range(0, 2)
            .Select(_ => Task.Run(() => _company.PostJsonAsync(Issues, Take(main, (product, "1", silver))), Ct))
            .ToArray();
        await using var watcher = await OwnerAsync();
        await Eventually.UntilAsync(
            async ct =>
            {
                Assert.DoesNotContain(running, task => task.IsCompleted);
                await using var command = new NpgsqlCommand(
                    "SELECT count(*) FROM pg_stat_activity WHERE datname = current_database() AND cardinality(pg_blocking_pids(pid)) > 0",
                    watcher);
                return (long)(await command.ExecuteScalarAsync(ct))!;
            },
            waiting => waiting >= 2,
            "both issues waiting for the balance lock",
            Ct,
            TestTimeouts.Scaled(TimeSpan.FromSeconds(15)),
            describe: waiting => $"waiting backends={waiting}");
        await transaction.CommitAsync(Ct);
        var issues = await Task.WhenAll(running);

        Assert.Single(issues, issue => issue.StatusCode == HttpStatusCode.Created);
        Assert.Single(issues, issue => issue.StatusCode == HttpStatusCode.Conflict);
        Assert.Equal(["-|0", "Ag|0", "Qara|8"], await PartsAsync(main, product));
    }

    [Fact]
    public async Task A_line_names_a_value_of_its_own_product_exactly_when_the_product_tracks_one()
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
        await using var other = SalesHarness.OnHost(_harness, "series-other");
        await other.InitializeAsync();
        var theirProduct = await other.CreateProductAsync();
        await OwnerExecuteAsync($"UPDATE catalog.products SET has_characteristics = true WHERE id = '{theirProduct}'");
        var theirs = await ValueAsync(other, theirProduct, "Ag");
        await PostedAsync(Receipts, Named(main, (product, "5", silver)));

        await RefusedAsync(Issues, Take(main, (product, "1", null)), "inventory.characteristic_required", HttpStatusCode.BadRequest);
        await RefusedAsync(Issues, Take(main, (plain, "1", silver)), "inventory.characteristic_not_tracked", HttpStatusCode.BadRequest);
        await RefusedAsync(Receipts, Typed(main, (plain, "1", "Ag")), "inventory.characteristic_not_tracked", HttpStatusCode.BadRequest);
        foreach (var foreign in (Guid[])[siblings, theirs, Guid.CreateVersion7()])
        {
            var refused = await RefusedAsync(Issues, Take(main, (product, "1", foreign)), "inventory.characteristic_not_found", HttpStatusCode.NotFound);
            Assert.True(refused.GetProperty("errors").TryGetProperty("/lines/0/characteristicId", out _), refused.GetRawText());
        }

        await RefusedAsync(
            Receipts,
            new { warehouseId = main, lines = new[] { new { productId = product, quantity = "1", unitCost = "10", characteristicId = silver, characteristic = "Ag" } } },
            "inventory.posting_invalid",
            HttpStatusCode.BadRequest);

        // A deactivated value is received no more. The product's other value holds nothing, so it may be deactivated.
        var old = await ValueAsync(product, "Old");
        Assert.Equal(HttpStatusCode.OK, (await DeactivateAsync(product, old, "Old")).StatusCode);
        await RefusedAsync(Receipts, Named(main, (product, "1", old)), "inventory.characteristic_inactive");

        Assert.Equal(["-|0", "Ag|5"], await PartsAsync(main, product));
        Assert.Equal(5m, await _company.StockAsync(main, product));
    }

    [Fact]
    public async Task Two_values_of_one_product_are_two_lines_and_two_movements()
    {
        var main = await _company.CreateWarehouseAsync();
        var product = await _company.CreateProductAsync();
        await SwitchOnAsync();
        await TickAsync(product);

        var received = await PostedAsync(Receipts, Typed(main, (product, "2", "Ag"), (product, "3", "Qara")));

        var movements = received.GetProperty("movements").EnumerateArray().ToList();
        Assert.Equal(2, movements.Count);
        Assert.NotEqual(movements[0].GetProperty("characteristicId").GetGuid(), movements[1].GetProperty("characteristicId").GetGuid());
        Assert.Equal(["-|0", "Ag|2", "Qara|3"], await PartsAsync(main, product));
        Assert.Equal(2, (await DocumentAsync(received)).GetProperty("lines").GetArrayLength());
    }

    [Fact]
    public async Task One_part_holds_the_goods_of_no_value_and_New()
    {
        var main = await _company.CreateWarehouseAsync();
        var product = await _company.CreateProductAsync();
        await SwitchOnAsync();
        await TickAsync(product);
        await PostedAsync(Receipts, Typed(main, (product, "1", "Ag")));

        var twice = await Assert.ThrowsAsync<PostgresException>(() => OwnerExecuteAsync(
            "INSERT INTO inventory.stock_balance_parts (id, tenant_id, warehouse_id, product_id, state_id, quantity) "
            + $"VALUES ('{Guid.CreateVersion7()}', '{Tenant}', '{main}', '{product}', '{Tenant}', 1)"));

        Assert.Equal(PostgresErrorCodes.UniqueViolation, twice.SqlState);
    }

    [Fact]
    public async Task A_value_in_stock_or_on_the_way_is_not_deactivated_and_arrives_under_its_value()
    {
        var main = await _company.CreateWarehouseAsync();
        var second = await _company.CreateWarehouseAsync("SECOND");
        var product = await _company.CreateProductAsync();
        await SwitchOnAsync();
        await TickAsync(product);
        var silver = await ValueAsync(product, "Ag");
        await PostedAsync(Receipts, Named(main, (product, "3", silver)));
        await OwnerExecuteAsync($"UPDATE inventory.settings SET require_transfer_receipt = true WHERE tenant_id = '{Tenant}'");

        var held = await DeactivateAsync(product, silver, "Ag");
        Assert.Equal(HttpStatusCode.Conflict, held.StatusCode);
        Assert.Equal("catalog.characteristic_in_stock", await SalesHarness.CodeOf(held));

        var sent = await PostedAsync(Transfers, Transfer(main, second, (product, "3", silver)));
        var document = sent.GetProperty("documentId").GetGuid();
        Assert.Equal(["-|0", "Ag|0"], await PartsAsync(main, product));
        Assert.Empty(await PartsAsync(second, product));
        var onTheWay = await DeactivateAsync(product, silver, "Ag");
        Assert.Equal("catalog.characteristic_in_stock", await SalesHarness.CodeOf(onTheWay));

        var line = new { lineNo = 1, good = "3", damagedIn = (string?)null, damagedBack = (string?)null, extra = (string?)null };
        var renamed = await BffHarness.PostJsonAsync(
            _company.Client,
            $"/api/inventory/documents/{document}/receipts",
            new { lines = new[] { new { lineNo = 1, good = "3", characteristicId = silver } } },
            new Dictionary<string, string> { ["Idempotency-Key"] = Guid.NewGuid().ToString() });
        Assert.Equal(HttpStatusCode.BadRequest, renamed.StatusCode);
        Assert.Equal("inventory.request_invalid", await SalesHarness.CodeOf(renamed));

        var received = await BffHarness.PostJsonAsync(
            _company.Client,
            $"/api/inventory/documents/{document}/receipts",
            new { lines = new[] { line }, wrongItems = (object[]?)null },
            new Dictionary<string, string> { ["Idempotency-Key"] = Guid.NewGuid().ToString() });
        Assert.True(received.StatusCode == HttpStatusCode.OK, await received.Content.ReadAsStringAsync(Ct));
        Assert.Equal(["-|0", "Ag|3"], await PartsAsync(second, product));

        await PostedAsync(Issues, Take(second, (product, "3", silver)));
        Assert.Equal(HttpStatusCode.OK, (await DeactivateAsync(product, silver, "Ag")).StatusCode);
    }

    [Fact]
    public async Task An_opening_and_its_cancel_write_the_value_s_part()
    {
        // Opening stock is offered in Azerbaijan and Ukraine only.
        await _company.DisposeAsync();
        _company = SalesHarness.OnHost(_harness, "series-opening", "AZ", "AZN", taxId: null);
        await _company.InitializeAsync();
        var main = await _company.CreateWarehouseAsync();
        var product = await _company.CreateProductAsync(vatRate: "18");
        await SwitchOnAsync();
        await TickAsync(product);

        var opened = await PostedAsync(Opening, new
        {
            warehouseId = main,
            asOf = _company.Today,
            lines = new[]
            {
                new { productId = product, quantity = "10", unitCost = "10", characteristic = "Ag" },
                new { productId = product, quantity = "4", unitCost = "10", characteristic = "Qara" },
            },
        });
        Assert.Equal(["-|0", "Ag|10", "Qara|4"], await PartsAsync(main, product));

        var cancelled = await _company.PostJsonAsync($"{Opening}/{opened.GetProperty("documentId").GetGuid()}/cancel", new { });

        Assert.True(cancelled.StatusCode == HttpStatusCode.OK, await cancelled.Content.ReadAsStringAsync(Ct));
        Assert.Equal(["-|0", "Ag|0", "Qara|0"], await PartsAsync(main, product));
        Assert.Equal(0m, await _company.StockAsync(main, product));
        Assert.Equal(
            ["opening_cancel|Ag|-10", "opening_cancel|Qara|-4"],
            await OwnerRowsAsync(
                $"""
                SELECT movement.kind || '|' || value.value || '|' || trim_scale(movement.quantity)::text
                  FROM inventory.stock_movements AS movement
                  JOIN catalog.product_characteristics AS value ON value.id = movement.characteristic_id
                 WHERE movement.tenant_id = '{Tenant}' AND movement.quantity < 0
                 ORDER BY 1
                """));
    }

    private static object Take(Guid warehouse, params (Guid Product, string Quantity, Guid? Value)[] lines) =>
        new { warehouseId = warehouse, lines = lines.Select(line => new { productId = line.Product, quantity = line.Quantity, characteristicId = line.Value }).ToArray() };

    private static object Transfer(Guid warehouse, Guid target, params (Guid Product, string Quantity, Guid? Value)[] lines) =>
        new
        {
            warehouseId = warehouse,
            targetWarehouseId = target,
            lines = lines.Select(line => new { productId = line.Product, quantity = line.Quantity, characteristicId = line.Value }).ToArray(),
        };

    private static object Named(Guid warehouse, params (Guid Product, string Quantity, Guid Value)[] lines) =>
        new
        {
            warehouseId = warehouse,
            lines = lines.Select(line => new { productId = line.Product, quantity = line.Quantity, unitCost = "10", characteristicId = line.Value }).ToArray(),
        };

    private static object Typed(Guid warehouse, params (Guid Product, string Quantity, string Value)[] lines) =>
        new
        {
            warehouseId = warehouse,
            lines = lines.Select(line => new { productId = line.Product, quantity = line.Quantity, unitCost = "10", characteristic = line.Value }).ToArray(),
        };

    private async Task<JsonElement> PostedAsync(string path, object body)
    {
        var response = await _company.PostJsonAsync(path, body);
        var answer = await response.Content.ReadAsStringAsync(Ct);
        Assert.True(response.StatusCode == HttpStatusCode.Created, $"{path}: {(int)response.StatusCode} {answer}");
        return JsonDocument.Parse(answer).RootElement.Clone();
    }

    private async Task<JsonElement> RefusedAsync(string path, object body, string code, HttpStatusCode status = HttpStatusCode.Conflict)
    {
        var response = await _company.PostJsonAsync(path, body);
        var answer = await response.Content.ReadAsStringAsync(Ct);
        Assert.True(response.StatusCode == status, $"{path}: {(int)response.StatusCode} {answer}");
        var problem = JsonDocument.Parse(answer).RootElement.Clone();
        Assert.Equal(code, problem.GetProperty("code").GetString());
        return problem;
    }

    private async Task<JsonElement> ReadAsync(string path) => await _company.Client.GetFromJsonAsync<JsonElement>(path, Ct);

    private Task<JsonElement> DocumentAsync(JsonElement posted) =>
        ReadAsync($"/api/inventory/documents/{posted.GetProperty("documentId").GetGuid()}");

    private Task<JsonElement> MovementsAsync(Guid product) => ReadAsync($"/api/inventory/movements?productId={product}");

    private async Task<JsonElement> ReconciliationAsync() => (await ReadAsync("/api/reporting/stock")).GetProperty("reconciliation");

    /// <summary>What the product card will set once every screen can name a value (plan 58, PR C4).</summary>
    private Task TickAsync(Guid product) =>
        OwnerExecuteAsync($"UPDATE catalog.products SET has_characteristics = true WHERE id = '{product}'");

    /// <summary>What the company's settings screen will set.</summary>
    private Task SwitchOnAsync() =>
        OwnerExecuteAsync(
            "INSERT INTO inventory.settings (id, tenant_id, allow_negative_stock, use_characteristics) "
            + $"VALUES ('{Guid.CreateVersion7()}', '{Tenant}', false, true) ON CONFLICT (tenant_id) DO UPDATE SET use_characteristics = true");

    private Task<Guid> ValueAsync(Guid product, string value) => ValueAsync(_company, product, value);

    private static async Task<Guid> ValueAsync(SalesHarness company, Guid product, string value)
    {
        var created = await company.PostJsonAsync($"/api/catalog/products/{product}/characteristics", new { value });
        Assert.True(created.StatusCode == HttpStatusCode.Created, await created.Content.ReadAsStringAsync(Ct));
        return (await created.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();
    }

    private Task<HttpResponseMessage> DeactivateAsync(Guid product, Guid value, string text) =>
        _company.PutJsonAsync($"/api/catalog/products/{product}/characteristics/{value}", new { value = text, isActive = false, version = 1 });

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

    private Task<NpgsqlConnection> OwnerAsync() => TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);

    private async Task<List<string>> OwnerRowsAsync(string sql)
    {
        await using var owner = await OwnerAsync();
        return await TestDatabase.StringsAsync(owner, sql, Ct);
    }

    private async Task OwnerExecuteAsync(string sql)
    {
        await using var owner = await OwnerAsync();
        await TestDatabase.ExecuteAsync(owner, sql, Ct);
    }
}
