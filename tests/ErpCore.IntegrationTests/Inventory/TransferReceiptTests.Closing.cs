using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ErpCore.IntegrationTests.Auth;
using ErpCore.IntegrationTests.Sales;

namespace ErpCore.IntegrationTests.Inventory;

/// <summary>
/// The differences of a transfer on the way (ERPCO-680, decision 57): the sending warehouse confirms goods sent back or takes back
/// what never arrived, the Admin writes off, and whoever counts is told what is on the way.
/// </summary>
public sealed partial class TransferReceiptTests
{
    private const string ConfirmReturn = "return-confirmations";

    private const string ReturnUnarrived = "returns";

    private const string WriteOff = "write-offs";

    [Fact]
    public async Task A_receipt_a_return_and_a_write_off_of_one_unit_each_add_up_to_the_sent_cost()
    {
        await StockAsync(3m, 3.3333m);
        await SwitchAsync(on: true);
        var document = await SendAsync(3m);
        await ReceivedAsync(document, Line(1, good: "1"));

        // The switch only decides how a new transfer is sent: one already on the way is still returned and written off.
        await SwitchAsync(on: false);
        await ActedAsync(document, ReturnUnarrived, Back(1, "1"));
        var closed = await ActedAsync(document, WriteOff, Lost(1, neverArrived: "1"));

        Assert.Equal("closed", closed.GetProperty("transitState").GetString());
        Assert.Equal(
            [3.33m, 3.34m, 3.33m],
            closed.GetProperty("receipts").EnumerateArray()
                .SelectMany(receipt => receipt.GetProperty("lines").EnumerateArray())
                .Where(line => Cost(line) != 0m)
                .Select(Cost));
        await AssertStockAsync(source: 1m, target: 1m);

        // Only the write-off leaves the company: what it cost is what the ledger took, and nothing is on the way.
        var report = await ReportAsync();
        Assert.DoesNotContain(report.GetProperty("rows").EnumerateArray(), IsOnTheWay);
        AssertValueAndLedger(report, 6.67m);
    }

    [Fact]
    public async Task Goods_going_back_are_confirmed_by_the_sender_and_are_not_taken_back_as_never_arrived()
    {
        await StockAsync(4m, 10.00m);
        await SwitchAsync(on: true);
        var document = await SendAsync(4m);
        await ReceivedAsync(document, Line(1, good: "1", damagedBack: "2"));

        var confirmed = await ActedAsync(document, ConfirmReturn, Back(1, "1"));

        var line = Assert.Single(confirmed.GetProperty("lines").EnumerateArray());
        Assert.Equal((2m, 1m), (Number(line, "open"), Number(line, "goingBack")));
        await AssertStockAsync(source: 1m, target: 1m);

        // One more is going back and one never arrived: neither action takes the other's.
        Assert.Equal(
            "inventory.transfer_more_than_open",
            await SalesHarness.CodeOf(await ActAsync(_company.Client, document, ConfirmReturn, [Back(1, "2")])));
        Assert.Equal(
            "inventory.transfer_more_than_open",
            await SalesHarness.CodeOf(await ActAsync(_company.Client, document, ReturnUnarrived, [Back(1, "2")])));
        await AssertStockAsync(source: 1m, target: 1m);

        await ActedAsync(document, ReturnUnarrived, Back(1, "1"));
        await AssertStockAsync(source: 2m, target: 1m);
        AssertValueAndLedger(await ReportAsync(), 40.00m);
    }

    [Fact]
    public async Task A_transfer_that_never_left_is_closed_by_taking_all_of_it_back()
    {
        await StockAsync(2m, 10.00m);
        await SwitchAsync(on: true);
        var document = await SendAsync(2m);

        var closed = await ActedAsync(document, ReturnUnarrived, Back(1, "2"));

        Assert.Equal("closed", closed.GetProperty("transitState").GetString());
        await AssertStockAsync(source: 2m, target: 0m);
        Assert.Equal(20.00m, await ValueAsync(_source));
        Assert.Equal(
            "inventory.transfer_closed",
            await SalesHarness.CodeOf(await ActAsync(_company.Client, document, ReturnUnarrived, [Back(1, "1")])));
    }

