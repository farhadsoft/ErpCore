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

namespace ErpCore.IntegrationTests.Inventory;

/// <summary>
/// The cancel of an opening stock document (<c>POST /api/inventory/opening-stock/{id}/cancel</c>): reversal movements under an id of
/// their own take the stock and the journal back exactly, and the document stays, marked cancelled, with its number.
/// </summary>
public sealed partial class OpeningStockTests
{
    [Fact]
    public async Task A_cancel_returns_the_stock_and_the_journal_to_zero()
    {
        var warehouse = await _company.CreateWarehouseAsync();
        var rounded = await ProductAsync(_company, "P-1");
        var plain = await ProductAsync(_company, "P-2");
        var asOf = _today.AddDays(-5);
        Guid document = default;
        await _company.TrackedAsync(async () =>
            document = await OpenedAsync(warehouse, asOf, Line(rounded, "3", "0.3333"), Line(plain, "2", "4.50")));

        JsonElement cancelled = default;
        await _company.TrackedAsync(async () => cancelled = await CancelledAsync(await CancelAsync(document)));

        Assert.Equal(document, cancelled.GetProperty("id").GetGuid());
        Assert.Equal($"IQ/{_today.Year}/0001", cancelled.GetProperty("number").GetString());
        Assert.Equal("posted", cancelled.GetProperty("status").GetString());
        Assert.NotEqual(JsonValueKind.Null, cancelled.GetProperty("cancelledAt").ValueKind);
        Assert.NotEqual(JsonValueKind.Null, cancelled.GetProperty("cancelledBy").ValueKind);
        var reversal = cancelled.GetProperty("reversalDocumentId").GetGuid();
        Assert.NotEqual(document, reversal);

        // The answer shows what was built, before the column rounds it: quantity times unit cost would show here as 0.9999.
        Assert.Equal(
            ["-1", "-9"],
            cancelled.GetProperty("reversalLines").EnumerateArray().Select(line => Trimmed(line.GetProperty("totalCost").GetProperty("amount"))));

        await using var owner = await OwnerAsync();

        // 3 x 0.3333 was stored as 1.00, and 1.00 is what goes back, not 0.9999.
        Assert.Equal(
            [
                $"opening_cancel|-3.0000|0.3333|-1.00|{Iso(asOf)} 00:00:00|{Iso(asOf)}|no key",
                $"opening_cancel|-2.0000|4.5000|-9.00|{Iso(asOf)} 00:00:00|{Iso(asOf)}|no key",
            ],
            await TestDatabase.StringsAsync(
                owner,
                $"""
                SELECT kind || '|' || round(quantity, 4) || '|' || round(unit_cost, 4) || '|' || total_cost::numeric(18, 2) || '|'
                       || (occurred_at AT TIME ZONE 'UTC') || '|' || movement_date::text || '|' || coalesce(source_key, 'no key')
                  FROM inventory.stock_movements WHERE document_id = '{reversal}' ORDER BY line_no
                """,
                Ct));
        Assert.Equal(
            ["true|true|true", "true|true|true"],
            await TestDatabase.StringsAsync(
                owner,
                $"""
                SELECT (quantity = 0)::text || '|' || (total_cost = 0)::text || '|' || (last_unit_cost = 0)::text
                  FROM inventory.stock_balances WHERE tenant_id = '{_company.Tenant.Value}'
                """,
                Ct));
        Assert.Equal(
            ["true", "true"],
            await TestDatabase.StringsAsync(
                owner,
                $"""
                SELECT (sum(debit) = sum(credit))::text FROM ledger.journal_lines
                 WHERE tenant_id = '{_company.Tenant.Value}' GROUP BY account_code
                """,
                Ct));
        Assert.Equal(0, (await ReadAsync(_company, "/api/ledger/posting-failures?unresolved=true")).GetArrayLength());
    }

