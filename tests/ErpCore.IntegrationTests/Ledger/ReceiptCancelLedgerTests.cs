using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ErpCore.Infrastructure.Tenancy;
using ErpCore.IntegrationTests.Auth;
using ErpCore.IntegrationTests.Sales;
using ErpCore.Modules.Inventory.Contracts;
using ErpCore.Modules.Inventory.Infrastructure;
using ErpCore.Modules.Ledger.Contracts;
using ErpCore.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Wolverine;

namespace ErpCore.IntegrationTests.Ledger;

/// <summary>
/// PR 7a (cancel a wrong goods receipt, ledger side): posting rules and failure retries for <c>receipt_cancel</c>,
/// reconciliation on the stock report, refusal of <c>receipt_cancel</c> on both branches of <see cref="IStockService.PostAsync"/>,
/// and <see cref="ILedgerBalanceQuery.ReversedSourceIdsAsync"/>.
/// </summary>
public sealed class ReceiptCancelLedgerTests(PostgresFixture postgres, SharedHost host)
    : IAsyncLifetime, IClassFixture<SharedHost>, IClassFixture<PostgresFixture>
{
    private static readonly Currency Pln = new("PLN");

    private SalesHarness _sales = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _sales = SalesHarness.OnHost(await host.EnsureStartedAsync(postgres), "receipt-cancel-7a");
        await _sales.InitializeAsync();
    }

    public async ValueTask DisposeAsync() => await _sales.DisposeAsync();

    [Fact]
    public async Task Receipt_cancel_events_post_balanced_entries_refuse_invalid_cost_and_retry_once()
    {
        var day = CompanyTime.Today(DateTimeOffset.UtcNow, "Europe/Warsaw");

        // d = 0 (c = 500, v = 500): Dr grni 500, Cr inventory 500. First posting also provisions the company's chart.
        var equal = CancelEvent(day, stockValueOut: 500m, receiptCost: new Money(500m, Pln));
        await InvokeAsync(equal);
        var roles = await RoleAccountsAsync();
        var grni = roles["grni"];
        var inventory = roles["inventory"];
        var cogs = roles["cogs"];
        Assert.Equal(
            [(grni, 500m, 0m), (inventory, 0m, 500m)],
            await EntryLinesAsync(equal.MovementId));

        // d > 0 (c = 200, v = 150, d = +50): Dr grni 200, Cr inventory 150, Cr cogs 50.
        var positive = CancelEvent(day, stockValueOut: 150m, receiptCost: new Money(200m, Pln));
        await InvokeAsync(positive);
        Assert.Equal(
            [(grni, 200m, 0m), (inventory, 0m, 150m), (cogs, 0m, 50m)],
            await EntryLinesAsync(positive.MovementId));

        // d < 0 (c = 100, v = 150, d = -50): Dr grni 100, Cr inventory 150, Dr cogs 50.
        var negative = CancelEvent(day, stockValueOut: 150m, receiptCost: new Money(100m, Pln));
        await InvokeAsync(negative);
        Assert.Equal(
            [(grni, 100m, 0m), (inventory, 0m, 150m), (cogs, 50m, 0m)],
            await EntryLinesAsync(negative.MovementId));

        // Both 0: posts nothing, records no failure.
        var zero = CancelEvent(day, stockValueOut: 0m, receiptCost: new Money(0m, Pln));
        await InvokeAsync(zero);
        Assert.Empty(await EntryLinesAsync(zero.MovementId));
        Assert.Equal(0, await FailureCountAsync(zero.MovementId));

        // Invalid ReceiptCost (missing, negative, wrong currency): refused and recorded in posting_failures.
        var missing = CancelEvent(day, stockValueOut: 100m, receiptCost: null);
        var negativeCost = CancelEvent(day, stockValueOut: 100m, receiptCost: new Money(-10m, Pln));
        var wrongCurrency = CancelEvent(day, stockValueOut: 100m, receiptCost: new Money(100m, new Currency("USD")));
        await InvokeAsync(missing);
        await InvokeAsync(negativeCost);
        await InvokeAsync(wrongCurrency);
        Assert.Equal("ledger.receipt_cost_invalid", await FailureCodeAsync(missing.MovementId));
        Assert.Equal("ledger.receipt_cost_invalid", await FailureCodeAsync(negativeCost.MovementId));
        Assert.Equal("ledger.currency_mismatch", await FailureCodeAsync(wrongCurrency.MovementId));
        Assert.Empty(await EntryLinesAsync(missing.MovementId));
        Assert.Empty(await EntryLinesAsync(negativeCost.MovementId));
        Assert.Empty(await EntryLinesAsync(wrongCurrency.MovementId));

        // A valid receipt_cancel whose posting fails (inactive cogs account) can be retried once fixed and posts once.
        await DeactivateRoleAsync("cogs", "998");
        var retried = CancelEvent(day, stockValueOut: 60m, receiptCost: new Money(100m, Pln));
        await InvokeAsync(retried);
        var failureId = await UnresolvedFailureIdAsync(retried.MovementId);
        Assert.NotNull(failureId);
        Assert.Empty(await EntryLinesAsync(retried.MovementId));

        Assert.Equal(HttpStatusCode.OK, (await _sales.PutJsonAsync("/api/ledger/roles/cogs", new { accountCode = cogs })).StatusCode);
        var retry = await _sales.PostJsonAsync($"/api/ledger/posting-failures/{failureId}/retry", new { });
        Assert.True(retry.StatusCode == HttpStatusCode.OK, await retry.Content.ReadAsStringAsync(Ct));

        Assert.Null(await UnresolvedFailureIdAsync(retried.MovementId));
        Assert.Equal(
            [(grni, 100m, 0m), (inventory, 0m, 60m), (cogs, 0m, 40m)],
            await EntryLinesAsync(retried.MovementId));

        // Redelivering the same event never creates a second entry.
        await InvokeAsync(retried);
        Assert.Equal(1, await EntryCountAsync(retried.MovementId));
    }

    [Fact]
    public async Task Stock_report_shows_unbooked_receipt_cancel_as_pending_and_reconciles_once_posted()
    {
        var warehouse = await _sales.CreateWarehouseAsync();
        var product = await _sales.CreateProductAsync();
        var today = CompanyTime.Today(DateTimeOffset.UtcNow, "Europe/Warsaw");
        var todayIso = today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

        // Receive 10 x 20 = 200; stock value = 200, ledger 205 = 200.
        await _sales.TrackedAsync(() => _sales.ReceiveAsync(warehouse, product, 10m, 20.00m));
        var before = await StockReconciliationAsync(todayIso);
        Assert.True(before.GetProperty("matches").GetBoolean());
        Assert.Equal(0, before.GetProperty("pendingPostings").GetInt32());

        // Insert a receipt_cancel movement row (-10 qty, -150 stock value) as 7b will, before the ledger posts it.
        var cancelMovementId = Guid.CreateVersion7();
        var cancelDocumentId = Guid.CreateVersion7();
        await InsertCancelMovementAsync(cancelMovementId, cancelDocumentId, warehouse, product, -10m, -150.00m, today);

        // Before the event arrives: pendingPostings = 1, difference = -150.
        var pending = await StockReconciliationAsync(todayIso);
        Assert.False(pending.GetProperty("matches").GetBoolean());
        Assert.Equal(1, pending.GetProperty("pendingPostings").GetInt32());
        Assert.Equal(-150m, SalesHarness.Amount(pending.GetProperty("difference")));

        // Fail its posting (inactive cogs): shows as unresolved failure, still unreconciled.
        var roles = await RoleAccountsAsync();
        var cogs = roles["cogs"];
        await DeactivateRoleAsync("cogs", "997");
        var cancelEvent = new StockMoved(
            cancelMovementId,
            _sales.Tenant,
            cancelDocumentId,
            StockMovementKinds.ReceiptCancel,
            warehouse,
            product,
            -10m,
            new Money(-150.00m, Pln),
            DateTimeOffset.UtcNow,
            SourceKey: null,
            ActorUserId: null,
            DocumentDate: today,
            ReversesMovementId: null,
            ReceiptCost: new Money(200.00m, Pln));
        await InvokeAsync(cancelEvent);

        var failed = await StockReconciliationAsync(todayIso);
        Assert.False(failed.GetProperty("matches").GetBoolean());
        Assert.Equal(0, failed.GetProperty("pendingPostings").GetInt32());
        Assert.Equal(1, failed.GetProperty("unresolvedFailures").GetInt32());
        Assert.Equal(-150m, SalesHarness.Amount(failed.GetProperty("difference")));

        // Restore cogs and retry: reconciled, stock value 50 == ledger 205 turnover 50.
        Assert.Equal(HttpStatusCode.OK, (await _sales.PutJsonAsync("/api/ledger/roles/cogs", new { accountCode = cogs })).StatusCode);
        var failureId = await UnresolvedFailureIdAsync(cancelMovementId);
        Assert.NotNull(failureId);
        Assert.Equal(HttpStatusCode.OK, (await _sales.PostJsonAsync($"/api/ledger/posting-failures/{failureId}/retry", new { })).StatusCode);

        var after = await StockReconciliationAsync(todayIso);
        Assert.True(after.GetProperty("matches").GetBoolean());
        Assert.Equal(0, after.GetProperty("pendingPostings").GetInt32());
        Assert.Equal(0, after.GetProperty("unresolvedFailures").GetInt32());
        Assert.Equal(50m, SalesHarness.Amount(after.GetProperty("subLedger")));
        Assert.Equal(50m, SalesHarness.Amount(after.GetProperty("ledger")));
        Assert.Equal(0m, SalesHarness.Amount(after.GetProperty("difference")));
    }

    [Fact]
    public async Task Public_stock_service_refuses_receipt_cancel_on_both_transaction_branches()
    {
        var warehouse = await _sales.CreateWarehouseAsync();
        var product = await _sales.CreateProductAsync();
        var posting = new StockPosting(
            StockMovementKinds.ReceiptCancel,
            warehouse,
            TargetWarehouseId: null,
            [new StockPostingLine(product, 1m, 10m)],
            SourceKey: null);

        await using var scope = OpenTenantScope(_sales.Tenant, Guid.CreateVersion7());
        var stock = scope.ServiceProvider.GetRequiredService<IStockService>();

        // Branch 1: service owns its transaction (transaction == null).
        var withoutTx = await stock.PostAsync(posting, transaction: null, Ct);
        Assert.True(withoutTx.IsFailure);
        Assert.Equal("inventory.posting_invalid", withoutTx.Error?.Code);
        Assert.Contains("not posted through this service", withoutTx.Error?.Message, StringComparison.Ordinal);

        // Branch 2: caller passes an open transaction (transaction != null).
        var db = scope.ServiceProvider.GetRequiredService<InventoryDbContext>();
        await using var tx = await db.Database.BeginTransactionAsync(Ct);
        var withTx = await stock.PostAsync(posting, tx.GetDbTransaction(), Ct);
        Assert.True(withTx.IsFailure);
        Assert.Equal("inventory.posting_invalid", withTx.Error?.Code);
        Assert.Contains("not posted through this service", withTx.Error?.Message, StringComparison.Ordinal);

        // Caller's transaction remains usable and no movement was written.
        Assert.Equal(0, await db.Movements.CountAsync(Ct));
        await tx.CommitAsync(Ct);
    }

    [Fact]
    public async Task Reversed_source_ids_returns_only_reversed_entries_for_the_current_company_and_source_type()
    {
        var day = CompanyTime.Today(DateTimeOffset.UtcNow, "Europe/Warsaw");

        // Company A: one reversed inventory.movement, one unreversed inventory.movement, one reversed sales.invoice.
        var reversedA = Guid.CreateVersion7();
        var unreversedA = Guid.CreateVersion7();
        var otherTypeA = Guid.CreateVersion7();
        await InsertEntryAsync(_sales.Tenant.Value, LedgerSourceTypes.InventoryMovement, reversedA, day, reversed: true);
        await InsertEntryAsync(_sales.Tenant.Value, LedgerSourceTypes.InventoryMovement, unreversedA, day, reversed: false);
        await InsertEntryAsync(_sales.Tenant.Value, LedgerSourceTypes.SalesInvoice, otherTypeA, day, reversed: true);

        // Company B: one reversed inventory.movement.
        var otherCompany = await _sales.Handler.SignUpAsync($"other-{Guid.NewGuid():N}@example.com", "Other Co");
        var reversedB = Guid.CreateVersion7();
        await InsertEntryAsync(otherCompany.Value, LedgerSourceTypes.InventoryMovement, reversedB, day, reversed: true);

        var unknown = Guid.CreateVersion7();
        var queryIds = new[] { reversedA, unreversedA, otherTypeA, reversedB, unknown };

        await using (var scopeA = OpenTenantScope(_sales.Tenant))
        {
            var ledger = scopeA.ServiceProvider.GetRequiredService<ILedgerBalanceQuery>();
            var foundA = await ledger.ReversedSourceIdsAsync(LedgerSourceTypes.InventoryMovement, queryIds, Ct);
            Assert.Equal([reversedA], foundA.OrderBy(id => id));

            var empty = await ledger.ReversedSourceIdsAsync(LedgerSourceTypes.InventoryMovement, [], Ct);
            Assert.Empty(empty);
        }

        await using (var scopeB = OpenTenantScope(otherCompany))
        {
            var ledger = scopeB.ServiceProvider.GetRequiredService<ILedgerBalanceQuery>();
            var foundB = await ledger.ReversedSourceIdsAsync(LedgerSourceTypes.InventoryMovement, queryIds, Ct);
            Assert.Equal([reversedB], foundB.OrderBy(id => id));
        }
    }

    private StockMoved CancelEvent(DateOnly day, decimal stockValueOut, Money? receiptCost) => new(
        Guid.CreateVersion7(),
        _sales.Tenant,
        Guid.CreateVersion7(),
        StockMovementKinds.ReceiptCancel,
        Guid.CreateVersion7(),
        Guid.CreateVersion7(),
        -10m,
        new Money(-stockValueOut, Pln),
        DateTimeOffset.UtcNow,
        SourceKey: null,
        ActorUserId: null,
        DocumentDate: day,
        ReversesMovementId: null,
        ReceiptCost: receiptCost);

    private async Task InvokeAsync(StockMoved moved)
    {
        await using var scope = _sales.Handler.Factory.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<IMessageBus>().InvokeAsync(moved, Ct);
    }

    private AsyncServiceScope OpenTenantScope(TenantId tenant, Guid? userId = null)
    {
        var scope = _sales.Handler.Factory.Services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<TenantContext>();
        context.Current = tenant;
        context.UserId = userId;
        return scope;
    }

    private async Task<Dictionary<string, string>> RoleAccountsAsync()
    {
        var response = await _sales.Client.GetAsync("/api/ledger/roles", Ct);
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync(Ct));
        var roles = await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
        return roles.EnumerateArray().ToDictionary(
            row => row.GetProperty("role").GetString()!,
            row => row.GetProperty("accountCode").GetString()!,
            StringComparer.Ordinal);
    }

    private async Task DeactivateRoleAsync(string role, string closedCode)
    {
        var created = await _sales.PostJsonAsync(
            "/api/ledger/accounts",
            new { code = closedCode, name = "Closed", type = "expense", parentCode = (string?)null });
        Assert.True(
            created.StatusCode is HttpStatusCode.Created or HttpStatusCode.Conflict,
            await created.Content.ReadAsStringAsync(Ct));
        Assert.Equal(HttpStatusCode.OK, (await _sales.PutJsonAsync($"/api/ledger/roles/{role}", new { accountCode = closedCode })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await _sales.PutJsonAsync($"/api/ledger/accounts/{closedCode}", new { name = "Closed", isActive = false })).StatusCode);
    }

    private async Task<JsonElement> StockReconciliationAsync(string asOf)
    {
        var response = await _sales.Client.GetAsync($"/api/reporting/stock?asOf={asOf}", Ct);
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync(Ct));
        var body = await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
        return body.GetProperty("reconciliation");
    }

    private async Task<List<(string Account, decimal Debit, decimal Credit)>> EntryLinesAsync(Guid sourceEventId)
    {
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        await using var command = new NpgsqlCommand(
            """
            SELECT l.account_code, l.debit, l.credit
            FROM ledger.journal_lines l
            JOIN ledger.journal_entries e ON e.id = l.entry_id
            WHERE e.tenant_id = @tenant AND e.source_type = 'inventory.movement' AND e.source_event_id = @source
            ORDER BY l.line_no
            """,
            owner);
        command.Parameters.AddWithValue("tenant", _sales.Tenant.Value);
        command.Parameters.AddWithValue("source", sourceEventId);
        var rows = new List<(string, decimal, decimal)>();
        await using var reader = await command.ExecuteReaderAsync(Ct);
        while (await reader.ReadAsync(Ct))
        {
            rows.Add((reader.GetString(0), reader.GetDecimal(1), reader.GetDecimal(2)));
        }

        return rows;
    }

    private async Task<int> EntryCountAsync(Guid sourceEventId)
    {
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        await using var command = new NpgsqlCommand(
            "SELECT count(*) FROM ledger.journal_entries WHERE tenant_id = @tenant AND source_type = 'inventory.movement' AND source_event_id = @source",
            owner);
        command.Parameters.AddWithValue("tenant", _sales.Tenant.Value);
        command.Parameters.AddWithValue("source", sourceEventId);
        return Convert.ToInt32(await command.ExecuteScalarAsync(Ct), CultureInfo.InvariantCulture);
    }

    private async Task<int> FailureCountAsync(Guid sourceEventId)
    {
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        await using var command = new NpgsqlCommand(
            "SELECT count(*) FROM ledger.posting_failures WHERE tenant_id = @tenant AND source_event_id = @source",
            owner);
        command.Parameters.AddWithValue("tenant", _sales.Tenant.Value);
        command.Parameters.AddWithValue("source", sourceEventId);
        return Convert.ToInt32(await command.ExecuteScalarAsync(Ct), CultureInfo.InvariantCulture);
    }

    private async Task<string?> FailureCodeAsync(Guid sourceEventId)
    {
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        await using var command = new NpgsqlCommand(
            "SELECT error_code FROM ledger.posting_failures WHERE tenant_id = @tenant AND source_event_id = @source AND resolved_at IS NULL",
            owner);
        command.Parameters.AddWithValue("tenant", _sales.Tenant.Value);
        command.Parameters.AddWithValue("source", sourceEventId);
        return (string?)await command.ExecuteScalarAsync(Ct);
    }

    private async Task<Guid?> UnresolvedFailureIdAsync(Guid sourceEventId)
    {
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        await using var command = new NpgsqlCommand(
            "SELECT id FROM ledger.posting_failures WHERE tenant_id = @tenant AND source_event_id = @source AND resolved_at IS NULL",
            owner);
        command.Parameters.AddWithValue("tenant", _sales.Tenant.Value);
        command.Parameters.AddWithValue("source", sourceEventId);
        return await command.ExecuteScalarAsync(Ct) is Guid id ? id : null;
    }

    private async Task InsertCancelMovementAsync(
        Guid movementId,
        Guid documentId,
        Guid warehouseId,
        Guid productId,
        decimal quantity,
        decimal totalCost,
        DateOnly movementDate)
    {
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        await using var command = new NpgsqlCommand(
            """
            INSERT INTO inventory.stock_movements
                (id, tenant_id, document_id, line_no, kind, warehouse_id, product_id, quantity, unit_cost, total_cost, occurred_at, movement_date)
            VALUES
                (@id, @tenant, @doc, 1, 'receipt_cancel', @warehouse, @product, @qty, @unitCost, @totalCost, now(), @day)
            """,
            owner);
        command.Parameters.AddWithValue("id", movementId);
        command.Parameters.AddWithValue("tenant", _sales.Tenant.Value);
        command.Parameters.AddWithValue("doc", documentId);
        command.Parameters.AddWithValue("warehouse", warehouseId);
        command.Parameters.AddWithValue("product", productId);
        command.Parameters.AddWithValue("qty", quantity);
        command.Parameters.AddWithValue("unitCost", Math.Round(Math.Abs(totalCost / quantity), 4, MidpointRounding.AwayFromZero));
        command.Parameters.AddWithValue("totalCost", totalCost);
        command.Parameters.AddWithValue("day", movementDate);
        await command.ExecuteNonQueryAsync(Ct);
    }

    private async Task InsertEntryAsync(Guid tenantId, string sourceType, Guid sourceEventId, DateOnly date, bool reversed)
    {
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        var entryId = Guid.CreateVersion7();
        await using (var insert = new NpgsqlCommand(
            """
            INSERT INTO ledger.journal_entries (id, tenant_id, date, description, source_type, source_event_id, posted_at)
            VALUES (@id, @tenant, @date, 'test entry', @type, @source, now())
            """,
            owner))
        {
            insert.Parameters.AddWithValue("id", entryId);
            insert.Parameters.AddWithValue("tenant", tenantId);
            insert.Parameters.AddWithValue("date", date);
            insert.Parameters.AddWithValue("type", sourceType);
            insert.Parameters.AddWithValue("source", sourceEventId);
            await insert.ExecuteNonQueryAsync(Ct);
        }

        if (reversed)
        {
            await using var rev = new NpgsqlCommand(
                """
                INSERT INTO ledger.journal_entries (id, tenant_id, date, reverses_entry_id, description, source_type, source_event_id, posted_at)
                VALUES (@id, @tenant, @date, @reverses, 'reversal', @type, @source, now())
                """,
                owner);
            rev.Parameters.AddWithValue("id", Guid.CreateVersion7());
            rev.Parameters.AddWithValue("tenant", tenantId);
            rev.Parameters.AddWithValue("date", date);
            rev.Parameters.AddWithValue("reverses", entryId);
            rev.Parameters.AddWithValue("type", $"{sourceType}.reversal");
            rev.Parameters.AddWithValue("source", entryId);
            await rev.ExecuteNonQueryAsync(Ct);
        }
    }
}