    [Fact]
    public async Task A_write_off_loses_exactly_the_sent_cost_and_leaves_the_balance_of_the_source_as_it_was()
    {
        await StockAsync(10m, 10.00m);
        await SwitchAsync(on: true);
        var document = await SendAsync(5m);
        await ReceivedAsync(document, Line(1, damagedBack: "2"));

        // The source's average is now far from the cost the goods were sent at.
        await StockAsync(5m, 1.00m);
        var balance = await BalanceRowAsync(_source);

        JsonElement written = default;
        await _company.TrackedAsync(async () => written = await ActedAsync(document, WriteOff, Lost(1, neverArrived: "3")));

        Assert.Equal(balance, await BalanceRowAsync(_source));
        var line = Assert.Single(written.GetProperty("lines").EnumerateArray());
        Assert.Equal((2m, 2m), (Number(line, "open"), Number(line, "goingBack")));
        AssertValueAndLedger(await ReportAsync(), 75.00m);

        await using var owner = await OwnerAsync();
        var movements = await TestDatabase.StringsAsync(
            owner,
            "SELECT kind || '|' || trim_scale(quantity)::text || '|' || total_cost::text || '|' || coalesce(split_part(source_key, ':', 2), '-') "
            + $"FROM inventory.stock_movements WHERE document_id = '{document}' ORDER BY line_no",
            Ct);
        Assert.Equal(["transfer|-5|-50.00|-", "transfer|3|30.00|-", "issue|-3|-30.00|writeoff"], movements);

        // What is going back is written off only when it is entered.
        await _company.TrackedAsync(async () => written = await ActedAsync(document, WriteOff, Lost(1, goingBack: "2")));
        Assert.Equal("closed", written.GetProperty("transitState").GetString());
        Assert.Single(written.GetProperty("lines").EnumerateArray());
        Assert.Equal(balance, await BalanceRowAsync(_source));
        AssertValueAndLedger(await ReportAsync(), 55.00m);
    }

    [Fact]
    public async Task A_write_off_is_warned_about_only_while_the_journal_has_no_entry_of_it()
    {
        await StockAsync(10m, 10.00m);
        await SwitchAsync(on: true);
        var document = await SendAsync(4m);
        await _company.TrackedAsync(async () => await ActedAsync(document, WriteOff, Lost(1, neverArrived: "1")));

        _company.Handler.Clock.Advance(TimeSpan.FromMinutes(16));
        Assert.Equal(0, (await ReadAsync("/api/ledger/unposted")).GetProperty("total").GetInt32());

        // The entry is taken out of the journal, as if its message had never arrived.
        await using var owner = await OwnerAsync();
        var lost = Assert.Single(await TestDatabase.StringsAsync(
            owner,
            $"""
            SET session_replication_role = replica;
            DELETE FROM ledger.journal_entries WHERE tenant_id = '{_company.Tenant.Value}' AND source_event_id IN (
                SELECT id FROM inventory.stock_movements WHERE document_id = '{document}' AND source_key LIKE 'inventory:writeoff:%')
            RETURNING source_type || ' ' || source_event_id;
            """,
            Ct));
        var list = await ReadAsync("/api/ledger/unposted");
        var warned = Assert.Single(list.GetProperty("documents").EnumerateArray());
        Assert.Equal(lost, $"{warned.GetProperty("sourceType").GetString()} {warned.GetProperty("sourceEventId").GetGuid()}");
    }

    [Fact]
    public async Task Two_sent_lines_of_one_product_are_returned_and_written_off_each_on_its_own()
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
        var document = (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("documentId").GetGuid();

        await ActedAsync(document, ReturnUnarrived, Back(1, "1"));
        var written = await ActedAsync(document, WriteOff, Lost(2, neverArrived: "2"));

        Assert.Equal([0m, 1m], written.GetProperty("lines").EnumerateArray().Select(line => Number(line, "open")));
        await AssertStockAsync(source: 1m, target: 0m);
        Assert.Equal(20.00m, Number(await ReportAsync(), "totalValue"));
    }

