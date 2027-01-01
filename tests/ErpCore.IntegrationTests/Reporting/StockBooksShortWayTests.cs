using System.Globalization;
using System.Net;
using System.Text.Json;
using ErpCore.Infrastructure.Tenancy;
using ErpCore.IntegrationTests.Auth;
using ErpCore.IntegrationTests.Sales;
using ErpCore.Modules.Identity.Contracts;
using ErpCore.Modules.Ledger.Contracts;
using ErpCore.Modules.Ledger.Infrastructure;
using ErpCore.Modules.Reporting.Application;
using ErpCore.Modules.Reporting.Infrastructure;
using ErpCore.SharedKernel;
using Microsoft.Extensions.DependencyInjection;

namespace ErpCore.IntegrationTests.Reporting;

/// <summary>
/// The stock's comparison with the ledger asks only about what was recorded since the ledger last proved everything booked (ERPCO-729).
/// It says what asking about the whole history says, whatever is on its way; and what only the whole history shows is found by the
/// nightly run, after which the short way is not taken. Entries are taken out of the journal as the owner with triggers off, which
/// nothing in the app can do. Every Fact opens companies of its own; the class shares one host, whose clock only goes forward.
/// </summary>
public sealed class StockBooksShortWayTests(PostgresFixture postgres, SharedHost host)
    : IAsyncLifetime, IClassFixture<SharedHost>, IClassFixture<PostgresFixture>
{
    private const string Openings = "/api/inventory/opening-stock";

    private BffHarness _harness = null!;

    private SalesHarness _company = null!;

    private Guid _shop;

    private Guid _product;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private StockBooksStatus Status => _harness.Factory.Services.GetRequiredService<StockBooksStatus>();

    private StockBooksCheck Check => _harness.Factory.Services.GetRequiredService<StockBooksCheck>();

    public async ValueTask InitializeAsync()
    {
        _harness = await host.EnsureStartedAsync(postgres);
        _company = await OpenAsync("books");
        _shop = await _company.CreateWarehouseAsync();
        _product = await _company.CreateProductAsync("P-1", vatRate: "18");
    }

    public async ValueTask DisposeAsync() => await _company.DisposeAsync();

    [Fact]
    public async Task Both_ways_say_the_same_whatever_is_on_its_way()
    {
        await using var owner = await OwnerAsync();
        await using var other = await OpenAsync("books-other");
        var otherShop = await other.CreateWarehouseAsync();
        var otherProduct = await other.CreateProductAsync("P-1", vatRate: "18");
        await other.TrackedAsync(() => other.ReceiveAsync(otherShop, otherProduct, 7m, 7m));

        // An old history, all of it booked but for a count from before counts were booked, and goods that cost nothing.
        // Counted goods cannot leave the stock on an earlier day, so the counts have a product of their own.
        var counted = await _company.CreateProductAsync("P-COUNTED", vatRate: "18");
        await _company.TrackedAsync(async () =>
        {
            await _company.ReceiveAsync(_shop, _product, 100m, 2.50m, _company.TodayPlus(-30));
            await _company.ReceiveAsync(_shop, counted, 100m, 2.50m, _company.TodayPlus(-30));
        });
        var uncounted = await EntriesAsync(owner);
        await CountAsync(counted, "102");
        await LoseAllButAsync(owner, uncounted);
        await CountAsync(counted, "103");
        var free = await _company.CreateProductAsync("P-FREE", vatRate: "18");
        var second = await _company.CreateWarehouseAsync("SECOND");
        var customer = await _company.CreateCustomerAsync();
        var kept = Guid.Empty;
        await _company.TrackedAsync(async () =>
        {
            kept = await OpenAsync("P-KEPT", -20);
            await _company.ReceiveAsync(_shop, free, 5m, 0m);
            await SentAsync("/api/inventory/issues", new { warehouseId = _shop, lines = new[] { new { productId = _product, quantity = "3" } } });
            await SentAsync("/api/inventory/transfers", new { warehouseId = _shop, targetWarehouseId = second, lines = new[] { new { productId = _product, quantity = "4" } } });
            await _company.PostAndReadAsync(await _company.DraftAsync(customer, _shop, _product, 2m, 20m, _company.TodayPlus(-7)));
        });
        _harness.Clock.Advance(TimeSpan.FromHours(3));
        await _harness.Factory.Services.GetRequiredService<UnpostedCheck>().RunAsync(Ct);
        var before = await SameBothWaysAsync();
        Assert.Equal((0, 5m, 0m), (before.PendingPostings, before.NotPostedToLedger, before.Difference - before.NotPostedToLedger));

        // One of each on its way: goods taken in today and long ago, an issue, a sale and its return, an opening, one taken back, a count.
        var booked = await EntriesAsync(owner);
        await _company.TrackedAsync(() => _company.ReceiveAsync(_shop, _product, 10m, 3m, _company.Today));
        await PendingAsync(1);
        await _company.TrackedAsync(() => _company.ReceiveAsync(_shop, _product, 10m, 3m, _company.TodayPlus(-25)));
        await PendingAsync(2);
        await _company.TrackedAsync(() => SentAsync("/api/inventory/issues", new { warehouseId = _shop, lines = new[] { new { productId = _product, quantity = "1" } } }));
        await PendingAsync(3);
        var invoice = await _company.DraftAsync(customer, _shop, _product, 2m, 20m, _company.TodayPlus(-6));
        var line = default(Guid);
        await _company.TrackedAsync(async () => line = (await _company.PostAndReadAsync(invoice)).GetProperty("lines")[0].GetProperty("id").GetGuid());
        await PendingAsync(4);
        var note = await SentAsync(
            $"/api/sales/invoices/{invoice}/credit-notes", new { issueDate = _company.TodayPlus(-4), lines = new[] { new { invoiceLineId = line, quantity = "1" } } });
        await _company.TrackedAsync(() => _company.PostAndReadAsync(note.GetProperty("id").GetGuid()));
        await PendingAsync(5);
        await _company.TrackedAsync(() => OpenAsync("P-LATE", -15));
        await PendingAsync(6);
        await _company.TrackedAsync(() => SentAsync($"{Openings}/{kept}/cancel", new { }));
        await PendingAsync(7);
        await CountAsync(counted, "101");
        await PendingAsync(8);
        await _company.TrackedAsync(() => _company.ReceiveAsync(_shop, free, 5m, 0m));
        await PendingAsync(8);

        // Another company's gap is not this one's.
        await LoseAllButAsync(owner, [], other);
        await PendingAsync(8);

        // An entry dated after the report's day books a sale, and does not book goods taken in: as when the whole history is asked.
        booked = await EntriesAsync(owner);
        await _company.TrackedAsync(async () =>
        {
            await _company.ReceiveAsync(_shop, _product, 2m, 3m, _company.Today);
            await _company.PostAndReadAsync(await _company.DraftAsync(customer, _shop, _product, 1m, 20m, _company.TodayPlus(-1)));
        });
        await TestDatabase.ExecuteAsync(
            owner,
            "SET session_replication_role = replica; UPDATE ledger.journal_entries SET date = date + 40 "
            + $"WHERE tenant_id = '{_company.Tenant.Value}' AND NOT (id = ANY('{{{string.Join(',', booked)}}}'::uuid[]))",
            Ct);
        Assert.Equal(9, (await SameBothWaysAsync()).PendingPostings);

        // An entry another kind of document made does not book the goods or the sale, though it carries the same id.
        await TestDatabase.ExecuteAsync(
            owner,
            $"SET session_replication_role = replica; UPDATE ledger.journal_entries SET source_type = '{LedgerSourceTypes.Payment}' "
            + $"WHERE tenant_id = '{_company.Tenant.Value}' AND NOT (id = ANY('{{{string.Join(',', booked)}}}'::uuid[]))",
            Ct);
        Assert.Equal(10, (await SameBothWaysAsync()).PendingPostings);
        await LoseAllButAsync(owner, booked);
        Assert.Equal(10, (await SameBothWaysAsync()).PendingPostings);

        // A refused posting is not on its way.
        await TestDatabase.ExecuteAsync(owner, $"DELETE FROM ledger.account_roles WHERE tenant_id = '{_company.Tenant.Value}' AND role = 'inventory'", Ct);
        await _company.TrackedAsync(() => _company.ReceiveAsync(_shop, _product, 1m, 1m));
        await PendingAsync(10);

        // The nightly run does not take what is on its way for missing. A quarter of an hour later it does, the counts apart.
        Assert.Equal(0, await MissingAsync());
        _harness.Clock.Advance(TimeSpan.FromMinutes(16));
        Assert.Equal(9, await MissingAsync());
        Assert.Equal(9, (await SameBothWaysAsync()).PendingPostings);

        async Task PendingAsync(int expected)
        {
            await LoseAllButAsync(owner, booked);
            Assert.Equal(expected, (await SameBothWaysAsync()).PendingPostings);
        }
    }

    [Fact]
    public async Task What_only_the_whole_history_shows_is_found_at_night_and_ends_the_short_way()
    {
        await _company.TrackedAsync(() => _company.ReceiveAsync(_shop, _product, 10m, 2.50m));
        _harness.Clock.Advance(TimeSpan.FromHours(3));
        await _harness.Factory.Services.GetRequiredService<UnpostedCheck>().RunAsync(Ct);
        await Check.RunAsync(Ct);
        Assert.True(Status.IsClean(_company.Tenant));
        var before = await HealthAsync();

        // Put in by hand with an old recording time: the checks that go on from the last proven moment do not read it.
        await using var owner = await OwnerAsync();
        await TestDatabase.ExecuteAsync(
            owner,
            $"""
            SET session_replication_role = replica;
            INSERT INTO inventory.stock_movements
              (id, tenant_id, document_id, line_no, kind, warehouse_id, product_id, quantity, unit_cost, total_cost, occurred_at, movement_date)
            VALUES (gen_random_uuid(), '{_company.Tenant.Value}', gen_random_uuid(), 1, 'receipt', '{_shop}', '{_product}', 1, 4, 4,
              '{_harness.Clock.UtcNow.AddDays(-2):O}', '{_company.TodayPlus(-2)}');
            """,
            Ct);
        await _harness.Factory.Services.GetRequiredService<UnpostedCheck>().RunAsync(Ct);
        var shortWay = await CompareAsync();
        Assert.Equal((0, 4m), (shortWay.PendingPostings, shortWay.Difference));

        Assert.False(await Check.RunAsync(Ct));

        Assert.False(Status.IsClean(_company.Tenant));
        var after = await HealthAsync();
        Assert.Equal((before.Count + 1, "Degraded"), (after.Count, after.Status));
        Assert.DoesNotContain(_company.Tenant.Value.ToString(), after.Body, StringComparison.OrdinalIgnoreCase);
        var whole = await CompareAsync();
        Assert.Equal((1, 4m), (whole.PendingPostings, whole.Difference));
    }

    /// <summary>The comparison of today's stock both ways. Which way was taken is up to the status and the ledger, so that is checked too.</summary>
    private async Task<ReconciliationView> SameBothWaysAsync()
    {
        Status.Checked(_company.Tenant, clean: false);
        var whole = await CompareAsync();
        Status.Checked(_company.Tenant, clean: true);
        var asked = await CompareAsync();
        Assert.Equal(whole, asked);
        return asked;
    }

    private Task<ReconciliationView> CompareAsync() =>
        InCompanyAsync(async services =>
        {
            Assert.NotNull(services.GetRequiredService<ILedgerBalanceQuery>().PostedBefore());
            var today = await services.GetRequiredService<ITenantProfileQuery>().TodayAsync(services.GetRequiredService<IClock>(), Ct);
            return await services.GetRequiredService<StockBooksComparison>().CompareAsync(today, Ct);
        });

    private Task<int> MissingAsync() =>
        InCompanyAsync(services => services.GetRequiredService<StockBooksComparison>().CountMissingAsync(Ct));

    private async Task<T> InCompanyAsync<T>(Func<IServiceProvider, Task<T>> read)
    {
        await using var scope = _harness.Factory.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<TenantContext>().Current = _company.Tenant;
        return await read(scope.ServiceProvider);
    }

    private async Task<SalesHarness> OpenAsync(string prefix)
    {
        var company = SalesHarness.OnHost(_harness, prefix, "AZ", "AZN", taxId: "1400057421");
        await company.InitializeAsync();
        return company;
    }

    private async Task<Guid> OpenAsync(string code, int days)
    {
        var product = await _company.CreateProductAsync(code, vatRate: "18");
        var opened = await SentAsync(
            Openings, new { warehouseId = _shop, asOf = _company.TodayPlus(days), lines = new[] { new { productId = product, quantity = "5", unitCost = "10.00" } } });
        return opened.GetProperty("documentId").GetGuid();
    }

    private async Task CountAsync(Guid product, string counted) =>
        await _company.TrackedAsync(async () =>
        {
            var count = await SentAsync("/api/inventory/counts", new { warehouseId = _shop, lines = new[] { new { productId = product, countedQuantity = counted } } });
            await SentAsync($"/api/inventory/counts/{count.GetProperty("id").GetGuid()}/post", new { });
        });

    private async Task<JsonElement> SentAsync(string path, object body)
    {
        var response = await BffHarness.PostJsonAsync(
            _company.Client, path, body, new Dictionary<string, string> { ["Idempotency-Key"] = Guid.NewGuid().ToString("N") });
        var answer = await response.Content.ReadAsStringAsync(Ct);
        Assert.True(response.IsSuccessStatusCode, $"{path}: {(int)response.StatusCode} {answer}");
        return JsonDocument.Parse(answer).RootElement.Clone();
    }

    private async Task<(string? Status, long Count, string Body)> HealthAsync()
    {
        using var response = await _harness.Client.GetAsync("/health", Ct);
        var body = await response.Content.ReadAsStringAsync(Ct);
        Assert.True(response.StatusCode == HttpStatusCode.OK, string.Create(CultureInfo.InvariantCulture, $"{(int)response.StatusCode} {body}"));
        var check = JsonDocument.Parse(body).RootElement.GetProperty("checks").EnumerateArray()
            .Single(entry => entry.GetProperty("name").GetString() == "stock_books");
        return (check.GetProperty("status").GetString(), check.GetProperty("data").GetProperty("count").GetInt64(), body);
    }

    private Task<Npgsql.NpgsqlConnection> OwnerAsync() => TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);

    private Task<List<string>> EntriesAsync(Npgsql.NpgsqlConnection owner) =>
        TestDatabase.StringsAsync(owner, $"SELECT id::text FROM ledger.journal_entries WHERE tenant_id = '{_company.Tenant.Value}'", Ct);

    /// <summary>Takes every entry out of the journal but the given ones, as if their messages were still on the way.</summary>
    private async Task LoseAllButAsync(Npgsql.NpgsqlConnection owner, List<string> kept, SalesHarness? company = null)
    {
        var lost = $"tenant_id = '{(company ?? _company).Tenant.Value}' AND NOT (id = ANY('{{{string.Join(',', kept)}}}'::uuid[]))";
        await TestDatabase.ExecuteAsync(
            owner,
            $"""
            SET session_replication_role = replica;
            DELETE FROM ledger.journal_lines WHERE entry_id IN (SELECT id FROM ledger.journal_entries WHERE {lost});
            DELETE FROM ledger.journal_entries WHERE {lost};
            """,
            Ct);
    }
}
