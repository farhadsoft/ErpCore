using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ErpCore.Infrastructure.Tenancy;
using ErpCore.IntegrationTests.Auth;
using ErpCore.IntegrationTests.Sales;
using ErpCore.Modules.Inventory.Contracts;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace ErpCore.IntegrationTests.Inventory;

/// <summary>
/// A transfer sent and received in two steps (ERPCO-623): with the company's switch on, a transfer takes the goods out of the source and
/// they are on the way until the receiving side records what arrived. The switch is not in the settings API yet, so the tests set it.
///
/// The host is shared by the class; every Fact opens its own company.
/// </summary>
public sealed partial class TransferReceiptTests(PostgresFixture postgres, SharedHost host) : IAsyncLifetime, IClassFixture<SharedHost>, IClassFixture<PostgresFixture>
{
    private BffHarness _harness = null!;

    private SalesHarness _company = null!;

    private Guid _source;

    private Guid _target;

    private Guid _product;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _harness = await host.EnsureStartedAsync(postgres);
        _company = SalesHarness.OnHost(_harness, "transit");
        await _company.InitializeAsync();
        _source = await _company.CreateWarehouseAsync("MAIN");
        _target = await _company.CreateWarehouseAsync("SHOP");
        _product = await _company.CreateProductAsync();
    }

    public async ValueTask DisposeAsync() => await _company.DisposeAsync();

    [Fact]
    public async Task Goods_sent_are_on_the_way_and_in_neither_warehouse_until_they_are_received()
    {
        await StockAsync(10m, 10.00m);
        await SwitchAsync(on: true);

        var document = await SendAsync(4m);

        await AssertStockAsync(source: 6m, target: 0m);
        var sent = await DocumentAsync(document);
        Assert.Equal("open", sent.GetProperty("transitState").GetString());
        var line = Assert.Single(sent.GetProperty("lines").EnumerateArray());
        Assert.Equal((4m, 0m), (Number(line, "open"), Number(line, "goingBack")));

        foreach (var (warehouse, quantity) in new[] { (_source, "7"), (_target, "1") })
        {
            var refused = await _company.PostJsonAsync(
                "/api/inventory/issues",
                new { warehouseId = warehouse, lines = new[] { new { productId = _product, quantity } } });
            Assert.Equal("inventory.insufficient_stock", await SalesHarness.CodeOf(refused));
        }

        var onTheWay = await ReportAsync();
        var row = Assert.Single(onTheWay.GetProperty("rows").EnumerateArray(), row => IsOnTheWay(row));
        Assert.Equal(("to", "Warehouse SHOP", 4m, 40.00m), (row.GetProperty("onTheWay").GetString(), row.GetProperty("warehouseName").GetString(), Number(row, "quantity"), Number(row, "value")));
        AssertValueAndLedger(onTheWay, 100.00m);
        var dashboard = await ReadAsync("/api/reporting/dashboard");
        Assert.Equal(100.00m, Number(dashboard.GetProperty("stock"), "value"));

        await ReceivedAsync(document, Line(1, good: "4"));

        await AssertStockAsync(source: 6m, target: 4m);
        Assert.Equal("closed", (await DocumentAsync(document)).GetProperty("transitState").GetString());
        var after = await ReportAsync();
        Assert.DoesNotContain(after.GetProperty("rows").EnumerateArray(), IsOnTheWay);
        AssertValueAndLedger(after, 100.00m);
    }

    [Fact]
    public async Task The_target_takes_the_cost_the_goods_were_sent_at_and_not_the_average_of_the_day_they_arrive()
    {
        await StockAsync(10m, 10.00m);
        await SwitchAsync(on: true);
        var document = await SendAsync(2m);
        await StockAsync(8m, 40.00m);

        var received = await ReceivedAsync(document, Line(1, good: "2"));

        var line = Assert.Single(Assert.Single(received.GetProperty("receipts").EnumerateArray()).GetProperty("lines").EnumerateArray());
        Assert.Equal(20.00m, Cost(line));
        Assert.Equal(20.00m, await ValueAsync(_target));
    }

    [Fact]
    public async Task Three_receipts_of_one_unit_each_add_up_to_the_sent_cost()
    {
        await StockAsync(3m, 3.3333m);
        await SwitchAsync(on: true);
        var document = await SendAsync(3m);

        JsonElement received = default;
        for (var unit = 0; unit < 3; unit++)
        {
            received = await ReceivedAsync(document, Line(1, good: "1"));
        }

        var costs = received.GetProperty("receipts").EnumerateArray()
            .SelectMany(receipt => receipt.GetProperty("lines").EnumerateArray())
            .Where(line => line.GetProperty("outcome").GetString() == "good")
            .Select(Cost)
            .ToList();
        Assert.Equal([3.33m, 3.34m, 3.33m], costs);
        Assert.Equal(10.00m, await ValueAsync(_target));
        Assert.Equal("closed", received.GetProperty("transitState").GetString());
    }

    [Fact]
    public async Task What_is_short_or_sent_back_stays_on_the_way_and_what_is_extra_or_wrong_moves_nothing()
    {
        await StockAsync(10m, 10.00m);
        await SwitchAsync(on: true);
        var document = await SendAsync(10m);
        var other = await _company.CreateProductAsync("P-2");

        var first = await ReceivedAsync(document, Line(1, good: "5", damagedIn: "2", damagedBack: "1"));

        await AssertStockAsync(source: 0m, target: 7m);
        var line = Assert.Single(first.GetProperty("lines").EnumerateArray());
        Assert.Equal((3m, 1m), (Number(line, "open"), Number(line, "goingBack")));
        Assert.Equal(
            ["damaged_back|1", "damaged_in|2", "good|5", "short|2"],
            Outcomes(Assert.Single(first.GetProperty("receipts").EnumerateArray())));
        var going = (await ReportAsync()).GetProperty("rows").EnumerateArray().Where(IsOnTheWay).ToList();
        Assert.Equal(
            [("back", 1m), ("to", 2m)],
            going.Select(row => (row.GetProperty("onTheWay").GetString()!, Number(row, "quantity"))));

        // The two that never arrived come later.
        await ReceivedAsync(document, Line(1, good: "2"));
        await AssertStockAsync(source: 0m, target: 9m);

        // Nothing is expected any more, so what arrives now is noted and no more.
        var noted = await ReceivedAsync(
            document,
            [Line(1, extra: "3")],
            wrongItems: [new { productId = other, quantity = "1" }]);

        await AssertStockAsync(source: 0m, target: 9m);
        Assert.Equal(0m, await _company.StockAsync(_target, other));
        line = Assert.Single(noted.GetProperty("lines").EnumerateArray());
        Assert.Equal((1m, 1m), (Number(line, "open"), Number(line, "goingBack")));
        Assert.Equal(["extra|1", "extra|3"], Outcomes(noted.GetProperty("receipts").EnumerateArray().Last()));
        Assert.Equal("open", noted.GetProperty("transitState").GetString());
        AssertValueAndLedger(await ReportAsync(), 100.00m);
    }

    [Fact]
    public async Task Two_sent_lines_of_one_product_keep_their_own_cost()
    {
        await StockAsync(4m, 10.00m);
        await SwitchAsync(on: true);
        var response = await _company.PostJsonAsync(
            "/api/inventory/transfers",
            new
            {
                warehouseId = _source,
                targetWarehouseId = _target,
                lines = new[] { new { productId = _product, quantity = "1" }, new { productId = _product, quantity = "3" } },
            });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var document = (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("documentId").GetGuid();

        var received = await ReceivedAsync(document, [Line(1, good: "1"), Line(2, good: "2")]);

        var lines = received.GetProperty("lines").EnumerateArray().ToList();
        Assert.Equal([0m, 1m], lines.Select(line => Number(line, "open")));
        await AssertStockAsync(source: 0m, target: 3m);
        Assert.Equal(30.00m, await ValueAsync(_target));
    }

    [Fact]
    public async Task Two_receipts_at_once_never_take_more_than_is_on_the_way()
    {
        await StockAsync(3m, 10.00m);
        await SwitchAsync(on: true);
        var document = await SendAsync(3m);

        var answers = await BothWaitingAsync(
            "LOCK TABLE inventory.stock_transfer_receipts IN SHARE ROW EXCLUSIVE MODE",
            () => ReceiveAsync(_company.Client, document, [Line(1, good: "2")]),
            () => ReceiveAsync(_company.Client, document, [Line(1, good: "2")]));

        Assert.Equal(
            [HttpStatusCode.OK, HttpStatusCode.Conflict],
            answers.Select(answer => answer.StatusCode).OrderBy(status => (int)status));
        var late = await answers.Single(answer => answer.StatusCode == HttpStatusCode.Conflict).Content
            .ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken);
        Assert.Equal("inventory.transfer_more_than_open", late.GetProperty("code").GetString());
        Assert.Matches("^Line 1, .+: 2 is entered, only 1 is still on the way", late.GetProperty("title").GetString()!);
        await AssertStockAsync(source: 0m, target: 2m);
    }

    [Fact]
    public async Task The_same_key_replays_the_answer_and_a_receipt_without_a_key_writes_nothing()
    {
        await StockAsync(3m, 10.00m);
        await SwitchAsync(on: true);
        var document = await SendAsync(3m);

        var without = await BffHarness.PostJsonAsync(
            _company.Client,
            $"/api/inventory/documents/{document}/receipts",
            new { lines = new[] { Line(1, good: "3") } });
        Assert.Equal(HttpStatusCode.BadRequest, without.StatusCode);
        Assert.Equal("inventory.idempotency_key_required", await SalesHarness.CodeOf(without));
        await AssertNoReceiptAsync();

        var key = Guid.NewGuid().ToString();
        var first = await ReceiveAsync(_company.Client, document, [Line(1, good: "3")], key: key);
        var replay = await ReceiveAsync(_company.Client, document, [Line(1, good: "3")], key: key);

        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal("true", Assert.Single(replay.Headers.GetValues("Idempotent-Replay")));
        Assert.Equal(await first.Content.ReadAsStringAsync(Ct), await replay.Content.ReadAsStringAsync(Ct));
        await AssertStockAsync(source: 0m, target: 3m);
        Assert.Equal(
            "inventory.transfer_closed",
            await SalesHarness.CodeOf(await ReceiveAsync(_company.Client, document, [Line(1, good: "3")])));
    }

    [Fact]
    public async Task Input_that_does_not_fit_the_transfer_writes_nothing()
    {
        await StockAsync(3m, 10.00m);
        await SwitchAsync(on: true);
        var document = await SendAsync(3m);
        await using var stranger = SalesHarness.OnHost(_harness, "transit-stranger");
        await stranger.InitializeAsync();
        var foreign = await stranger.CreateProductAsync();

        foreach (var (lines, wrongItems) in new (object[], object[])[]
                 {
                     ([], []),
                     ([Line(2, good: "1")], []),
                     ([Line(1, good: "1"), Line(1, good: "1")], []),
                     ([Line(1, good: "-1")], []),
                     ([Line(1, good: "4")], []),
                     ([Line(1, good: "3")], [new { productId = foreign, quantity = "1" }]),
                 })
        {
            var refused = await ReceiveAsync(_company.Client, document, lines, wrongItems);
            Assert.False(refused.IsSuccessStatusCode, await refused.Content.ReadAsStringAsync(Ct));
        }

        // A text the database or a reader cannot take, and a null entry: each is the caller's error and not the server's.
        foreach (var (lines, wrongItems) in new (object[], object[])[]
                 {
                     ([new { lineNo = 1, good = "3", note = "a\0b" }], []),
                     ([null!], []),
                     ([Line(1, good: "3")], [null!]),
                 })
        {
            var refused = await ReceiveAsync(_company.Client, document, lines, wrongItems);
            Assert.True(refused.StatusCode == HttpStatusCode.BadRequest, await refused.Content.ReadAsStringAsync(Ct));
        }

        // Another company neither reads nor receives this document.
        var theirs = await ReceiveAsync(stranger.Client, document, [Line(1, good: "3")]);
        Assert.Equal(HttpStatusCode.NotFound, theirs.StatusCode);

        await AssertNoReceiptAsync();
        await AssertStockAsync(source: 0m, target: 0m);
    }

    [Fact]
    public async Task With_the_switch_off_a_transfer_moves_at_once_and_one_already_sent_can_still_be_received()
    {
        await StockAsync(5m, 10.00m);
        var direct = await SendAsync(1m);
        Assert.False((await DocumentAsync(direct)).TryGetProperty("transitState", out _));
        await AssertStockAsync(source: 4m, target: 1m);
        Assert.Equal(
            "inventory.transfer_not_on_the_way",
            await SalesHarness.CodeOf(await ReceiveAsync(_company.Client, direct, [Line(1, good: "1")])));

        await SwitchAsync(on: true);
        var sent = await SendAsync(2m);
        await SwitchAsync(on: false);
        await ReceivedAsync(sent, Line(1, good: "2"));

        await AssertStockAsync(source: 2m, target: 3m);
    }

    [Fact]
    public async Task With_the_switch_on_a_transfer_without_a_document_is_refused()
    {
        await StockAsync(5m, 10.00m);
        await SwitchAsync(on: true);

        await using var scope = _harness.Factory.Services.CreateAsyncScope();
        var tenantContext = scope.ServiceProvider.GetRequiredService<TenantContext>();
        tenantContext.Current = _company.Tenant;
        tenantContext.UserId = Guid.CreateVersion7();
        var posted = await scope.ServiceProvider.GetRequiredService<IStockService>().PostAsync(
            new StockPosting(StockMovementKinds.Transfer, _source, _target, [new StockPostingLine(_product, 1m, null)], null),
            transaction: null,
            Ct);

        Assert.Equal("inventory.transfer_needs_document", posted.Error?.Code);
        await AssertStockAsync(source: 5m, target: 0m);
    }

    [Fact]
    public async Task A_warehouse_with_goods_on_the_way_stays_active()
    {
        await StockAsync(2m, 10.00m);
        await SwitchAsync(on: true);
        var document = await SendAsync(2m);
        var spare = await _company.CreateWarehouseAsync("SPARE");

        foreach (var warehouse in new[] { _source, _target })
        {
            Assert.Equal("inventory.warehouse_has_open_transfers", await SalesHarness.CodeOf(await DeactivateAsync(warehouse)));
        }

        Assert.Equal(HttpStatusCode.OK, (await DeactivateAsync(spare, "SPARE")).StatusCode);

        // Going back alone is still on the way.
        await ReceivedAsync(document, Line(1, damagedBack: "2"));
        Assert.Equal("inventory.warehouse_has_open_transfers", await SalesHarness.CodeOf(await DeactivateAsync(_target, "SHOP")));
    }

    [Fact]
    public async Task A_send_and_a_deactivation_at_once_cannot_both_win()
    {
        await StockAsync(2m, 10.00m);
        await SwitchAsync(on: true);

        var answers = await BothWaitingAsync(
            $"SELECT 1 FROM inventory.warehouses WHERE id = '{_target}' FOR UPDATE",
            () => TransferAsync(1m),
            () => DeactivateAsync(_target, "SHOP"));

        Assert.Single(answers, answer => answer.IsSuccessStatusCode);
        await using var owner = await OwnerAsync();
        Assert.Equal(
            0L,
            await TestDatabase.CountAsync(
                owner,
                $"""
                SELECT count(*) FROM inventory.stock_documents d JOIN inventory.warehouses w ON w.id = d.target_warehouse_id
                 WHERE d.tenant_id = '{_company.Tenant.Value}' AND d.transit_state = 'open' AND NOT w.is_active
                """,
                Ct));
    }

    [Fact]
    public async Task The_receive_right_is_enough_and_a_member_without_it_is_refused()
    {
        await StockAsync(3m, 10.00m);
        await SwitchAsync(on: true);
        var document = await SendAsync(3m);

        using var accountant = await MemberAsync("Accountant");
        Assert.Equal(HttpStatusCode.Forbidden, (await ReceiveAsync(accountant, document, [Line(1, good: "1")])).StatusCode);
        foreach (var role in new[] { "Sales", "Warehouse" })
        {
            using var member = await MemberAsync(role);
            var key = Guid.NewGuid().ToString();
            var received = await ReceiveAsync(member, document, [Line(1, good: "1")], key: key);
            var answer = await received.Content.ReadAsStringAsync(Ct);
            Assert.True(received.StatusCode == HttpStatusCode.OK, $"{role}: {answer}");

            // Sales has no right to see cost: not in the answer, and not in the replay of the same key.
            if (role == "Sales")
            {
                var replay = await ReceiveAsync(member, document, [Line(1, good: "1")], key: key);
                Assert.Equal(HttpStatusCode.OK, replay.StatusCode);
                Assert.DoesNotContain("\"amount\"", answer);
                Assert.DoesNotContain("\"amount\"", await replay.Content.ReadAsStringAsync(Ct));
            }
        }

        // The same document does carry cost for someone who may see it.
        Assert.Contains("\"amount\"", (await DocumentAsync(document)).GetRawText());

        await AssertStockAsync(source: 0m, target: 2m);
    }

    [Fact]
    public async Task A_receipt_is_dated_the_day_it_is_recorded_and_never_inside_the_closed_period()
    {
        await using var company = new SalesHarness(postgres, "transit-closed");
        await company.InitializeAsync();
        var source = await company.CreateWarehouseAsync("MAIN");
        var target = await company.CreateWarehouseAsync("SHOP");
        var product = await company.CreateProductAsync();
        await company.TrackedAsync(() => company.ReceiveAsync(source, product, 2m, 10.00m));
        await SwitchAsync(company, on: true);
        var sentOn = company.Today;
        var response = await company.PostJsonAsync(
            "/api/inventory/transfers",
            new { warehouseId = source, targetWarehouseId = target, lines = new[] { new { productId = product, quantity = "2" } } });
        var document = (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("documentId").GetGuid();

        company.Handler.Clock.Advance(TimeSpan.FromDays(3));
        await company.SignInAgainAsync();
        var closed = await company.PutJsonAsync("/api/identity/company/closed-until", new { closedUntil = sentOn });
        Assert.Equal(HttpStatusCode.NoContent, closed.StatusCode);

        var received = await ReceiveAsync(company.Client, document, [Line(1, good: "1")]);
        Assert.Equal(HttpStatusCode.OK, received.StatusCode);
        var receipt = Assert.Single((await received.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("receipts").EnumerateArray());
        Assert.Equal(company.Today, receipt.GetProperty("date").GetString());

        // Today cannot be closed through the API, so the company's row is set directly.
        await using (var owner = await OwnerAsync())
        {
            await TestDatabase.ExecuteAsync(
                owner,
                $"UPDATE identity.tenants SET closed_until = DATE '{company.Today}' WHERE id = '{company.Tenant.Value}'",
                Ct);
        }

        var refused = await ReceiveAsync(company.Client, document, [Line(1, good: "1")]);
        Assert.Equal("identity.period_closed", await SalesHarness.CodeOf(refused));
        Assert.Equal(1m, await company.StockAsync(target, product));
    }

    [Fact]
    public async Task Receipts_are_seen_only_by_their_company_and_are_never_changed()
    {
        await StockAsync(2m, 10.00m);
        await SwitchAsync(on: true);
        await ReceivedAsync(await SendAsync(2m), Line(1, good: "1"));
        await using var stranger = SalesHarness.OnHost(_harness, "transit-rls");
        await stranger.InitializeAsync();

        foreach (var table in new[] { "stock_transfer_receipts", "stock_transfer_receipt_lines" })
        {
            await using var app = await TestDatabase.OpenAppConnectionAsync(postgres.AppConnectionString, _company.Tenant, Ct);
            await using var foreign = await TestDatabase.OpenAppConnectionAsync(postgres.AppConnectionString, stranger.Tenant, Ct);
            await using var owner = await OwnerAsync();
            Assert.True(await TestDatabase.CountAsync(app, $"SELECT count(*) FROM inventory.{table}", Ct) > 0, table);
            Assert.Equal(0L, await TestDatabase.CountAsync(foreign, $"SELECT count(*) FROM inventory.{table}", Ct));

            foreach (var change in new[] { $"UPDATE inventory.{table} SET note = 'x'", $"DELETE FROM inventory.{table}" })
            {
                var refused = await Assert.ThrowsAsync<PostgresException>(() => TestDatabase.ExecuteAsync(app, change, Ct));
                Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, refused.SqlState);
                var ownerRefused = await Assert.ThrowsAsync<PostgresException>(() => TestDatabase.ExecuteAsync(owner, change, Ct));
                Assert.Equal(PostgresErrorCodes.RestrictViolation, ownerRefused.SqlState);
            }
        }
    }

    [Fact]
    public async Task Goods_sent_in_a_state_arrive_in_it_and_it_stays_active_while_they_are_on_the_way()
    {
        await StockAsync(10m, 10.00m);
        await SwitchAsync(on: true);
        var created = await _company.PostJsonAsync("/api/inventory/states", new { name = "Defective", canBeSold = true, isActive = true });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var defective = (await created.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();
        var tenant = _company.Tenant.Value;

        // The switch and the split have no route yet (plan 58): 8 of the source's 10 are New, 2 Defective.
        await using var owner = await OwnerAsync();
        await TestDatabase.ExecuteAsync(owner, $"UPDATE inventory.settings SET use_states = true WHERE tenant_id = '{tenant}'", Ct);
        foreach (var (state, quantity) in new[] { (tenant, 8), (defective, 2) })
        {
            await TestDatabase.ExecuteAsync(
                owner,
                "INSERT INTO inventory.stock_balance_parts (id, tenant_id, warehouse_id, product_id, state_id, quantity) "
                + $"VALUES ('{Guid.CreateVersion7()}', '{tenant}', '{_source}', '{_product}', '{state}', {quantity})",
                Ct);
        }

        var sent = await _company.PostJsonAsync(
            "/api/inventory/transfers",
            new
            {
                warehouseId = _source,
                targetWarehouseId = _target,
                lines = new[]
                {
                    new { productId = _product, quantity = "3", stateId = (Guid?)null },
                    new { productId = _product, quantity = "2", stateId = (Guid?)defective },
                },
            });
        Assert.Equal(HttpStatusCode.Created, sent.StatusCode);
        var document = (await sent.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("documentId").GetGuid();

        // No warehouse holds a Defective unit now, so only the transfer on the way keeps the state.
        var deactivate = new { name = "Defective", canBeSold = true, isActive = false };
        var refused = await _company.PutJsonAsync($"/api/inventory/states/{defective}", deactivate);
        Assert.Equal("inventory.state_in_use", await SalesHarness.CodeOf(refused));

        await ReceivedAsync(document, [Line(1, good: "3"), Line(2, good: "2")]);

        var parts = await TestDatabase.StringsAsync(
            owner,
            "SELECT CASE WHEN state_id = tenant_id THEN 'New' ELSE 'Defective' END || '|' || trim_scale(quantity)::text "
            + $"FROM inventory.stock_balance_parts WHERE tenant_id = '{tenant}' AND warehouse_id = '{_target}' ORDER BY 1",
            Ct);
        Assert.Equal(["Defective|2", "New|3"], parts);
        Assert.Equal(
            1,
            await TestDatabase.CountAsync(
                owner,
                $"SELECT count(*) FROM inventory.stock_movements WHERE warehouse_id = '{_target}' AND state_id = '{defective}' AND quantity = 2",
                Ct));
    }

    /// <summary>The "Goods on the way" list (ERPCO-681): only what is still open, and what each row is waiting for.</summary>
    [Fact]
    public async Task The_journal_lists_what_is_still_on_the_way_and_what_each_transfer_waits_for()
    {
        await StockAsync(30m, 10.00m);
        var oneStep = (await TransferAsync(1m)).EnsureSuccessStatusCode();
        await SwitchAsync(on: true);
        var waiting = await SendAsync(4m);
        var differs = await SendAsync(10m);
        var done = await SendAsync(2m);
        await ReceivedAsync(differs, Line(1, good: "6", damagedBack: "1"));
        await ReceivedAsync(done, Line(1, good: "2"));

        var list = await ReadAsync("/api/inventory/documents?onTheWay=true");

        var rows = list.GetProperty("items").EnumerateArray().ToDictionary(row => row.GetProperty("id").GetGuid());
        Assert.Equal(new[] { waiting, differs }.Order(), rows.Keys.Order());
        Assert.Equal((false, false), (rows[waiting].GetProperty("received").GetBoolean(), rows[waiting].GetProperty("differed").GetBoolean()));
        Assert.Equal((true, true), (rows[differs].GetProperty("received").GetBoolean(), rows[differs].GetProperty("differed").GetBoolean()));
        var open = Assert.Single(rows[differs].GetProperty("open").EnumerateArray());
        Assert.Equal((_product, 4m, 1m), (open.GetProperty("productId").GetGuid(), Number(open, "quantity"), Number(open, "goingBack")));

        var all = (await ReadAsync("/api/inventory/documents?kind=transfer")).GetProperty("items").EnumerateArray().ToList();
        var received = Assert.Single(all, row => row.GetProperty("id").GetGuid() == done);
        Assert.Equal("closed", received.GetProperty("transitState").GetString());
        Assert.False(received.GetProperty("differed").GetBoolean());
        Assert.Empty(received.GetProperty("open").EnumerateArray());
        var moved = Assert.Single(all, row => row.GetProperty("id").GetGuid() is var id && id != waiting && id != differs && id != done);
        Assert.False(moved.TryGetProperty("transitState", out _));
        Assert.False(moved.TryGetProperty("open", out _));
        oneStep.Dispose();
    }

    [Fact]
    public async Task The_settings_route_turns_the_second_step_on_and_off_and_a_call_without_the_field_keeps_it()
    {
        await StockAsync(10m, 10.00m);
        Assert.False((await ReadAsync("/api/inventory/settings")).GetProperty("requireTransferReceipt").GetBoolean());

        await SaveAsync(new { allowNegativeStock = false, requireTransferReceipt = true });
        // The call of a screen that does not know the switch: it keeps its value.
        await SaveAsync(new { allowNegativeStock = false });
        Assert.True((await ReadAsync("/api/inventory/settings")).GetProperty("requireTransferReceipt").GetBoolean());

        var sent = await SendAsync(4m);
        await AssertStockAsync(source: 6m, target: 0m);

        await SaveAsync(new { allowNegativeStock = false, requireTransferReceipt = false });
        // Turned off, a new transfer arrives at once and the one on the way is still received by hand.
        await SendAsync(1m);
        await AssertStockAsync(source: 5m, target: 1m);
        Assert.Equal("open", (await DocumentAsync(sent)).GetProperty("transitState").GetString());
        await ReceivedAsync(sent, Line(1, good: "4"));
        await AssertStockAsync(source: 5m, target: 5m);

        async Task SaveAsync(object body) =>
            Assert.Equal(HttpStatusCode.OK, (await _company.PutJsonAsync("/api/inventory/settings", body)).StatusCode);
    }

    private static object Line(int lineNo, string good = "0", string? damagedIn = null, string? damagedBack = null, string? extra = null) =>
        new { lineNo, good, damagedIn, damagedBack, extra };

    private static bool IsOnTheWay(JsonElement row) => row.TryGetProperty("onTheWay", out var kind) && kind.ValueKind == JsonValueKind.String;

    private static decimal Number(JsonElement element, string name) =>
        decimal.Parse(element.GetProperty(name).GetString()!, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture);

    private static decimal Cost(JsonElement line) => Number(line.GetProperty("cost"), "amount");

    private static List<string> Outcomes(JsonElement receipt) =>
    [
        .. receipt.GetProperty("lines").EnumerateArray()
            .Select(line => $"{line.GetProperty("outcome").GetString()}|{Number(line, "quantity").ToString("0.####", CultureInfo.InvariantCulture)}")
            .Order(StringComparer.Ordinal),
    ];

    private static void AssertValueAndLedger(JsonElement report, decimal value)
    {
        Assert.Equal(value, Number(report, "totalValue"));
        var reconciliation = report.GetProperty("reconciliation");
        Assert.True(reconciliation.GetProperty("matches").GetBoolean(), reconciliation.GetRawText());
        Assert.Equal(value, Number(reconciliation, "ledger"));
    }

    private async Task StockAsync(decimal quantity, decimal unitCost) =>
        await _company.TrackedAsync(() => _company.ReceiveAsync(_source, _product, quantity, unitCost));

    private Task SwitchAsync(bool on) => SwitchAsync(_company, on);

    private async Task SwitchAsync(SalesHarness company, bool on)
    {
        Assert.Equal(HttpStatusCode.OK, (await company.PutJsonAsync("/api/inventory/settings", new { allowNegativeStock = false })).StatusCode);
        await using var owner = await OwnerAsync();
        await TestDatabase.ExecuteAsync(
            owner,
            $"UPDATE inventory.settings SET require_transfer_receipt = {(on ? "true" : "false")} WHERE tenant_id = '{company.Tenant.Value}'",
            Ct);
    }

    private Task<HttpResponseMessage> TransferAsync(decimal quantity) =>
        _company.PostJsonAsync(
            "/api/inventory/transfers",
            new { warehouseId = _source, targetWarehouseId = _target, lines = new[] { new { productId = _product, quantity = SalesHarness.Text(quantity) } } });

    private async Task<Guid> SendAsync(decimal quantity)
    {
        var response = await TransferAsync(quantity);
        var body = await response.Content.ReadAsStringAsync(Ct);
        Assert.True(response.StatusCode == HttpStatusCode.Created, $"{(int)response.StatusCode} {body}");
        return JsonDocument.Parse(body).RootElement.GetProperty("documentId").GetGuid();
    }

    private static Task<HttpResponseMessage> ReceiveAsync(
        HttpClient client,
        Guid document,
        object[] lines,
        object[]? wrongItems = null,
        string? key = null) =>
        BffHarness.PostJsonAsync(
            client,
            $"/api/inventory/documents/{document}/receipts",
            new { lines, wrongItems },
            new Dictionary<string, string> { ["Idempotency-Key"] = key ?? Guid.NewGuid().ToString() });

    private Task<JsonElement> ReceivedAsync(Guid document, object line) => ReceivedAsync(document, [line]);

    private async Task<JsonElement> ReceivedAsync(Guid document, object[] lines, object[]? wrongItems = null)
    {
        JsonElement answer = default;
        await _company.TrackedAsync(async () =>
        {
            var response = await ReceiveAsync(_company.Client, document, lines, wrongItems);
            var body = await response.Content.ReadAsStringAsync(Ct);
            Assert.True(response.StatusCode == HttpStatusCode.OK, $"{(int)response.StatusCode} {body}");
            answer = JsonDocument.Parse(body).RootElement.Clone();
        });
        return answer;
    }

    private Task<HttpResponseMessage> DeactivateAsync(Guid warehouse, string? code = null)
    {
        var known = code ?? (warehouse == _source ? "MAIN" : "SHOP");
        return _company.PutJsonAsync($"/api/inventory/warehouses/{warehouse}", new { code = known, name = $"Warehouse {known}", isActive = false });
    }

    private Task<JsonElement> DocumentAsync(Guid document) => ReadAsync($"/api/inventory/documents/{document}");

    private Task<JsonElement> ReportAsync() => ReadAsync($"/api/reporting/stock?asOf={_company.Today}");

    private async Task<JsonElement> ReadAsync(string path)
    {
        var response = await _company.Client.GetAsync(path, Ct);
        Assert.True(response.IsSuccessStatusCode, $"{path} answered {(int)response.StatusCode}: {await response.Content.ReadAsStringAsync(Ct)}");
        return await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
    }

    private async Task AssertStockAsync(decimal source, decimal target)
    {
        Assert.Equal(source, await _company.StockAsync(_source, _product));
        Assert.Equal(target, await _company.StockAsync(_target, _product));
    }

    /// <summary>The value the report gives the product in the warehouse.</summary>
    private async Task<decimal> ValueAsync(Guid warehouse)
    {
        var report = await ReadAsync($"/api/reporting/stock?asOf={_company.Today}&groupBy=warehouse&warehouseId={warehouse}");
        return Number(report, "totalValue");
    }

    private async Task AssertNoReceiptAsync()
    {
        await using var owner = await OwnerAsync();
        Assert.Equal(
            0L,
            await TestDatabase.CountAsync(owner, $"SELECT count(*) FROM inventory.stock_transfer_receipts WHERE tenant_id = '{_company.Tenant.Value}'", Ct));
    }

    private async Task<HttpClient> MemberAsync(string role)
    {
        var email = $"transit-{Guid.NewGuid():N}@example.com";
        Assert.Equal(HttpStatusCode.Created, (await BffHarness.InviteAsync(_company.Client, email, [role])).StatusCode);
        var browser = _company.Handler.NewBrowser();
        await _company.Handler.AcceptInvitationAsync(browser, email);
        await BffHarness.LoginAsync(browser, email);
        return browser;
    }

    /// <summary>
    /// Holds a lock in a transaction of its own until every write waits for a lock, then lets them go: they are then in flight at
    /// the same time, without a sleep.
    /// </summary>
    private async Task<HttpResponseMessage[]> BothWaitingAsync(string hold, params Func<Task<HttpResponseMessage>>[] writes)
    {
        await using var holder = await OwnerAsync();
        await using var transaction = await holder.BeginTransactionAsync(Ct);
        await TestDatabase.ExecuteAsync(holder, hold, Ct);
        var running = writes.Select(write => Task.Run(write, Ct)).ToArray();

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
            waiting => waiting >= writes.Length,
            $"{writes.Length} writes waiting for a lock",
            Ct,
            TestTimeouts.Scaled(TimeSpan.FromSeconds(15)),
            describe: waiting => $"waiting backends={waiting}");

        await transaction.CommitAsync(Ct);
        return await Task.WhenAll(running);
    }

    private Task<NpgsqlConnection> OwnerAsync() => TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
}