    [Theory]
    [InlineData(ReturnUnarrived)]
    [InlineData(WriteOff)]
    [InlineData(ConfirmReturn)]
    public async Task An_action_without_a_key_writes_nothing_and_the_same_key_replays_the_answer(string action)
    {
        await StockAsync(3m, 10.00m);
        await SwitchAsync(on: true);
        var document = await SendAsync(3m);
        if (action == ConfirmReturn)
        {
            await ReceivedAsync(document, Line(1, damagedBack: "3"));
        }

        object[] lines = [action == WriteOff ? Lost(1, neverArrived: "1", goingBack: "0") : Back(1, "1")];
        var records = await RecordsAsync();

        var without = await BffHarness.PostJsonAsync(_company.Client, $"/api/inventory/documents/{document}/{action}", new { lines });
        Assert.Equal(HttpStatusCode.BadRequest, without.StatusCode);
        Assert.Equal("inventory.idempotency_key_required", await SalesHarness.CodeOf(without));
        Assert.Equal(records, await RecordsAsync());

        var key = Guid.NewGuid().ToString();
        var first = await ActAsync(_company.Client, document, action, lines, key);
        var replay = await ActAsync(_company.Client, document, action, lines, key);

        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal("true", Assert.Single(replay.Headers.GetValues("Idempotent-Replay")));
        Assert.Equal(await first.Content.ReadAsStringAsync(Ct), await replay.Content.ReadAsStringAsync(Ct));
        Assert.Equal(records + 1, await RecordsAsync());
    }

    [Fact]
    public async Task A_receipt_and_a_write_off_at_once_never_close_more_than_is_on_the_way()
    {
        await StockAsync(3m, 10.00m);
        await SwitchAsync(on: true);
        var document = await SendAsync(3m);

        var answers = await BothWaitingAsync(
            "LOCK TABLE inventory.stock_transfer_receipts IN SHARE ROW EXCLUSIVE MODE",
            () => ReceiveAsync(_company.Client, document, [Line(1, good: "2")]),
            () => ActAsync(_company.Client, document, WriteOff, [Lost(1, neverArrived: "2")]));

        await AssertOneRefusedAsMoreThanOpenAsync(answers);
        await using var owner = await OwnerAsync();
        Assert.Equal(
            ["2"],
            await TestDatabase.StringsAsync(
                owner,
                "SELECT trim_scale(sum(quantity))::text FROM inventory.stock_transfer_receipt_lines "
                + $"WHERE tenant_id = '{_company.Tenant.Value}' AND outcome IN ('good', 'lost_open')",
                Ct));
    }

    [Fact]
    public async Task Two_confirmations_at_once_never_take_back_more_than_is_going_back()
    {
        await StockAsync(3m, 10.00m);
        await SwitchAsync(on: true);
        var document = await SendAsync(3m);
        await ReceivedAsync(document, Line(1, damagedBack: "2"));

        var answers = await BothWaitingAsync(
            "LOCK TABLE inventory.stock_transfer_receipts IN SHARE ROW EXCLUSIVE MODE",
            () => ActAsync(_company.Client, document, ConfirmReturn, [Back(1, "2")]),
            () => ActAsync(_company.Client, document, ConfirmReturn, [Back(1, "2")]));

        await AssertOneRefusedAsMoreThanOpenAsync(answers);
        await AssertStockAsync(source: 2m, target: 0m);
    }

