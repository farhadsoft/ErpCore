using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ErpCore.Infrastructure.Tenancy;
using ErpCore.IntegrationTests.Auth;
using ErpCore.IntegrationTests.Sales;
using ErpCore.Modules.Inventory.Application;
using ErpCore.Modules.Inventory.Contracts;
using ErpCore.Modules.Inventory.Domain;
using ErpCore.Modules.Inventory.Infrastructure;
using ErpCore.SharedKernel;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace ErpCore.IntegrationTests.Inventory;

/// <summary>
/// Numbered stock documents (GH #772, PR B): a receipt, issue or transfer posted on the inventory routes gets a header and a gapless
/// number per company, kind and year (<c>MD</c>, <c>MX</c>, <c>YR</c>; a count gets <c>IV</c>), dated by the same clock read as its
/// movements. Sales posts stock without a header. A posted header never changes its number or its status.
///
/// The host is shared by the class; every Fact opens its own company, because the Facts assert the first numbers of a series.
/// </summary>
public sealed class StockDocumentTests(PostgresFixture postgres, SharedHost host) : IAsyncLifetime, IClassFixture<SharedHost>, IClassFixture<PostgresFixture>
{
    private BffHarness _harness = null!;

    private SalesHarness _company = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private int Year => CompanyTime.Today(_harness.Clock.UtcNow, "Europe/Warsaw").Year;

    private string Today => CompanyTime.Today(_harness.Clock.UtcNow, "Europe/Warsaw").ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    public async ValueTask InitializeAsync()
    {
        _harness = await host.EnsureStartedAsync(postgres);
        _company = SalesHarness.OnHost(_harness, "docs");
        await _company.InitializeAsync();
    }

    public async ValueTask DisposeAsync() => await _company.DisposeAsync();