    [Fact]
    public async Task A_cancel_mirrors_what_the_opening_booked_even_after_the_roles_were_remapped()
    {
        var warehouse = await _company.CreateWarehouseAsync();
        var product = await ProductAsync(_company, "P-1");
        Guid document = default;
        await _company.TrackedAsync(async () => document = await OpenedAsync(warehouse, _today, Line(product, "2", "10.00")));

        // Both roles now point somewhere else, for instance because a wrong account was the reason to cancel.
        foreach (var (role, code, type) in new[] { ("inventory", "3993", "asset"), ("opening_balance", "3994", "equity") })
        {
            Assert.Equal(
                HttpStatusCode.Created,
                (await _company.PostJsonAsync("/api/ledger/accounts", new { code, name = role, type, parentCode = (string?)null })).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await _company.PutJsonAsync($"/api/ledger/roles/{role}", new { accountCode = code })).StatusCode);
        }

        await _company.TrackedAsync(async () => await CancelledAsync(await CancelAsync(document)));

        Assert.Equal(["true", "true"], await OpeningAccountsBalancedAsync());
    }

    /// <summary>The two events are delivered by hand, the cancel first: the journal is append-only, so a booked entry cannot be unbooked.</summary>
    [Fact]
    public async Task A_cancel_whose_opening_is_not_booked_waits_as_a_posting_failure_and_books_on_retry()
    {
        var warehouse = await _company.CreateWarehouseAsync();
        await ImportChartAsync(warehouse);
        var opening = new StockMoved(
            Guid.CreateVersion7(), _company.Tenant, Guid.CreateVersion7(), StockMovementKinds.Opening, warehouse, Guid.CreateVersion7(), 2m,
            new Money(10.00m, new Currency("AZN")), _harness.Clock.UtcNow, null, null, _today);
        var cancel = opening with
        {
            MovementId = Guid.CreateVersion7(),
            DocumentId = Guid.CreateVersion7(),
            Kind = StockMovementKinds.OpeningCancel,
            Quantity = -2m,
            TotalCost = new Money(-10.00m, new Currency("AZN")),
            ReversesMovementId = opening.MovementId,
        };

        await DeliverAsync(cancel);

        var failure = Assert.Single((await ReadAsync(_company, "/api/ledger/posting-failures?unresolved=true")).EnumerateArray());
        Assert.Equal("ledger.original_entry_missing", failure.GetProperty("errorCode").GetString());
        await using var owner = await OwnerAsync();
        // The chart import booked a receipt of its own, so only the opening's kind of entry is counted.
        var openingEntries = $"SELECT count(*) FROM ledger.journal_entries WHERE tenant_id = '{_company.Tenant.Value}' AND source_type = 'inventory.opening'";
        Assert.Equal(0L, await TestDatabase.CountAsync(owner, openingEntries, Ct));

        await DeliverAsync(opening);
        var retried = await _company.PostJsonAsync($"/api/ledger/posting-failures/{failure.GetProperty("id").GetGuid()}/retry", new { });
        Assert.True(retried.IsSuccessStatusCode, await retried.Content.ReadAsStringAsync(Ct));

        Assert.Equal(2L, await TestDatabase.CountAsync(owner, openingEntries, Ct));
        Assert.Equal(["true", "true"], await OpeningAccountsBalancedAsync());
        Assert.Equal(0, (await ReadAsync(_company, "/api/ledger/posting-failures?unresolved=true")).GetArrayLength());
    }

    [Fact]
    public async Task A_surplus_counted_after_a_cancel_costs_nothing()
    {
        var warehouse = await _company.CreateWarehouseAsync();
        var product = await ProductAsync(_company, "P-1");
        await CancelledAsync(await CancelAsync(await OpenedAsync(warehouse, _today, Line(product, "3", "7.00"))));

        var created = await BffHarness.PostJsonAsync(
            _company.Client,
            "/api/inventory/counts",
            new { warehouseId = warehouse, lines = new[] { new { productId = product, countedQuantity = "2" } } });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var count = (await created.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();
        var posted = await BffHarness.PostJsonAsync(_company.Client, $"/api/inventory/counts/{count}/post", new { });
        Assert.True(posted.IsSuccessStatusCode, await posted.Content.ReadAsStringAsync(Ct));

        await using var owner = await OwnerAsync();
        Assert.Equal(
            ["2.0000|0.00"],
            await TestDatabase.StringsAsync(
                owner,
                $"""
                SELECT round(quantity, 4) || '|' || total_cost::numeric(18, 2) FROM inventory.stock_movements
                 WHERE tenant_id = '{_company.Tenant.Value}' AND kind = 'count_adjustment'
                """,
                Ct));
    }

    [Fact]
    public async Task A_cancelled_opening_and_its_reversal_block_no_later_opening_or_cancel()
    {
        var warehouse = await _company.CreateWarehouseAsync();
        var product = await ProductAsync(_company, "P-1");
        var later = await OpenedAsync(warehouse, _today.AddDays(-2), Line(product, "5", "10.00"));
        await CancelledAsync(await CancelAsync(later));

        // The second opening is dated before the first: what blocks is the kind of a movement, never its date.
        var earlier = await OpenedAsync(warehouse, _today.AddDays(-20), Line(product, "4", "8.00"));
        await CancelledAsync(await CancelAsync(earlier));
        await OpenedAsync(warehouse, _today, Line(product, "1", "9.00"));

        await using var owner = await OwnerAsync();
        Assert.Equal(
            ["1.0000|9.00"],
            await TestDatabase.StringsAsync(
                owner,
                $"""
                SELECT round(quantity, 4) || '|' || total_cost::numeric(18, 2) FROM inventory.stock_balances
                 WHERE tenant_id = '{_company.Tenant.Value}'
                """,
                Ct));
    }

    [Fact]
    public async Task A_cancel_after_a_later_movement_is_refused_and_names_every_such_product()
    {
        var warehouse = await _company.CreateWarehouseAsync("MAIN");
        var other = await _company.CreateWarehouseAsync("SECOND");
        var issued = await ProductAsync(_company, "P-1");
        var untouched = await ProductAsync(_company, "P-2");
        var received = await ProductAsync(_company, "P-3");
        var document = await OpenedAsync(warehouse, _today, Line(issued, "5", "10.00"), Line(untouched, "5", "10.00"), Line(received, "5", "10.00"));
        Assert.Equal(
            HttpStatusCode.Created,
            (await _company.PostJsonAsync("/api/inventory/issues", new { warehouseId = warehouse, lines = new[] { new { productId = issued, quantity = "1" } } })).StatusCode);
        await _company.ReceiveAsync(warehouse, received, 1m, 10.00m, _company.Today);

        // The same product moving in another warehouse blocks nothing.
        await _company.ReceiveAsync(other, untouched, 1m, 10.00m, _company.Today);

        var before = await StockSnapshotAsync();
        var refused = await CancelAsync(document);

        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        var body = await refused.Content.ReadFromJsonAsync<JsonElement>(Ct);
        Assert.Equal("inventory.opening_cancel_moved", body.GetProperty("code").GetString());
        Assert.Equal(
            ["/lines/0/productId", "/lines/2/productId"],
            body.GetProperty("errors").EnumerateObject().Select(error => error.Name).Order(StringComparer.Ordinal));
        Assert.Equal(
            ["P-1", "P-3"],
            body.GetProperty("products").EnumerateArray().Select(product => product.GetProperty("productCode").GetString()!));

        // What moved each, not the opening itself.
        Assert.Equal(
            ["issue", "receipt"],
            body.GetProperty("products").EnumerateArray().Select(product => Assert.Single(Named(product)).Split(' ')[0]));
        Assert.Equal(before, await StockSnapshotAsync());
    }

    [Fact]
    public async Task Only_an_opening_that_is_not_cancelled_yet_can_be_cancelled()
    {
        var warehouse = await _company.CreateWarehouseAsync();
        var product = await ProductAsync(_company, "P-1");
        var other = await ProductAsync(_company, "P-2");
        var document = await OpenedAsync(warehouse, _today, Line(product, "1", "10.00"));
        var receipt = (await PostedAsync(await BffHarness.PostJsonAsync(
            _company.Client,
            "/api/inventory/receipts",
            new { warehouseId = warehouse, lines = new[] { Line(other, "1", "10.00") } }))).GetProperty("documentId").GetGuid();

        var missing = await CancelAsync(Guid.CreateVersion7());
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
        Assert.Equal("inventory.not_found", await SalesHarness.CodeOf(missing));

        var wrongKind = await CancelAsync(receipt);
        Assert.Equal(HttpStatusCode.Conflict, wrongKind.StatusCode);
        Assert.Equal("inventory.cancel_not_opening", await SalesHarness.CodeOf(wrongKind));

        var cancelled = await CancelledAsync(await CancelAsync(document));
        var before = await StockSnapshotAsync();

        var again = await CancelAsync(document);
        Assert.Equal(HttpStatusCode.Conflict, again.StatusCode);
        Assert.Equal("inventory.cancel_already_cancelled", await SalesHarness.CodeOf(again));
        Assert.Equal(before, await StockSnapshotAsync());

        // The reversal has no header, so it is not a document anyone can cancel.
        Assert.Equal(HttpStatusCode.NotFound, (await CancelAsync(cancelled.GetProperty("reversalDocumentId").GetGuid())).StatusCode);
    }

    [Fact]
    public async Task A_cancel_waits_for_a_posting_in_flight_and_then_sees_its_movement()
    {
        var warehouse = await _company.CreateWarehouseAsync();
        var product = await ProductAsync(_company, "P-1");
        var document = await OpenedAsync(warehouse, _today, Line(product, "1", "10.00"));

        await using var app = await TestDatabase.OpenAppConnectionAsync(postgres.AppConnectionString, _company.Tenant, Ct);
        await using var posting = await app.BeginTransactionAsync(Ct);
        await LockBalanceAsync(app, warehouse, product);
        var cancel = CancelAsync(document);
        await WaitForBlockedAsync(app.ProcessID, 1);

        // What a posting holding the balance writes before it commits: one more movement of the product in the warehouse.
        await TestDatabase.ExecuteAsync(
            app,
            $"""
            INSERT INTO inventory.stock_movements
            SELECT * FROM jsonb_populate_record(
                NULL::inventory.stock_movements,
                (SELECT to_jsonb(m) || jsonb_build_object('id', gen_random_uuid(), 'document_id', gen_random_uuid(), 'kind', 'receipt',
                        'occurred_at', '{_harness.Clock.UtcNow:O}')
                   FROM inventory.stock_movements m WHERE m.document_id = '{document}'))
            """,
            Ct);
        await posting.CommitAsync(Ct);

        var refused = await cancel;
        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        Assert.Equal("inventory.opening_cancel_moved", await SalesHarness.CodeOf(refused));
    }

    [Fact]
    public async Task Two_cancels_at_once_write_one_reversal()
    {
        var warehouse = await _company.CreateWarehouseAsync();
        var product = await ProductAsync(_company, "P-1");
        var document = await OpenedAsync(warehouse, _today, Line(product, "1", "10.00"));

        await using var app = await TestDatabase.OpenAppConnectionAsync(postgres.AppConnectionString, _company.Tenant, Ct);
        await using var holder = await app.BeginTransactionAsync(Ct);
        await LockBalanceAsync(app, warehouse, product);
        var first = CancelAsync(document);
        var second = CancelAsync(document);
        await WaitForBlockedAsync(app.ProcessID, 2);
        await holder.CommitAsync(Ct);

        var answers = await Task.WhenAll(first, second);

        Assert.Equal([HttpStatusCode.OK, HttpStatusCode.Conflict], answers.Select(answer => answer.StatusCode).Order());
        Assert.Equal(
            "inventory.cancel_already_cancelled",
            await SalesHarness.CodeOf(answers.Single(answer => answer.StatusCode == HttpStatusCode.Conflict)));
        await using var owner = await OwnerAsync();
        Assert.Equal(2L, await CountAsync(owner, "inventory.stock_movements", _company));
    }

    [Fact]
    public async Task A_fault_while_the_answer_is_recorded_leaves_the_opening_as_it_was()
    {
        var warehouse = await _company.CreateWarehouseAsync();
        var product = await ProductAsync(_company, "P-1");
        var document = await OpenedAsync(warehouse, _today, Line(product, "1", "10.00"));
        var before = await StockSnapshotAsync();
        var name = $"fault_{Guid.NewGuid():N}";
        await using var owner = await OwnerAsync();
        await TestDatabase.ExecuteAsync(
            owner,
            $"""
            CREATE FUNCTION inventory.{name}() RETURNS trigger LANGUAGE plpgsql AS $$ BEGIN RAISE EXCEPTION 'injected fault'; END $$;
            CREATE TRIGGER {name} BEFORE INSERT OR UPDATE ON inventory.idempotency_keys
                FOR EACH ROW WHEN (NEW.tenant_id = '{_company.Tenant.Value}' AND NEW.body IS NOT NULL) EXECUTE FUNCTION inventory.{name}();
            """,
            Ct);
        try
        {
            var failed = await BffHarness.PostJsonAsync(
                _company.Client,
                CancelRoute(document),
                new { },
                new Dictionary<string, string> { ["Idempotency-Key"] = Guid.NewGuid().ToString() });

            Assert.Equal(HttpStatusCode.InternalServerError, failed.StatusCode);
            Assert.Equal(before, await StockSnapshotAsync());
        }
        finally
        {
            await TestDatabase.ExecuteAsync(
                owner,
                $"DROP TRIGGER {name} ON inventory.idempotency_keys; DROP FUNCTION inventory.{name}();",
                Ct);
        }
    }

    [Fact]
    public async Task A_cancelled_opening_shows_both_sets_of_movements_and_cost_only_with_cost_read()
    {
        var warehouse = await _company.CreateWarehouseAsync();
        var product = await ProductAsync(_company, "P-1");
        var document = await OpenedAsync(warehouse, _today, Line(product, "2", "10.00"));
        var live = await ReadAsync(_company, $"/api/inventory/documents/{document}");
        Assert.False(live.TryGetProperty("reversalLines", out _), live.GetRawText());
        using var writer = await MemberAsync(InventoryPermissions.Read, InventoryPermissions.Write);
        using var opener = await MemberAsync(InventoryPermissions.Read, InventoryPermissions.Opening);

        var forbidden = await BffHarness.PostJsonAsync(writer, CancelRoute(document), new { });
        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);

        var answer = await CancelledAsync(await BffHarness.PostJsonAsync(opener, CancelRoute(document), new { }));
        var hidden = await opener.GetFromJsonAsync<JsonElement>($"/api/inventory/documents/{document}", Ct);
        foreach (var seen in new[] { answer, hidden })
        {
            foreach (var line in seen.GetProperty("lines").EnumerateArray().Concat(seen.GetProperty("reversalLines").EnumerateArray()))
            {
                Assert.False(line.TryGetProperty("unitCost", out _), seen.GetRawText());
                Assert.False(line.TryGetProperty("totalCost", out _), seen.GetRawText());
            }
        }

        var full = await ReadAsync(_company, $"/api/inventory/documents/{document}");
        var entered = Assert.Single(full.GetProperty("lines").EnumerateArray());
        var reversed = Assert.Single(full.GetProperty("reversalLines").EnumerateArray());
        Assert.Equal("2", Trimmed(entered.GetProperty("quantity")));
        Assert.Equal("20", Trimmed(entered.GetProperty("totalCost").GetProperty("amount")));
        Assert.Equal("-2", Trimmed(reversed.GetProperty("quantity")));
        Assert.Equal("-20", Trimmed(reversed.GetProperty("totalCost").GetProperty("amount")));
        Assert.Equal(product, reversed.GetProperty("productId").GetGuid());

        var row = Assert.Single((await ReadAsync(_company, "/api/inventory/documents?kind=opening")).GetProperty("items").EnumerateArray());
        Assert.Equal(1, row.GetProperty("lineCount").GetInt32());
        Assert.False(row.GetProperty("hasZeroCost").GetBoolean());
        Assert.Equal(full.GetProperty("reversalDocumentId").GetGuid(), row.GetProperty("reversalDocumentId").GetGuid());
        Assert.NotEqual(JsonValueKind.Null, row.GetProperty("cancelledAt").ValueKind);
    }

    [Fact]
    public async Task A_company_cannot_cancel_anothers_opening()
    {
        var warehouse = await _company.CreateWarehouseAsync();
        var product = await ProductAsync(_company, "P-1");
        var document = await OpenedAsync(warehouse, _today, Line(product, "1", "10.00"));
        var before = await StockSnapshotAsync();
        await using var stranger = await OpenCompanyAsync("AZ", "AZN");

        var refused = await BffHarness.PostJsonAsync(stranger.Client, CancelRoute(document), new { });

        Assert.Equal(HttpStatusCode.NotFound, refused.StatusCode);
        Assert.Equal(before, await StockSnapshotAsync());
        await AssertNothingPostedAsync(stranger);
    }

    /// <summary>For each account the company's journal touches, whether its debits equal its credits.</summary>
    private async Task<List<string>> OpeningAccountsBalancedAsync()
    {
        await using var owner = await OwnerAsync();
        return await TestDatabase.StringsAsync(
            owner,
            $"""
            SELECT (sum(l.debit) = sum(l.credit))::text FROM ledger.journal_lines l
              JOIN ledger.journal_entries e ON e.id = l.entry_id
             WHERE e.tenant_id = '{_company.Tenant.Value}' AND e.source_type = 'inventory.opening' GROUP BY l.account_code
            """,
            Ct);
    }

    private async Task DeliverAsync(StockMoved message)
    {
        await using var scope = _harness.Factory.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<IMessageBus>().InvokeAsync(message, Ct);
    }

    private static string CancelRoute(Guid document) => $"{Route}/{document}/cancel";

    private static string Trimmed(JsonElement amount) =>
        decimal.Parse(amount.GetString()!, System.Globalization.CultureInfo.InvariantCulture)
            .ToString("0.####", System.Globalization.CultureInfo.InvariantCulture);

    [Fact]
    public async Task An_opening_and_its_cancel_take_the_chosen_employee_or_the_users_own_and_refuse_a_stranger()
    {
        var warehouse = await _company.CreateWarehouseAsync();
        var product = await ProductAsync(_company, "P-1");
        var created = await _company.PostJsonAsync("/api/identity/employees", new { name = "Aysel" });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var aysel = (await created.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();

        var refused = await BffHarness.PostJsonAsync(
            _company.Client,
            Route,
            new { warehouseId = warehouse, asOf = Iso(_today), lines = new[] { Line(product, "1", "10.00") }, employeeId = Guid.CreateVersion7() });
        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        Assert.Contains("identity.employee_unknown", await refused.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);

        var opened = await PostedAsync(await BffHarness.PostJsonAsync(
            _company.Client,
            Route,
            new { warehouseId = warehouse, asOf = Iso(_today), lines = new[] { Line(product, "1", "10.00") }, employeeId = aysel }));
        Assert.Equal(aysel, opened.GetProperty("employeeId").GetGuid());
        Assert.Equal("Aysel", opened.GetProperty("employeeName").GetString());
        var document = opened.GetProperty("documentId").GetGuid();

        var stranger = await BffHarness.PostJsonAsync(_company.Client, CancelRoute(document), new { employeeId = Guid.CreateVersion7() });
        Assert.Equal(HttpStatusCode.BadRequest, stranger.StatusCode);
        Assert.Contains("identity.employee_unknown", await stranger.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
        Assert.Equal(JsonValueKind.Null, (await ReadAsync(_company, $"/api/inventory/documents/{document}")).GetProperty("cancelledAt").ValueKind);

        // No employee sent: the signed-in user's own record is stamped on the cancel, while the document keeps its own employee.
        JsonElement cancelled = default;
        await _company.TrackedAsync(async () => cancelled = await CancelledAsync(await CancelAsync(document)));
        Assert.Equal(aysel, cancelled.GetProperty("employeeId").GetGuid());
        Assert.NotEqual(aysel, cancelled.GetProperty("cancelledEmployeeId").GetGuid());
        Assert.False(string.IsNullOrWhiteSpace(cancelled.GetProperty("cancelledEmployeeName").GetString()));

        await using var app = await TestDatabase.OpenAppConnectionAsync(postgres.AppConnectionString, _company.Tenant, Ct);
        foreach (var change in new[] { "cancelled_employee_id = gen_random_uuid()", "cancelled_employee_name = 'Someone else'", "cancelled_employee_id = NULL", "employee_name = 'Someone else'" })
        {
            await RefusedAsync(app, $"UPDATE inventory.stock_documents SET {change} WHERE id = '{document}'", PostgresErrorCodes.RestrictViolation);
        }
    }

    private Task<HttpResponseMessage> CancelAsync(Guid document) =>
        BffHarness.PostJsonAsync(_company.Client, CancelRoute(document), new { });

    private async Task<Guid> OpenedAsync(Guid warehouse, DateOnly asOf, params object[] lines) =>
        (await PostedAsync(await OpenAsync(_company, warehouse, asOf, lines))).GetProperty("documentId").GetGuid();

    private static async Task<JsonElement> CancelledAsync(HttpResponseMessage response)
    {
        var body = await response.Content.ReadAsStringAsync(Ct);
        Assert.True(response.StatusCode == HttpStatusCode.OK, $"{(int)response.StatusCode} {body}");
        return JsonDocument.Parse(body).RootElement.Clone();
    }

    /// <summary>Every movement, balance and cancel column of the company, to show that a refusal or a fault wrote nothing.</summary>
    private async Task<List<string>> StockSnapshotAsync()
    {
        await using var owner = await OwnerAsync();
        var tenant = _company.Tenant.Value;
        return await TestDatabase.StringsAsync(
            owner,
            $"""
            SELECT 'movement|' || id::text FROM inventory.stock_movements WHERE tenant_id = '{tenant}'
            UNION ALL SELECT 'balance|' || product_id::text || '|' || quantity::text || '|' || total_cost::text || '|' || last_unit_cost::text
              FROM inventory.stock_balances WHERE tenant_id = '{tenant}' AND (quantity <> 0 OR total_cost <> 0 OR last_unit_cost <> 0)
            UNION ALL SELECT 'document|' || id::text || '|' || coalesce(cancelled_at::text, 'live')
              FROM inventory.stock_documents WHERE tenant_id = '{tenant}'
             ORDER BY 1
            """,
            Ct);
    }

    private static async Task LockBalanceAsync(NpgsqlConnection connection, Guid warehouse, Guid product)
    {
        await using var command = new NpgsqlCommand(
            $"SELECT 1 FROM inventory.stock_balances WHERE warehouse_id = '{warehouse}' AND product_id = '{product}' FOR UPDATE",
            connection);
        Assert.NotNull(await command.ExecuteScalarAsync(Ct));
    }

    /// <summary>Waits until <paramref name="count"/> sessions are queued, directly or in a chain, behind the session <paramref name="holder"/>.</summary>
    private async Task WaitForBlockedAsync(int holder, int count)
    {
        await using var owner = await OwnerAsync();
        var sql = $"""
            WITH RECURSIVE waiting(pid) AS (
                SELECT pid FROM pg_stat_activity WHERE {holder} = ANY(pg_blocking_pids(pid))
                UNION
                SELECT activity.pid FROM pg_stat_activity activity JOIN waiting ON waiting.pid = ANY(pg_blocking_pids(activity.pid)))
            SELECT count(*) FROM waiting
            """;
        await Eventually.UntilAsync(
            token => TestDatabase.CountAsync(owner, sql, token),
            waiting => waiting >= count,
            $"{count} session(s) queued behind the lock",
            Ct);
    }
}