    [Fact]
    public async Task Each_action_keeps_to_its_right()
    {
        await StockAsync(4m, 10.00m);
        await SwitchAsync(on: true);
        var document = await SendAsync(4m);
        await ReceivedAsync(document, Line(1, damagedBack: "2"));

        // Sales holds the receive right: it confirms what came back and sees no cost. It sends and writes off nothing.
        using var seller = await MemberAsync("Sales");
        var key = Guid.NewGuid().ToString();
        var confirmed = await ActAsync(seller, document, ConfirmReturn, [Back(1, "1")], key);
        var replay = await ActAsync(seller, document, ConfirmReturn, [Back(1, "1")], key);
        Assert.Equal((HttpStatusCode.OK, HttpStatusCode.OK), (confirmed.StatusCode, replay.StatusCode));
        Assert.DoesNotContain("\"amount\"", await confirmed.Content.ReadAsStringAsync(Ct));
        Assert.DoesNotContain("\"amount\"", await replay.Content.ReadAsStringAsync(Ct));
        Assert.Equal(HttpStatusCode.Forbidden, (await ActAsync(seller, document, ReturnUnarrived, [Back(1, "1")])).StatusCode);

        using var storekeeper = await MemberAsync("Warehouse");
        Assert.Equal(HttpStatusCode.OK, (await ActAsync(storekeeper, document, ReturnUnarrived, [Back(1, "1")])).StatusCode);

        using var accountant = await MemberAsync("Accountant");
        Assert.Equal(HttpStatusCode.Forbidden, (await ActAsync(accountant, document, ConfirmReturn, [Back(1, "1")])).StatusCode);
        foreach (var member in new[] { seller, storekeeper, accountant })
        {
            var refused = await ActAsync(member, document, WriteOff, [Lost(1, neverArrived: "1")]);
            Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
        }

        await AssertStockAsync(source: 2m, target: 0m);
    }

    [Theory]
    [InlineData(ReturnUnarrived)]
    [InlineData(WriteOff)]
    public async Task An_action_that_does_not_fit_the_transfer_writes_nothing(string action)
    {
        await StockAsync(3m, 10.00m);
        await SwitchAsync(on: true);
        var document = await SendAsync(3m);
        await using var stranger = SalesHarness.OnHost(_harness, "transit-stranger-closing");
        await stranger.InitializeAsync();
        object Entry(int lineNo, string quantity) => action == WriteOff ? Lost(lineNo, neverArrived: quantity) : Back(lineNo, quantity);

        foreach (var lines in new object[][]
                 {
                     [],
                     [Entry(2, "1")],
                     [Entry(0, "1")],
                     [Entry(1, "1"), Entry(1, "1")],
                     [Entry(1, "-1")],
                     [Entry(1, "4")],
                     [null!],
                 })
        {
            var refused = await ActAsync(_company.Client, document, action, lines);
            var body = await refused.Content.ReadAsStringAsync(Ct);
            Assert.True(refused.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.Conflict, $"{(int)refused.StatusCode} {body}");
        }

        var theirs = await ActAsync(stranger.Client, document, action, [Entry(1, "1")]);
        Assert.Equal(HttpStatusCode.NotFound, theirs.StatusCode);

        var direct = await ActAsync(_company.Client, Guid.CreateVersion7(), action, [Entry(1, "1")]);
        Assert.Equal(HttpStatusCode.NotFound, direct.StatusCode);
        await AssertNoReceiptAsync();
        await AssertStockAsync(source: 0m, target: 0m);
    }

    [Theory]
    [InlineData(ReturnUnarrived)]
    [InlineData(WriteOff)]
    public async Task An_action_in_the_closed_period_writes_nothing(string action)
    {
        await StockAsync(2m, 10.00m);
        await SwitchAsync(on: true);
        var document = await SendAsync(2m);

        // Today cannot be closed through the API, so the company's row is set directly.
        await using var owner = await OwnerAsync();
        await TestDatabase.ExecuteAsync(
            owner,
            $"UPDATE identity.tenants SET closed_until = DATE '{_company.Today}' WHERE id = '{_company.Tenant.Value}'",
            Ct);

        var refused = await ActAsync(
            _company.Client, document, action, [action == WriteOff ? Lost(1, neverArrived: "1") : Back(1, "1")]);

        Assert.Equal("identity.period_closed", await SalesHarness.CodeOf(refused));
        await AssertNoReceiptAsync();
        await AssertStockAsync(source: 0m, target: 0m);
    }