    [Fact]
    public async Task A_posted_receipt_answers_its_number_and_date()
    {
        var warehouse = await _company.CreateWarehouseAsync();
        var product = await _company.CreateProductAsync();

        var posted = await PostedAsync(await ReceiveAsync(_company, warehouse, product, 5m, 10.00m));

        Assert.Equal($"MD/{Year}/0001", posted.GetProperty("number").GetString());
        Assert.Equal(Today, posted.GetProperty("documentDate").GetString());
        Assert.Equal("posted", posted.GetProperty("status").GetString());
        Assert.Empty(posted.GetProperty("warnings").EnumerateArray());

        var document = posted.GetProperty("documentId").GetGuid();
        await using var owner = await OwnerAsync();
        Assert.Equal(
            [$"MD/{Year}/0001|receipt|posted|{Today}"],
            await TestDatabase.StringsAsync(
                owner,
                $"SELECT number || '|' || kind || '|' || status || '|' || document_date::text FROM inventory.stock_documents WHERE id = '{document}'",
                Ct));

        // The audit trail holds the header with its number.
        var audited = await TestDatabase.StringsAsync(
            owner,
            $"SELECT changes::text FROM audit.entries WHERE tenant_id = '{_company.Tenant.Value}' AND entity_type = 'StockDocument' AND entity_id = '{document}'",
            Ct);
        Assert.Contains($"MD/{Year}/0001", Assert.Single(audited), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_refused_posting_on_a_committed_caller_transaction_leaves_no_gap()
    {
        var warehouse = await _company.CreateWarehouseAsync();
        var product = await _company.CreateProductAsync();

        // The issue is refused after its number was taken: the balance is locked and short. The caller's transaction then commits.
        await using (var caller = await OpenCallerAsync())
        {
            var stock = caller.Services.GetRequiredService<StockPostingService>();
            var refused = await stock.PostDocumentAsync(
                Issue(warehouse, product, 1m),
                StockDocumentId.New(),
                StockDocumentSeries.Issue,
                asOf: null,
                caller.Transaction,
                Ct);
            Assert.Equal("inventory.insufficient_stock", refused.Error?.Code);
            await caller.Transaction.CommitAsync(Ct);
        }

        await _company.ReceiveAsync(warehouse, product, 5m, 10.00m);
        var issued = await PostedAsync(await IssueAsync(_company, warehouse, product, 1m));

        Assert.Equal($"MX/{Year}/0001", issued.GetProperty("number").GetString());
    }

    [Fact]
    public async Task A_replayed_key_returns_the_same_number_and_posts_nothing()
    {
        var warehouse = await _company.CreateWarehouseAsync();
        var product = await _company.CreateProductAsync();
        var key = Guid.NewGuid().ToString();

        var first = await ReceiveAsync(_company, warehouse, product, 5m, 10.00m, key);
        var replay = await ReceiveAsync(_company, warehouse, product, 5m, 10.00m, key);

        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        Assert.Equal(HttpStatusCode.Created, replay.StatusCode);
        Assert.Equal("true", Assert.Single(replay.Headers.GetValues("Idempotent-Replay")));
        Assert.Equal(await first.Content.ReadAsStringAsync(Ct), await replay.Content.ReadAsStringAsync(Ct));
        Assert.Equal($"MD/{Year}/0001", (await PostedAsync(replay)).GetProperty("number").GetString());

        await using var owner = await OwnerAsync();
        Assert.Equal(1, await CountAsync(owner, "SELECT count(*) FROM inventory.stock_movements WHERE tenant_id = '{0}'"));
        Assert.Equal(1, await CountAsync(owner, "SELECT count(*) FROM inventory.stock_documents WHERE tenant_id = '{0}'"));
        Assert.Equal(1, await CountAsync(owner, "SELECT last_value FROM numbering.number_series WHERE tenant_id = '{0}' AND code = 'MD'"));
    }

    [Fact]
    public async Task Two_receipts_at_once_get_two_numbers()
    {
        var warehouse = await _company.CreateWarehouseAsync();
        var first = await _company.CreateProductAsync("P-1");
        var second = await _company.CreateProductAsync("P-2");

        // The series exists before the race, so the two posts meet on its row and not on its creation.
        Assert.Equal($"MD/{Year}/0001", (await PostedAsync(await ReceiveAsync(_company, warehouse, first, 1m, 10.00m))).GetProperty("number").GetString());

        var answers = await Task.WhenAll(
            ReceiveAsync(_company, warehouse, first, 1m, 10.00m),
            ReceiveAsync(_company, warehouse, second, 1m, 10.00m));

        var numbers = new List<string>();
        foreach (var answer in answers)
        {
            numbers.Add((await PostedAsync(answer)).GetProperty("number").GetString()!);
        }

        Assert.Equal([$"MD/{Year}/0002", $"MD/{Year}/0003"], numbers.Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task A_company_sees_only_its_own_stock_documents()
    {
        var warehouse = await _company.CreateWarehouseAsync();
        var product = await _company.CreateProductAsync();
        var document = (await PostedAsync(await ReceiveAsync(_company, warehouse, product, 1m, 10.00m))).GetProperty("documentId").GetGuid();

        await using var stranger = SalesHarness.OnHost(_harness, "docs-stranger");
        await stranger.InitializeAsync();

        await using (var own = await TestDatabase.OpenAppConnectionAsync(postgres.AppConnectionString, _company.Tenant, Ct))
        {
            Assert.Equal(1, await TestDatabase.CountAsync(own, $"SELECT count(*) FROM inventory.stock_documents WHERE id = '{document}'", Ct));
        }

        await using (var foreign = await TestDatabase.OpenAppConnectionAsync(postgres.AppConnectionString, stranger.Tenant, Ct))
        {
            Assert.Equal(0, await TestDatabase.CountAsync(foreign, "SELECT count(*) FROM inventory.stock_documents", Ct));
        }

        // Another company's warehouse or product in the body posts nothing and numbers nothing.
        var strangerProduct = await stranger.CreateProductAsync();
        var strangerWarehouse = await stranger.CreateWarehouseAsync();
        foreach (var refused in new[]
                 {
                     await ReceiveAsync(stranger, warehouse, strangerProduct, 1m, 10.00m),
                     await ReceiveAsync(stranger, strangerWarehouse, product, 1m, 10.00m),
                 })
        {
            Assert.True(
                refused.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.UnprocessableEntity,
                $"{(int)refused.StatusCode} {await refused.Content.ReadAsStringAsync(Ct)}");
        }

        await using var owner = await OwnerAsync();
        Assert.Equal(0, await TestDatabase.CountAsync(owner, $"SELECT count(*) FROM inventory.stock_documents WHERE tenant_id = '{stranger.Tenant.Value}'", Ct));
    }

    [Fact]
    public async Task A_sales_invoice_posts_stock_without_a_stock_document()
    {
        var warehouse = await _company.CreateWarehouseAsync();
        var product = await _company.CreateProductAsync();
        var customer = await _company.CreateCustomerAsync();
        await _company.ReceiveAsync(warehouse, product, 10m, 10.00m);

        var invoice = await _company.DraftAsync(customer, warehouse, product, 3m, 20.00m);
        await _company.PostAndReadAsync(invoice);

        await using var owner = await OwnerAsync();
        Assert.Equal(1, await CountAsync(owner, "SELECT count(*) FROM inventory.stock_movements WHERE tenant_id = '{0}' AND source_key LIKE 'sales:%'"));
        Assert.Equal(
            ["receipt"],
            await TestDatabase.StringsAsync(owner, $"SELECT kind FROM inventory.stock_documents WHERE tenant_id = '{_company.Tenant.Value}'", Ct));
    }

    [Fact]
    public async Task A_posted_count_gets_an_IV_number_even_without_differences()
    {
        var warehouse = await _company.CreateWarehouseAsync();
        var product = await _company.CreateProductAsync();
        await _company.ReceiveAsync(warehouse, product, 10m, 10.00m);

        var count = await CreatedAsync(_company.PostJsonAsync(
            "/api/inventory/counts",
            new { warehouseId = warehouse, lines = new[] { new { productId = product, countedQuantity = "10" } } }));
        var posted = await _company.PostJsonAsync($"/api/inventory/counts/{count}/post", new { });

        Assert.Equal(HttpStatusCode.OK, posted.StatusCode);
        var body = await posted.Content.ReadFromJsonAsync<JsonElement>(Ct);
        Assert.Equal($"IV/{Year}/0001", body.GetProperty("number").GetString());
        Assert.Equal(Today, body.GetProperty("documentDate").GetString());
        Assert.Equal(JsonValueKind.Null, body.GetProperty("documentId").ValueKind);

        // The number and the date of a posted count are kept.
        await using var app = await TestDatabase.OpenAppConnectionAsync(postgres.AppConnectionString, _company.Tenant, Ct);
        foreach (var change in new[] { $"number = 'IV/{Year}/0099'", "document_date = document_date - 1" })
        {
            var refused = await Assert.ThrowsAsync<PostgresException>(() => TestDatabase.ExecuteAsync(
                app,
                $"UPDATE inventory.stock_counts SET {change} WHERE id = '{count}'",
                Ct));
            Assert.True(refused.SqlState == PostgresErrorCodes.RestrictViolation, $"{change}: {refused.SqlState} {refused.MessageText}");
        }
    }

    [Fact]
    public async Task A_transfer_gets_a_YR_number()
    {
        var source = await _company.CreateWarehouseAsync("MAIN");
        var target = await _company.CreateWarehouseAsync("SECOND");
        var product = await _company.CreateProductAsync();
        await _company.ReceiveAsync(source, product, 5m, 10.00m);

        var moved = await PostedAsync(await TransferAsync(_company, source, target, product, 2m));

        Assert.Equal($"YR/{Year}/0001", moved.GetProperty("number").GetString());
        await using var owner = await OwnerAsync();
        Assert.Equal(
            [$"transfer|{source}|{target}"],
            await TestDatabase.StringsAsync(
                owner,
                $"SELECT kind || '|' || warehouse_id || '|' || target_warehouse_id FROM inventory.stock_documents WHERE id = '{moved.GetProperty("documentId").GetGuid()}'",
                Ct));
    }

    [Fact]
    public async Task A_receipt_and_a_transfer_at_once_both_post()
    {
        var source = await _company.CreateWarehouseAsync("MAIN");
        var target = await _company.CreateWarehouseAsync("SECOND");
        var moved = await _company.CreateProductAsync("P-1");
        var received = await _company.CreateProductAsync("P-2");
        await _company.ReceiveAsync(source, moved, 5m, 10.00m, Today);

        var answers = await Task.WhenAll(
            ReceiveAsync(_company, source, received, 1m, 10.00m),
            TransferAsync(_company, source, target, moved, 2m));

        Assert.Equal($"MD/{Year}/0002", (await PostedAsync(answers[0])).GetProperty("number").GetString());
        Assert.Equal($"YR/{Year}/0001", (await PostedAsync(answers[1])).GetProperty("number").GetString());
    }

    [Fact]
    public async Task A_zero_cost_receipt_halves_the_average()
    {
        var warehouse = await _company.CreateWarehouseAsync();
        var product = await _company.CreateProductAsync();
        await _company.ReceiveAsync(warehouse, product, 100m, 4.00m);
        await _company.ReceiveAsync(warehouse, product, 100m, 0m);

        var issued = await PostedAsync(await IssueAsync(_company, warehouse, product, 100m));

        var movement = Assert.Single(issued.GetProperty("movements").EnumerateArray());
        Assert.Equal(2.00m, SalesHarness.Amount(movement.GetProperty("unitCost")));
        Assert.Equal(200.00m, Math.Abs(SalesHarness.Amount(movement.GetProperty("totalCost").GetProperty("amount"))));
    }

    [Fact]
    public async Task Zero_costs_answer_warnings()
    {
        var warehouse = await _company.CreateWarehouseAsync();
        var free = await _company.CreateProductAsync("P-1");
        var paid = await _company.CreateProductAsync("P-2");
        var empty = await _company.CreateProductAsync("P-3");
        var key = Guid.NewGuid().ToString();

        Assert.Equal(["unit_cost_zero"], Warnings(await PostedAsync(await ReceiveAsync(_company, warehouse, free, 1m, 0m, key))));
        Assert.Equal(["unit_cost_zero"], Warnings(await PostedAsync(await ReceiveAsync(_company, warehouse, free, 1m, 0m, key))));
        Assert.Empty(Warnings(await PostedAsync(await ReceiveAsync(_company, warehouse, paid, 1m, 2.5m))));

        // An issue below zero of a product never received is costed at its last unit cost, which is 0.
        Assert.Equal(HttpStatusCode.OK, (await _company.PutJsonAsync("/api/inventory/settings", new { allowNegativeStock = true })).StatusCode);
        Assert.Equal(["issue_cost_zero"], Warnings(await PostedAsync(await IssueAsync(_company, warehouse, empty, 1m))));
    }

    [Fact]
    public async Task The_same_source_key_twice_at_once_consumes_one_number()
    {
        var warehouse = await _company.CreateWarehouseAsync();
        var product = await _company.CreateProductAsync();
        var body = new
        {
            warehouseId = warehouse,
            sourceKey = "import:2026-001",
            lines = new[] { new { productId = product, quantity = "1", unitCost = "10.00" } },
        };

        var answers = await Task.WhenAll(
            _company.PostJsonAsync("/api/inventory/receipts", body),
            _company.PostJsonAsync("/api/inventory/receipts", body));

        var statuses = answers.Select(answer => answer.StatusCode).Order().ToArray();
        Assert.Equal(HttpStatusCode.Created, statuses[0]);
        Assert.NotEqual(HttpStatusCode.Created, statuses[1]);
        Assert.Equal("inventory.already_posted", await SalesHarness.CodeOf(answers.Single(answer => answer.StatusCode != HttpStatusCode.Created)));

        await using var owner = await OwnerAsync();
        Assert.Equal(1, await CountAsync(owner, "SELECT last_value FROM numbering.number_series WHERE tenant_id = '{0}' AND code = 'MD'"));
    }

    [Fact]
    public async Task A_fault_after_the_number_consumes_none()
    {
        var warehouse = await _company.CreateWarehouseAsync();
        var product = await _company.CreateProductAsync();

        var employee = await EmployeeAsync();

        // GH #38: the header save, the one that commits, is cancelled after the movements and the number are in the transaction.
        await using (var caller = await OpenScopeAsync())
        {
            var documents = caller.ServiceProvider.GetRequiredService<IStockDocumentService>();
            using var cancelled = new CancellationTokenSource();
            using (StockPostingTests.SaveChangesCanceller.Arm(caller.ServiceProvider.GetRequiredService<InventoryDbContext>(), cancelled))
            {
                await Assert.ThrowsAnyAsync<OperationCanceledException>(
                    async () => await documents.PostAsync(Receipt(warehouse, product, 1m, 10.00m), employee, null, cancelled.Token));
            }
        }

        var posted = await PostedAsync(await ReceiveAsync(_company, warehouse, product, 1m, 10.00m));

        Assert.Equal($"MD/{Year}/0001", posted.GetProperty("number").GetString());
        await using var owner = await OwnerAsync();
        Assert.Equal(1, await CountAsync(owner, "SELECT count(*) FROM inventory.stock_movements WHERE tenant_id = '{0}'"));
    }

    [Fact]
    public async Task An_answer_stored_before_the_change_replays_unchanged()
    {
        var warehouse = await _company.CreateWarehouseAsync();
        var product = await _company.CreateProductAsync();
        var key = Guid.NewGuid().ToString();
        var first = await PostedAsync(await ReceiveAsync(_company, warehouse, product, 1m, 10.00m, key));

        // The answer as a server before the change stored it: no number, no date, no status, no warnings.
        var old = $$"""{"documentId":"{{first.GetProperty("documentId").GetGuid()}}","movements":[]}""";
        await using (var owner = await OwnerAsync())
        {
            await using var command = new NpgsqlCommand("UPDATE inventory.idempotency_keys SET body = @body WHERE tenant_id = @tenant AND key = @key", owner);
            command.Parameters.AddWithValue("body", old);
            command.Parameters.AddWithValue("tenant", _company.Tenant.Value);
            command.Parameters.AddWithValue("key", key);
            Assert.Equal(1, await command.ExecuteNonQueryAsync(Ct));
        }

        var replay = await ReceiveAsync(_company, warehouse, product, 1m, 10.00m, key);

        Assert.Equal(HttpStatusCode.Created, replay.StatusCode);
        Assert.Equal(old, await replay.Content.ReadAsStringAsync(Ct));
    }

    [Fact]
    public async Task A_posted_number_cannot_be_changed()
    {
        var warehouse = await _company.CreateWarehouseAsync();
        var product = await _company.CreateProductAsync();
        var document = (await PostedAsync(await ReceiveAsync(_company, warehouse, product, 1m, 10.00m))).GetProperty("documentId").GetGuid();

        await using var app = await TestDatabase.OpenAppConnectionAsync(postgres.AppConnectionString, _company.Tenant, Ct);
        var refused = await Assert.ThrowsAsync<PostgresException>(() => TestDatabase.ExecuteAsync(
            app,
            $"UPDATE inventory.stock_documents SET number = 'MD/{Year}/0099' WHERE id = '{document}'",
            Ct));
        Assert.Equal(PostgresErrorCodes.RestrictViolation, refused.SqlState);

        // The trigger holds for every role, the owner too.
        await using var owner = await OwnerAsync();
        var ownerRefused = await Assert.ThrowsAsync<PostgresException>(() => TestDatabase.ExecuteAsync(
            owner,
            $"UPDATE inventory.stock_documents SET number = 'MD/{Year}/0099' WHERE id = '{document}'",
            Ct));
        Assert.Equal(PostgresErrorCodes.RestrictViolation, ownerRefused.SqlState);

        // Every other column of the record is kept too: the id ties the header to its movements, and who created and posted it, and when.
        foreach (var change in new[]
                 {
                     "kind = 'issue'",
                     "document_date = document_date - 1",
                     $"warehouse_id = '{Guid.CreateVersion7()}'",
                     $"target_warehouse_id = '{Guid.CreateVersion7()}'",
                     $"id = '{Guid.CreateVersion7()}'",
                     "posted_at = posted_at - interval '1 day'",
                     $"posted_by = '{Guid.CreateVersion7()}'",
                     "created_at = created_at - interval '1 day'",
                     $"created_by = '{Guid.CreateVersion7()}'",
                 })
        {
            var columnRefused = await Assert.ThrowsAsync<PostgresException>(() => TestDatabase.ExecuteAsync(
                app,
                $"UPDATE inventory.stock_documents SET {change} WHERE id = '{document}'",
                Ct));
            Assert.True(columnRefused.SqlState == PostgresErrorCodes.RestrictViolation, $"{change}: {columnRefused.SqlState} {columnRefused.MessageText}");
        }

        // Not even the owner deletes a posted document.
        var deleteRefused = await Assert.ThrowsAsync<PostgresException>(() => TestDatabase.ExecuteAsync(
            owner,
            $"DELETE FROM inventory.stock_documents WHERE id = '{document}'",
            Ct));
        Assert.Equal(PostgresErrorCodes.RestrictViolation, deleteRefused.SqlState);

        // The deletion mark stays changeable on a posted document; its comment does not (GH #81).
        await TestDatabase.ExecuteAsync(
            app,
            $"UPDATE inventory.stock_documents SET deletion_marked = true WHERE id = '{document}'",
            Ct);
        await using var read = await OwnerAsync();
        Assert.Equal(
            1L,
            await TestDatabase.CountAsync(
                read,
                $"SELECT count(*) FROM inventory.stock_documents WHERE id = '{document}' AND deletion_marked",
                Ct));
    }

    [Fact]
    public async Task A_posted_header_cannot_go_back_to_draft()
    {
        // A document older than the headers: posted, with no number, so only the status rule can refuse the change.
        var warehouse = await _company.CreateWarehouseAsync();
        var document = Guid.CreateVersion7();
        await using (var owner = await OwnerAsync())
        {
            await TestDatabase.ExecuteAsync(
                owner,
                $"""
                INSERT INTO inventory.stock_documents (id, tenant_id, kind, status, number, document_date, warehouse_id, deletion_marked, created_at, posted_at)
                VALUES ('{document}', '{_company.Tenant.Value}', 'receipt', 'posted', NULL, DATE '2026-11-01', '{warehouse}', false, now(), now())
                """,
                Ct);
        }

        await using var app = await TestDatabase.OpenAppConnectionAsync(postgres.AppConnectionString, _company.Tenant, Ct);
        var refused = await Assert.ThrowsAsync<PostgresException>(() => TestDatabase.ExecuteAsync(
            app,
            $"UPDATE inventory.stock_documents SET status = 'draft' WHERE id = '{document}'",
            Ct));
        Assert.Equal(PostgresErrorCodes.RestrictViolation, refused.SqlState);
    }

    /// <summary>
    /// The mark "on the way" of a posted transfer changes one way only, from open to closed (ERPCO-695). A transfer posted in one step
    /// has none and never gets one.
    /// </summary>
    [Theory]
    [InlineData("transit_state = 'open'")]
    [InlineData("transit_state = 'closed'")]
    public async Task The_on_the_way_mark_of_a_one_step_transfer_cannot_be_set_by_hand(string change)
    {
        var document = await TransferredAsync(inTwoSteps: false);

        await RefusedByHandAsync(document.Id, change);
    }

    [Fact]
    public async Task The_on_the_way_mark_of_a_two_step_transfer_only_closes()
    {
        var document = await TransferredAsync(inTwoSteps: true);

        // Open: it cannot be taken away.
        await RefusedByHandAsync(document.Id, "transit_state = NULL");

        // The receipt of everything closes it.
        var received = await ReceiveSentAsync(document.Id);
        Assert.True(received.StatusCode == HttpStatusCode.OK, await received.Content.ReadAsStringAsync(Ct));

        // Closed: it is never open again and never taken away, or the same goods could be received once more.
        await RefusedByHandAsync(document.Id, "transit_state = 'open'");
        await RefusedByHandAsync(document.Id, "transit_state = NULL");
    }

    /// <summary>What a missing rule costs: the goods of a one-step transfer are in the target already, and are never received again.</summary>
    [Fact]
    public async Task The_goods_of_a_one_step_transfer_are_never_taken_in_twice()
    {
        var document = await TransferredAsync(inTwoSteps: false);
        await using (var app = await TestDatabase.OpenAppConnectionAsync(postgres.AppConnectionString, _company.Tenant, Ct))
        {
            try
            {
                await TestDatabase.ExecuteAsync(app, $"UPDATE inventory.stock_documents SET transit_state = 'open' WHERE id = '{document.Id}'", Ct);
            }
            catch (PostgresException refused) when (refused.SqlState == PostgresErrorCodes.RestrictViolation)
            {
                // Refused: the receipt below finds a transfer that is not on the way.
            }
        }

        var received = await ReceiveSentAsync(document.Id);

        Assert.False(received.IsSuccessStatusCode, await received.Content.ReadAsStringAsync(Ct));
        await using var owner = await OwnerAsync();
        Assert.Equal(
            1L,
            await TestDatabase.CountAsync(
                owner,
                $"SELECT count(*) FROM inventory.stock_balances WHERE warehouse_id = '{document.Target}' AND product_id = '{document.Product}' AND quantity = 2",
                Ct));
    }

    /// <summary>
    /// The guard of posted documents names the columns it keeps, so a column added later is changeable until someone adds it there.
    /// This reads the table's columns: each one is refused, or is on the short list of allowed changes.
    /// </summary>
    [Fact]
    public async Task Every_column_of_a_posted_document_is_kept_or_on_the_list_of_allowed_changes()
    {
        // Allowed on a posted document: the deletion mark; a cancellation, once (so this document is a cancelled one, where its columns
        // are kept too); transit_state from open to closed (null here, so no change of it is allowed).
        string[] allowed = ["deletion_marked"];
        // The row is written by hand: a cancelled opening document, which this company's country cannot post.
        var warehouse = await _company.CreateWarehouseAsync();
        var document = Guid.CreateVersion7();
        await using var owner = await OwnerAsync();
        await TestDatabase.ExecuteAsync(
            owner,
            $"""
            INSERT INTO inventory.stock_documents (id, tenant_id, kind, status, number, document_date, warehouse_id, deletion_marked, created_at, posted_at, cancelled_at, cancelled_by, reversal_document_id)
            VALUES ('{document}', '{_company.Tenant.Value}', 'opening', 'posted', 'IQ/{Year}/0001', DATE '{Today}', '{warehouse}', false, now(), now(), now(), '{Guid.CreateVersion7()}', '{Guid.CreateVersion7()}')
            """,
            Ct);

        var columns = new List<(string Name, string Type)>();
        await using (var command = owner.CreateCommand())
        {
            command.CommandText =
                "SELECT column_name, data_type FROM information_schema.columns WHERE table_schema = 'inventory' AND table_name = 'stock_documents'";
            await using var reader = await command.ExecuteReaderAsync(Ct);
            while (await reader.ReadAsync(Ct))
            {
                columns.Add((reader.GetString(0), reader.GetString(1)));
            }
        }

        Assert.Contains(columns, column => column.Name == "transit_state");

        // Row-level security keeps the tenant from the application: no other company's id can be written.
        await using var app = await TestDatabase.OpenAppConnectionAsync(postgres.AppConnectionString, _company.Tenant, Ct);
        var moved = await Assert.ThrowsAsync<PostgresException>(() => TestDatabase.ExecuteAsync(
            app,
            $"UPDATE inventory.stock_documents SET tenant_id = '{Guid.CreateVersion7()}' WHERE id = '{document}'",
            Ct));
        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, moved.SqlState);

        foreach (var (name, type) in columns.Where(column => column.Name != "tenant_id" && !allowed.Contains(column.Name)))
        {
            var other = type switch
            {
                "uuid" => $"'{Guid.CreateVersion7()}'",
                "text" or "character varying" => "'x'",
                "integer" => "99",
                "date" => "DATE '2000-01-01'",
                "timestamp with time zone" => "TIMESTAMPTZ '2000-01-01 00:00:00+00'",
                _ => throw new InvalidOperationException($"{name}: add a changed value for the type {type}."),
            };

            var refused = await Record.ExceptionAsync(() => TestDatabase.ExecuteAsync(
                app,
                $"UPDATE inventory.stock_documents SET {name} = {other} WHERE id = '{document}'",
                Ct));
            Assert.True(
                refused is PostgresException { SqlState: PostgresErrorCodes.RestrictViolation },
                $"{name} of a posted document can be changed: {refused?.Message ?? "no refusal"}");
        }
    }

    [Fact]
    public async Task Every_non_sales_movement_has_a_header()
    {
        var source = await _company.CreateWarehouseAsync("MAIN");
        var target = await _company.CreateWarehouseAsync("SECOND");
        var product = await _company.CreateProductAsync();
        var customer = await _company.CreateCustomerAsync();

        await _company.ReceiveAsync(source, product, 10m, 10.00m);
        await PostedAsync(await IssueAsync(_company, source, product, 1m));
        await PostedAsync(await TransferAsync(_company, source, target, product, 2m));
        var count = await CreatedAsync(_company.PostJsonAsync(
            "/api/inventory/counts",
            new { warehouseId = target, lines = new[] { new { productId = product, countedQuantity = "1" } } }));
        Assert.Equal(HttpStatusCode.OK, (await _company.PostJsonAsync($"/api/inventory/counts/{count}/post", new { })).StatusCode);
        var invoice = await _company.DraftAsync(customer, source, product, 1m, 20.00m);
        await _company.PostAndReadAsync(invoice);

        await using var owner = await OwnerAsync();
        Assert.Equal(
            0,
            await CountAsync(
                owner,
                """
                SELECT count(*) FROM inventory.stock_movements m
                 WHERE m.tenant_id = '{0}'
                   AND (m.source_key IS NULL OR m.source_key NOT LIKE 'sales:%')
                   AND m.kind <> 'count_adjustment'
                   AND NOT EXISTS (SELECT 1 FROM inventory.stock_documents d WHERE d.id = m.document_id AND d.tenant_id = m.tenant_id)
                """));
        Assert.Equal(1, await CountAsync(owner, "SELECT count(*) FROM inventory.stock_movements WHERE tenant_id = '{0}' AND kind = 'count_adjustment'"));
    }

    [Fact]
    public async Task A_post_takes_its_date_and_year_from_one_clock_read()
    {
        var warehouse = await _company.CreateWarehouseAsync();
        var product = await _company.CreateProductAsync();

        // Every read moves the clock a day on: a second read anywhere in a posting gives another date, and on 31 Dec another year.
        var clock = new MovingClock(new DateTimeOffset(2026, 12, 31, 22, 59, 30, TimeSpan.Zero), TimeSpan.FromDays(1));
        var answers = new List<StockDocumentView>();
        var employee = await EmployeeAsync();
        for (var day = 0; day < 2; day++)
        {
            await using var scope = await OpenScopeAsync();
            var stock = Microsoft.Extensions.DependencyInjection.ActivatorUtilities.CreateInstance<StockPostingService>(scope.ServiceProvider, clock);
            var documents = Microsoft.Extensions.DependencyInjection.ActivatorUtilities.CreateInstance<StockDocumentService>(scope.ServiceProvider, stock);
            var posted = await documents.PostAsync(Receipt(warehouse, product, 1m, 10.00m), employee, null, Ct);
            Assert.True(posted.IsSuccess, posted.Error?.Message);
            answers.Add(posted.Value);
        }

        // 22:59 UTC on 31 December is 23:59 the same day for the Polish company, and the next read is 1 January.
        Assert.Equal(new DateOnly(2026, 12, 31), answers[0].DocumentDate);
        Assert.Equal("MD/2026/0001", answers[0].Number);
        Assert.Equal(answers[0].DocumentDate.Year, answers[1].DocumentDate.Year - 1);
        Assert.Equal($"MD/{answers[1].DocumentDate.Year}/0001", answers[1].Number);

        await using var owner = await OwnerAsync();
        foreach (var answer in answers)
        {
            var row = Assert.Single(await TestDatabase.StringsAsync(
                owner,
                $"""
                SELECT d.document_date::text || '|' || m.movement_date::text || '|' || d.number
                  FROM inventory.stock_documents d JOIN inventory.stock_movements m ON m.document_id = d.id
                 WHERE d.id = '{answer.Posting.DocumentId}'
                """,
                Ct));
            var date = answer.DocumentDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            Assert.Equal($"{date}|{date}|MD/{answer.DocumentDate.Year}/0001", row);
        }
    }

    private static IReadOnlyList<string> Warnings(JsonElement posted) =>
        [.. posted.GetProperty("warnings").EnumerateArray().Select(warning => warning.GetString()!)];

    private static StockPosting Receipt(Guid warehouse, Guid product, decimal quantity, decimal unitCost) =>
        new(StockMovementKinds.Receipt, warehouse, null, [new StockPostingLine(product, quantity, unitCost)], null);

    private static StockPosting Issue(Guid warehouse, Guid product, decimal quantity) =>
        new(StockMovementKinds.Issue, warehouse, null, [new StockPostingLine(product, quantity, null)], null);

    private static Task<HttpResponseMessage> ReceiveAsync(SalesHarness company, Guid warehouse, Guid product, decimal quantity, decimal unitCost, string? key = null) =>
        SendAsync(
            company,
            "/api/inventory/receipts",
            new { warehouseId = warehouse, lines = new[] { new { productId = product, quantity = SalesHarness.Text(quantity), unitCost = SalesHarness.Text(unitCost) } } },
            key);

    private static Task<HttpResponseMessage> IssueAsync(SalesHarness company, Guid warehouse, Guid product, decimal quantity) =>
        SendAsync(
            company,
            "/api/inventory/issues",
            new { warehouseId = warehouse, lines = new[] { new { productId = product, quantity = SalesHarness.Text(quantity) } } },
            key: null);

    private static Task<HttpResponseMessage> TransferAsync(SalesHarness company, Guid source, Guid target, Guid product, decimal quantity) =>
        SendAsync(
            company,
            "/api/inventory/transfers",
            new { warehouseId = source, targetWarehouseId = target, lines = new[] { new { productId = product, quantity = SalesHarness.Text(quantity) } } },
            key: null);

    private static Task<HttpResponseMessage> SendAsync(SalesHarness company, string path, object body, string? key) =>
        key is null
            ? company.PostJsonAsync(path, body)
            : BffHarness.PostJsonAsync(company.Client, path, body, new Dictionary<string, string> { ["Idempotency-Key"] = key });

    /// <summary>The body of a 201, failing the test with the refusal when the posting was refused.</summary>
    private static async Task<JsonElement> PostedAsync(HttpResponseMessage response)
    {
        var body = await response.Content.ReadAsStringAsync(Ct);
        Assert.True(response.StatusCode == HttpStatusCode.Created, $"{(int)response.StatusCode} {body}");
        return JsonDocument.Parse(body).RootElement.Clone();
    }

    private static async Task<Guid> CreatedAsync(Task<HttpResponseMessage> request)
    {
        var response = await request;
        Assert.True(response.StatusCode == HttpStatusCode.Created, $"{(int)response.StatusCode} {await response.Content.ReadAsStringAsync(Ct)}");
        return (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();
    }

    /// <summary>2 of the 5 received pieces moved from MAIN to SECOND, in one step or sent for the target to confirm.</summary>
    private async Task<(Guid Id, Guid Target, Guid Product)> TransferredAsync(bool inTwoSteps)
    {
        var source = await _company.CreateWarehouseAsync("MAIN");
        var target = await _company.CreateWarehouseAsync("SECOND");
        var product = await _company.CreateProductAsync();
        await PostedAsync(await ReceiveAsync(_company, source, product, 5m, 10.00m));
        if (inTwoSteps)
        {
            // No settings route turns the switch on yet.
            Assert.Equal(HttpStatusCode.OK, (await _company.PutJsonAsync("/api/inventory/settings", new { allowNegativeStock = false })).StatusCode);
            await using var owner = await OwnerAsync();
            await TestDatabase.ExecuteAsync(
                owner,
                $"UPDATE inventory.settings SET require_transfer_receipt = true WHERE tenant_id = '{_company.Tenant.Value}'",
                Ct);
        }

        var moved = await PostedAsync(await TransferAsync(_company, source, target, product, 2m));
        return (moved.GetProperty("documentId").GetGuid(), target, product);
    }

    private Task<HttpResponseMessage> ReceiveSentAsync(Guid document) =>
        SendAsync(
            _company,
            $"/api/inventory/documents/{document}/receipts",
            new { lines = new[] { new { lineNo = 1, good = "2" } } },
            Guid.NewGuid().ToString());

    private async Task RefusedByHandAsync(Guid document, string change)
    {
        // The trigger holds for every role, so the application's role is enough to show it.
        await using var app = await TestDatabase.OpenAppConnectionAsync(postgres.AppConnectionString, _company.Tenant, Ct);
        var refused = await Assert.ThrowsAsync<PostgresException>(() => TestDatabase.ExecuteAsync(
            app,
            $"UPDATE inventory.stock_documents SET {change} WHERE id = '{document}'",
            Ct));
        Assert.Equal(PostgresErrorCodes.RestrictViolation, refused.SqlState);
    }

    private Task<NpgsqlConnection> OwnerAsync() => TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);

    /// <summary>A count for this Fact's company: <c>{0}</c> in the query is its tenant id.</summary>
    private Task<long> CountAsync(NpgsqlConnection connection, string sql) =>
        TestDatabase.CountAsync(connection, string.Format(CultureInfo.InvariantCulture, sql, _company.Tenant.Value), Ct);

    /// <summary>A named employee: the scopes of these Facts hold a user that is no login, so it has no own record to default to.</summary>
    private async Task<Guid> EmployeeAsync()
    {
        var created = await _company.PostJsonAsync("/api/identity/employees", new { name = "Clerk" });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        return (await created.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();
    }

    /// <summary>A request scope of this company with a user, as the API opens one.</summary>
    private Task<AsyncServiceScope> OpenScopeAsync()
    {
        var scope = _harness.Factory.Services.CreateAsyncScope();
        var tenantContext = scope.ServiceProvider.GetRequiredService<TenantContext>();
        tenantContext.Current = _company.Tenant;
        tenantContext.UserId = Guid.CreateVersion7();
        return Task.FromResult(scope);
    }

    /// <summary>A scope of this company and a transaction of its own on an app connection, the way Sales passes one in.</summary>
    private async Task<Caller> OpenCallerAsync()
    {
        var user = Guid.CreateVersion7();
        var scope = _harness.Factory.Services.CreateAsyncScope();
        var tenantContext = scope.ServiceProvider.GetRequiredService<TenantContext>();
        tenantContext.Current = _company.Tenant;
        tenantContext.UserId = user;
        var connection = await TestDatabase.OpenAppConnectionAsync(postgres.AppConnectionString, _company.Tenant, Ct, user);
        return new Caller(scope, connection, await connection.BeginTransactionAsync(Ct));
    }

    private sealed class Caller(AsyncServiceScope scope, NpgsqlConnection connection, NpgsqlTransaction transaction) : IAsyncDisposable
    {
        public IServiceProvider Services => scope.ServiceProvider;

        public NpgsqlTransaction Transaction => transaction;

        public async ValueTask DisposeAsync()
        {
            await scope.DisposeAsync();
            await transaction.DisposeAsync();
            await connection.DisposeAsync();
        }
    }

    /// <summary>A clock that returns its time and then moves on by a step, on every read.</summary>
    private sealed class MovingClock(DateTimeOffset start, TimeSpan step) : IClock
    {
        private DateTimeOffset _next = start;

        public DateTimeOffset UtcNow
        {
            get
            {
                var now = _next;
                _next = _next.Add(step);
                return now;
            }
        }
    }
}
