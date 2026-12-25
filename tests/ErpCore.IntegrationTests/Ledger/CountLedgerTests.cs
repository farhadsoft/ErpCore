using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ErpCore.IntegrationTests.Auth;
using ErpCore.IntegrationTests.Sales;
using ErpCore.Modules.Inventory.Contracts;
using ErpCore.SharedKernel;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Wolverine;

namespace ErpCore.IntegrationTests.Ledger;

/// <summary>
/// A count difference reaches the journal (GH #42): the stock report reconciles with the ledger after a surplus and a shortage, a
/// refused one is retried on the count's own date, and a count from before counts were posted is reported as not in the journal.
/// The host's clock stands at 23:59 company time today, so two minutes later is another date. Today is the company's date, not UTC's:
/// with UTC's, the clock is behind the real one between 23:00 and 00:00 UTC and sign-in is refused.
/// </summary>
public sealed class CountLedgerTests(PostgresFixture postgres) : IAsyncLifetime, IClassFixture<PostgresFixture>
{
    private const string SourceType = "inventory.movement";

    private static readonly DateOnly Today = CompanyTime.Today(DateTimeOffset.UtcNow, "Europe/Warsaw");

    private BffHarness _host = null!;

    private SalesHarness _sales = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _host = new BffHarness(postgres, now: CompanyTime.StartOfDayUtc(Today.AddDays(1), "Europe/Warsaw").AddMinutes(-1));
        await _host.InitializeAsync();
        _sales = SalesHarness.OnHost(_host, "count-ledger");
        await _sales.InitializeAsync();
    }

    public async ValueTask DisposeAsync()
    {
        await _sales.DisposeAsync();
        await _host.DisposeAsync();
    }

    [Fact]
    public async Task A_surplus_and_a_shortage_each_post_one_entry_and_the_stock_reconciles()
    {
        var warehouse = await _sales.CreateWarehouseAsync();
        var first = await _sales.CreateProductAsync("P-1");
        var second = await _sales.CreateProductAsync("P-2");
        await _sales.TrackedAsync(() => _sales.ReceiveAsync(warehouse, first, 10m, 2.50m));
        await _sales.TrackedAsync(() => _sales.ReceiveAsync(warehouse, second, 10m, 1.60m));

        var surplus = await CountAsync(warehouse, first, 13m);
        Assert.Equal(new() { ["330"] = 7.50m, ["760"] = -7.50m }, await EntryAsync(surplus.MovementId, Today));
        await AssertReconciledAsync(Today);

        var shortage = await CountAsync(warehouse, second, 8m);
        Assert.Equal(new() { ["761"] = 3.20m, ["330"] = -3.20m }, await EntryAsync(shortage.MovementId, Today));
        await AssertReconciledAsync(Today);
    }

    // Register 147: goods that only changed their series were neither lost nor found, and a product's difference is one entry.
    [Fact]
    public async Task A_count_between_two_series_books_only_the_difference_of_the_product()
    {
        var warehouse = await _sales.CreateWarehouseAsync();
        var product = await _sales.CreateProductAsync("P-1");
        await ExecuteAsOwnerAsync(
            "INSERT INTO inventory.settings (id, tenant_id, allow_negative_stock, use_characteristics) "
            + "VALUES (gen_random_uuid(), @tenant, false, true) ON CONFLICT (tenant_id) DO UPDATE SET use_characteristics = true");
        await ExecuteAsOwnerAsync(
            "UPDATE catalog.products SET has_characteristics = true WHERE tenant_id = @tenant AND id = @product",
            ("product", product));
        var wrong = await SeriesAsync(product, "A");
        var right = await SeriesAsync(product, "B");
        await _sales.TrackedAsync(async () =>
        {
            var received = await _sales.PostJsonAsync(
                "/api/inventory/receipts",
                new { warehouseId = warehouse, lines = new[] { new { productId = product, quantity = "20", unitCost = "2", characteristicId = wrong } } });
            Assert.Equal(HttpStatusCode.Created, received.StatusCode);
        });

        // A roll entered under the wrong series: 20 move from A to B.
        var moved = await CountSeriesAsync(warehouse, product, (wrong, "0"), (right, "20"));

        Assert.Equal(2, moved.Count);
        foreach (var movement in moved)
        {
            Assert.Empty(await EntriesAsync(movement.MovementId));
        }

        await AssertReconciledAsync(Today);

        // Back, and five more than the books say: one gain of those five.
        var found = await CountSeriesAsync(warehouse, product, (wrong, "25"), (right, "0"));

        var carrier = Assert.Single(found, movement => movement.TotalCost.Amount != 0m);
        Assert.Equal(new() { ["330"] = 10.00m, ["760"] = -10.00m }, await EntryAsync(carrier.MovementId, Today));
        Assert.Empty(await EntriesAsync(Assert.Single(found, movement => movement != carrier).MovementId));
        await AssertReconciledAsync(Today);
    }

    /// <summary>A count of one product's series, posted: the movements it wrote.</summary>
    private async Task<List<StockMoved>> CountSeriesAsync(Guid warehouse, Guid product, params (Guid Series, string Counted)[] lines)
    {
        var created = await _sales.PostJsonAsync(
            "/api/inventory/counts",
            new
            {
                warehouseId = warehouse,
                lines = lines.Select(line => new { productId = product, countedQuantity = line.Counted, characteristicId = line.Series }),
            });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var count = (await created.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();

        var tracked = await _sales.TrackedAsync(async () =>
            Assert.Equal(HttpStatusCode.OK, (await _sales.PostJsonAsync($"/api/inventory/counts/{count}/post", new { })).StatusCode));

        return [.. tracked.Executed.MessagesOf<StockMoved>().Where(message => message.Kind == StockMovementKinds.CountAdjustment)];
    }

    [Fact]
    public async Task A_refused_count_is_retried_on_the_counts_date_and_a_second_delivery_adds_nothing()
    {
        var warehouse = await _sales.CreateWarehouseAsync();
        var product = await _sales.CreateProductAsync("P-1");
        await _sales.TrackedAsync(() => _sales.ReceiveAsync(warehouse, product, 10m, 2.50m));
        await ExecuteAsOwnerAsync(
            "DELETE FROM ledger.account_roles WHERE tenant_id = @tenant AND role IN ('stock_count_gain', 'stock_count_loss')");

        var count = await CountAsync(warehouse, product, 13m);

        var failure = Assert.Single(await FailuresAsync());
        Assert.Equal("ledger.role_unmapped", failure.GetProperty("errorCode").GetString());
        Assert.Equal(SourceType, failure.GetProperty("sourceType").GetString());
        Assert.Equal(count.MovementId, failure.GetProperty("sourceEventId").GetGuid());
        Assert.Empty(await EntriesAsync(count.MovementId));
        var refused = (await ReadReportAsync(Today)).GetProperty("reconciliation");
        Assert.Equal(0, refused.GetProperty("pendingPostings").GetInt32());
        Assert.Equal(0m, Amount(refused, "notPostedToLedger"));

        foreach (var (role, account) in new[] { ("stock_count_gain", "760"), ("stock_count_loss", "761") })
        {
            var mapped = await _sales.PutJsonAsync($"/api/ledger/roles/{role}", new { accountCode = account });
            Assert.Equal(HttpStatusCode.OK, mapped.StatusCode);
        }

        _host.Clock.Advance(TimeSpan.FromMinutes(2));
        var retry = $"/api/ledger/posting-failures/{failure.GetProperty("id").GetGuid()}/retry";
        var retried = await _sales.PostJsonAsync(retry, new { });
        Assert.True(retried.IsSuccessStatusCode, await retried.Content.ReadAsStringAsync(Ct));
        Assert.Equal(new() { ["330"] = 7.50m, ["760"] = -7.50m }, await EntryAsync(count.MovementId, Today));
        await AssertReconciledAsync(Today.AddDays(1));

        var again = await _sales.PostJsonAsync(retry, new { });
        Assert.True(again.IsSuccessStatusCode, await again.Content.ReadAsStringAsync(Ct));
        await using (var scope = _host.Factory.Services.CreateAsyncScope())
        {
            var delivered = await scope.ServiceProvider.GetRequiredService<IMessageBus>().InvokeAsync<Result>(count, Ct);
            Assert.True(delivered.IsSuccess, delivered.Error?.Message);
        }

        Assert.Equal(new() { ["330"] = 7.50m, ["760"] = -7.50m }, await EntryAsync(count.MovementId, Today));
        Assert.Empty(await FailuresAsync());
    }

    [Fact]
    public async Task A_count_recorded_before_counts_were_posted_is_not_in_the_journal()
    {
        var warehouse = await _sales.CreateWarehouseAsync();
        var product = await _sales.CreateProductAsync("P-1");
        await _sales.TrackedAsync(() => _sales.ReceiveAsync(warehouse, product, 10m, 2.50m));

        // As the earlier version left it: the movement is there, and no message ever reached the ledger. Only the owner connection can
        // write a movement without its document.
        await ExecuteAsOwnerAsync(
            """
            SET session_replication_role = replica;
            INSERT INTO inventory.stock_movements
              (id, tenant_id, document_id, line_no, kind, warehouse_id, product_id, quantity, unit_cost, total_cost, occurred_at, movement_date)
            VALUES (gen_random_uuid(), @tenant, gen_random_uuid(), 1, 'count_adjustment', @warehouse, @product, 2, 2.50, 5.00, @at, @date)
            """,
            ("warehouse", warehouse),
            ("product", product),
            ("at", _host.Clock.UtcNow.AddDays(-1)),
            ("date", Today.AddDays(-1)));

        var reconciliation = (await ReadReportAsync(Today)).GetProperty("reconciliation");

        Assert.False(reconciliation.GetProperty("matches").GetBoolean());
        Assert.Equal(5.00m, Amount(reconciliation, "difference"));
        Assert.Equal(5.00m, Amount(reconciliation, "notPostedToLedger"));
        Assert.Equal(0, reconciliation.GetProperty("pendingPostings").GetInt32());
    }

    /// <summary>Counts one product and returns the adjustment the ledger handled; the tracked session ends after it ran.</summary>
    private async Task<StockMoved> CountAsync(Guid warehouse, Guid product, decimal counted)
    {
        var created = await _sales.PostJsonAsync(
            "/api/inventory/counts",
            new { warehouseId = warehouse, lines = new[] { new { productId = product, countedQuantity = SalesHarness.Text(counted) } } });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var id = (await created.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();

        HttpResponseMessage? posted = null;
        var tracked = await _sales.TrackedAsync(async () => posted = await _sales.PostJsonAsync($"/api/inventory/counts/{id}/post", new { }));
        Assert.Equal(HttpStatusCode.OK, posted!.StatusCode);
        return Assert.Single(tracked.Executed.MessagesOf<StockMoved>(), moved => moved.Kind == StockMovementKinds.CountAdjustment);
    }

    private async Task<Guid> SeriesAsync(Guid product, string value)
    {
        var created = await _sales.PostJsonAsync($"/api/catalog/products/{product}/characteristics", new { value });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        return (await created.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();
    }

    private async Task<JsonElement> ReadReportAsync(DateOnly asOf) =>
        await _sales.Client.GetFromJsonAsync<JsonElement>($"/api/reporting/stock?asOf={asOf:yyyy-MM-dd}", Ct);

    private async Task AssertReconciledAsync(DateOnly asOf)
    {
        var reconciliation = (await ReadReportAsync(asOf)).GetProperty("reconciliation");
        Assert.True(reconciliation.GetProperty("matches").GetBoolean(), reconciliation.GetRawText());
        Assert.Equal(0, reconciliation.GetProperty("pendingPostings").GetInt32());
        Assert.Equal(0m, Amount(reconciliation, "notPostedToLedger"));
    }

    private async Task<List<JsonElement>> FailuresAsync() =>
        [.. (await _sales.Client.GetFromJsonAsync<JsonElement>("/api/ledger/posting-failures?unresolved=true", Ct)).EnumerateArray()];

    /// <summary>The one entry of a movement as debit minus credit per account, on the expected date.</summary>
    private async Task<Dictionary<string, decimal>> EntryAsync(Guid movement, DateOnly date)
    {
        var entry = Assert.Single(await EntriesAsync(movement));
        Assert.Equal(date, entry.Date);
        return entry.Lines;
    }

    private async Task<List<(DateOnly Date, Dictionary<string, decimal> Lines)>> EntriesAsync(Guid movement)
    {
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        await using var command = new NpgsqlCommand(
            """
            SELECT e.id, e.date, l.account_code, l.debit - l.credit
              FROM ledger.journal_entries e JOIN ledger.journal_lines l ON l.entry_id = e.id
             WHERE e.tenant_id = @tenant AND e.source_type = @type AND e.source_event_id = @event
            """,
            owner);
        command.Parameters.AddWithValue("tenant", _sales.Tenant.Value);
        command.Parameters.AddWithValue("type", SourceType);
        command.Parameters.AddWithValue("event", movement);

        var entries = new Dictionary<Guid, (DateOnly, Dictionary<string, decimal>)>();
        await using var reader = await command.ExecuteReaderAsync(Ct);
        while (await reader.ReadAsync(Ct))
        {
            if (!entries.TryGetValue(reader.GetGuid(0), out var entry))
            {
                entries.Add(reader.GetGuid(0), entry = (reader.GetFieldValue<DateOnly>(1), new(StringComparer.Ordinal)));
            }

            entry.Item2.Add(reader.GetString(2), reader.GetDecimal(3));
        }

        return [.. entries.Values];
    }

    private async Task ExecuteAsOwnerAsync(string sql, params (string Name, object Value)[] parameters)
    {
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        await using var command = new NpgsqlCommand(sql, owner);
        command.Parameters.AddWithValue("tenant", _sales.Tenant.Value);
        foreach (var (name, value) in parameters)
        {
            command.Parameters.AddWithValue(name, value);
        }

        Assert.True(await command.ExecuteNonQueryAsync(Ct) > 0, "the statement changed no row");
    }

    private static decimal Amount(JsonElement element, string name) =>
        decimal.Parse(element.GetProperty(name).GetString()!, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture);
}