    [Fact]
    public async Task Whoever_counts_is_told_what_is_on_the_way_and_the_count_still_posts()
    {
        await StockAsync(10m, 10.00m);
        await SwitchAsync(on: true);
        var document = await SendAsync(4m);
        await ReceivedAsync(document, Line(1, damagedBack: "1"));
        var number = (await DocumentAsync(document)).GetProperty("number").GetString();
        var other = await _company.CreateProductAsync("P-9");

        var atSource = Assert.Single((await OpenTransfersAsync(_source, _product)).EnumerateArray());
        var atTarget = Assert.Single((await OpenTransfersAsync(_target)).EnumerateArray());

        Assert.Equal(("from_warehouse", _target, number, 4m, 1m), Open(atSource));
        Assert.Equal(("to_warehouse", _source, number, 4m, 1m), Open(atTarget));
        Assert.Empty((await OpenTransfersAsync(_source, other)).EnumerateArray());
        await using var stranger = SalesHarness.OnHost(_harness, "transit-count");
        await stranger.InitializeAsync();
        Assert.Equal("[]", await stranger.Client.GetStringAsync($"/api/inventory/warehouses/{_source}/open-transfers", Ct));

        var posted = await CountPostedAsync(_source, "6");

        var warned = Assert.Single(posted.GetProperty("openTransfers").EnumerateArray());
        Assert.Equal(("from_warehouse", _target, number, 4m, 1m), Open(warned));
        Assert.Equal("posted", posted.GetProperty("status").GetString());

        // Closed, it warns of nothing.
        await ActedAsync(document, ConfirmReturn, Back(1, "1"));
        await ActedAsync(document, ReturnUnarrived, Back(1, "3"));
        Assert.Empty((await OpenTransfersAsync(_source)).EnumerateArray());
        Assert.Empty((await CountPostedAsync(_source, "10")).GetProperty("openTransfers").EnumerateArray());
    }

    [Fact]
    public async Task A_report_read_while_a_receipt_commits_counts_the_goods_once()
    {
        await StockAsync(3m, 10.00m);
        await SwitchAsync(on: true);
        var document = await SendAsync(3m);
        await ReceivedAsync(document, Line(1, good: "1"));
        var tenant = _company.Tenant.Value;

        // The report has summed the movements and waits to read the goods on the way. A second unit arrives meanwhile: its
        // movement and its record are a copy of the first one's rows.
        await using var holder = await OwnerAsync();
        await using var transaction = await holder.BeginTransactionAsync(Ct);
        await TestDatabase.ExecuteAsync(holder, "LOCK TABLE inventory.stock_transfer_receipts IN ACCESS EXCLUSIVE MODE", Ct);
        var reading = Task.Run(ReportAsync, Ct);

        await using var watcher = await OwnerAsync();
        await Eventually.UntilAsync(
            async ct =>
            {
                Assert.False(reading.IsCompleted);
                await using var command = new Npgsql.NpgsqlCommand(
                    "SELECT count(*) FROM pg_stat_activity WHERE datname = current_database() AND cardinality(pg_blocking_pids(pid)) > 0",
                    watcher);
                return (long)(await command.ExecuteScalarAsync(ct))!;
            },
            waiting => waiting >= 1,
            "the report waiting for a lock",
            Ct,
            TestTimeouts.Scaled(TimeSpan.FromSeconds(15)),
            describe: waiting => $"waiting backends={waiting}");

        var receipt = Guid.CreateVersion7();
        await TestDatabase.ExecuteAsync(
            holder,
            $"""
            INSERT INTO inventory.stock_movements
            SELECT (jsonb_populate_record(m, jsonb_build_object('id', '{Guid.CreateVersion7()}', 'line_no', 99))).*
              FROM inventory.stock_movements m WHERE m.tenant_id = '{tenant}' AND m.document_id = '{document}' AND m.quantity > 0;
            INSERT INTO inventory.stock_transfer_receipts
            SELECT (jsonb_populate_record(r, jsonb_build_object('id', '{receipt}'))).*
              FROM inventory.stock_transfer_receipts r WHERE r.tenant_id = '{tenant}';
            INSERT INTO inventory.stock_transfer_receipt_lines
            SELECT (jsonb_populate_record(l, jsonb_build_object('id', '{Guid.CreateVersion7()}', 'receipt_id', '{receipt}'))).*
              FROM inventory.stock_transfer_receipt_lines l WHERE l.tenant_id = '{tenant}' AND l.outcome = 'good';
            """,
            Ct);
        await transaction.CommitAsync(Ct);

        // 30.00 before the second unit arrived and 30.00 after it: never 20.00, the moved unit in neither place.
        Assert.Equal(30.00m, Number(await reading, "totalValue"));
    }

    private static object Back(int lineNo, string quantity) => new { lineNo, quantity };

    private static object Lost(int lineNo, string? neverArrived = null, string? goingBack = null) => new { lineNo, neverArrived, goingBack };

    private static (string, Guid, string?, decimal, decimal) Open(JsonElement row) =>
        (row.GetProperty("direction").GetString()!, row.GetProperty("otherWarehouseId").GetGuid(), row.GetProperty("number").GetString(),
            Number(row, "quantity"), Number(row, "goingBack"));

    private static Task<HttpResponseMessage> ActAsync(HttpClient client, Guid document, string action, object[] lines, string? key = null) =>
        BffHarness.PostJsonAsync(
            client,
            $"/api/inventory/documents/{document}/{action}",
            new { lines },
            new Dictionary<string, string> { ["Idempotency-Key"] = key ?? Guid.NewGuid().ToString() });

    private async Task<JsonElement> ActedAsync(Guid document, string action, params object[] lines)
    {
        var response = await ActAsync(_company.Client, document, action, lines);
        var body = await response.Content.ReadAsStringAsync(Ct);
        Assert.True(response.StatusCode == HttpStatusCode.OK, $"{(int)response.StatusCode} {body}");
        return JsonDocument.Parse(body).RootElement.Clone();
    }

    private static async Task AssertOneRefusedAsMoreThanOpenAsync(HttpResponseMessage[] answers)
    {
        Assert.Equal(
            [HttpStatusCode.OK, HttpStatusCode.Conflict],
            answers.Select(answer => answer.StatusCode).OrderBy(status => (int)status));
        Assert.Equal(
            "inventory.transfer_more_than_open",
            await SalesHarness.CodeOf(answers.Single(answer => answer.StatusCode == HttpStatusCode.Conflict)));
    }

    private Task<JsonElement> OpenTransfersAsync(Guid warehouse, Guid? product = null) =>
        ReadAsync($"/api/inventory/warehouses/{warehouse}/open-transfers{(product is null ? null : $"?productId={product}")}");

    private async Task<JsonElement> CountPostedAsync(Guid warehouse, string counted)
    {
        var created = await _company.PostJsonAsync(
            "/api/inventory/counts",
            new { warehouseId = warehouse, lines = new[] { new { productId = _product, countedQuantity = counted } } });
        var body = await created.Content.ReadAsStringAsync(Ct);
        Assert.True(created.StatusCode == HttpStatusCode.Created, $"{(int)created.StatusCode} {body}");
        var id = JsonDocument.Parse(body).RootElement.GetProperty("id").GetGuid();
        var posted = await _company.PostJsonAsync($"/api/inventory/counts/{id}/post", new { });
        var answer = await posted.Content.ReadAsStringAsync(Ct);
        Assert.True(posted.StatusCode == HttpStatusCode.OK, $"{(int)posted.StatusCode} {answer}");
        return JsonDocument.Parse(answer).RootElement.Clone();
    }

    private async Task<long> RecordsAsync()
    {
        await using var owner = await OwnerAsync();
        return await TestDatabase.CountAsync(
            owner, $"SELECT count(*) FROM inventory.stock_transfer_receipts WHERE tenant_id = '{_company.Tenant.Value}'", Ct);
    }

    private async Task<string> BalanceRowAsync(Guid warehouse)
    {
        await using var owner = await OwnerAsync();
        return Assert.Single(await TestDatabase.StringsAsync(
            owner,
            "SELECT quantity::text || '|' || total_cost::text || '|' || last_unit_cost::text FROM inventory.stock_balances "
            + $"WHERE tenant_id = '{_company.Tenant.Value}' AND warehouse_id = '{warehouse}' AND product_id = '{_product}'",
            Ct));
    }
}
