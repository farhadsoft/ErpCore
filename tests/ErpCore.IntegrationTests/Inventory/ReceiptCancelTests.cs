using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ErpCore.IntegrationTests.Auth;
using ErpCore.IntegrationTests.Sales;
using Npgsql;

namespace ErpCore.IntegrationTests.Inventory;

/// <summary>
/// The stock side of cancelling a goods receipt (ERPCO-713, plan cancel-receipt-full 7b): reversal movements take the stock back at the
/// value the balance still holds of the receipt, the books follow (Dr 531 c, Cr 205 v, the difference to 701), and every refusal writes
/// nothing. The host is shared by the class; every Fact opens its own company.
/// </summary>
public sealed class ReceiptCancelTests(PostgresFixture postgres, SharedHost host) : IAsyncLifetime, IClassFixture<SharedHost>, IClassFixture<PostgresFixture>
{
    private const string Receipts = "/api/inventory/receipts";

    private BffHarness _harness = null!;

    private SalesHarness _company = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _harness = await host.EnsureStartedAsync(postgres);
        _company = SalesHarness.OnHost(_harness, "receipt-cancel");
        await _company.InitializeAsync();
    }

    public async ValueTask DisposeAsync() => await _company.DisposeAsync();

    [Fact]
    public async Task Nothing_sold_the_stock_and_the_books_are_as_before_the_receipt()
    {
        var (warehouse, product) = await ReadyAsync();
        Guid receipt = default;
        await _company.TrackedAsync(async () => receipt = await ReceivedAsync(warehouse, product, "4", "25"));

        JsonElement cancelled = default;
        await _company.TrackedAsync(async () => cancelled = await CancelledAsync(await CancelAsync(receipt, "Wrong supplier")));

        Assert.Equal(receipt, cancelled.GetProperty("id").GetGuid());
        Assert.Equal("posted", cancelled.GetProperty("status").GetString());
        Assert.Equal("Wrong supplier", cancelled.GetProperty("cancelReason").GetString());
        Assert.NotEqual(JsonValueKind.Null, cancelled.GetProperty("cancelledAt").ValueKind);
        Assert.NotEqual(JsonValueKind.Null, cancelled.GetProperty("cancelledBy").ValueKind);
        var reversal = cancelled.GetProperty("reversalDocumentId").GetGuid();
        Assert.Equal(
            ["receipt_cancel|-4.0000|25.0000|-100.00|no key"],
            await RowsAsync(
                $"""
                SELECT kind || '|' || round(quantity, 4) || '|' || round(unit_cost, 4) || '|' || total_cost::numeric(18, 2) || '|' || coalesce(source_key, 'no key')
                  FROM inventory.stock_movements WHERE document_id = '{reversal}' ORDER BY line_no
                """));
        Assert.Equal(["0.0000|0.00|0.0000"], await BalancesAsync());

        // 300 (suppliers) and 330 (goods) each net to nothing, and 731 was not touched: what the receipt cost is what leaves.
        Assert.Equal(["300|0.00", "330|0.00"], await NetByAccountAsync("330", "300", "731"));
    }

    [Fact]
    public async Task After_a_sale_the_stock_gives_up_what_it_still_holds_and_the_rest_goes_to_cost_of_goods_sold()
    {
        var (warehouse, product) = await ReadyAsync();
        Guid second = default;
        await _company.TrackedAsync(async () =>
        {
            await ReceivedAsync(warehouse, product, "6", "10");
            second = await ReceivedAsync(warehouse, product, "4", "25");
            Assert.Equal(HttpStatusCode.Created, (await IssueAsync(warehouse, product, "6")).StatusCode);
        });

        // 10 units were worth 160; 6 left at 16, so 4 are worth 64. The receipt cost 100: 64 comes out of stock, 36 is cost of sales.
        JsonElement cancelled = default;
        await _company.TrackedAsync(async () => cancelled = await CancelledAsync(await CancelAsync(second, "Returned to the supplier")));

        Assert.Equal(
            ["receipt_cancel|-4.0000|16.0000|-64.00"],
            await RowsAsync(
                $"""
                SELECT kind || '|' || round(quantity, 4) || '|' || round(unit_cost, 4) || '|' || total_cost::numeric(18, 2)
                  FROM inventory.stock_movements WHERE document_id = '{cancelled.GetProperty("reversalDocumentId").GetGuid()}'
                """));
        Assert.Equal(["0.0000|0.00|10.0000"], await BalancesAsync());

        var dump = await RowsAsync($"SELECT account_code || '|' || debit || '|' || credit FROM ledger.journal_lines WHERE tenant_id = '{_company.Tenant.Value}'");
        var failures = await RowsAsync($"SELECT count(*)::text FROM ledger.posting_failures WHERE tenant_id = '{_company.Tenant.Value}'");
        Assert.True(dump.Count > 0, $"no lines; failures {string.Join(",", failures)}");

        // 330 is empty again; A's 60 is still owed (300), and the 60 of net cost of sales is the 96 of the sale less the 36 this gave back.
        Assert.Equal(["300|-60.00", "330|0.00", "731|60.00"], await NetByAccountAsync("330", "300", "731"));
    }

    [Fact]
    public async Task The_last_unit_cost_is_the_latest_receipt_that_is_not_cancelled()
    {
        var (warehouse, product) = await ReadyAsync();
        await ReceivedAsync(warehouse, product, "2", "10");
        var later = await ReceivedAsync(warehouse, product, "2", "30");
        Assert.Equal(["4.0000|80.00|30.0000"], await BalancesAsync());

        await CancelledAsync(await CancelAsync(later, "Mistyped"));

        Assert.Equal(["2.0000|20.00|10.0000"], await BalancesAsync());
    }

    [Fact]
    public async Task A_second_cancel_with_another_key_is_refused_and_writes_nothing()
    {
        var (warehouse, product) = await ReadyAsync();
        var receipt = await ReceivedAsync(warehouse, product, "2", "10");
        await CancelledAsync(await CancelAsync(receipt, "First"));
        var before = await MovementCountAsync();

        var again = await CancelAsync(receipt, "Second");

        await AssertRefusedAsync(again, "inventory.cancel_already_cancelled");
        Assert.Equal(before, await MovementCountAsync());
        Assert.Equal(["First"], await RowsAsync($"SELECT cancel_reason FROM inventory.stock_documents WHERE id = '{receipt}'"));
    }

    [Fact]
    public async Task Less_in_stock_than_the_receipt_brought_is_refused_with_every_product_named_even_when_negative_stock_is_allowed()
    {
        var (warehouse, first) = await ReadyAsync();
        var second = await _company.CreateProductAsync("P-2");
        var receipt = await PostedAsync(await _company.PostJsonAsync(
            Receipts,
            new
            {
                warehouseId = warehouse,
                lines = new[]
                {
                    new { productId = first, quantity = "3", unitCost = "10" },
                    new { productId = first, quantity = "2", unitCost = "10" },
                    new { productId = second, quantity = "4", unitCost = "10" },
                },
            }));
        Assert.Equal(HttpStatusCode.OK, (await _company.PutJsonAsync("/api/inventory/settings", new { allowNegativeStock = true })).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await IssueAsync(warehouse, first, "2")).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await IssueAsync(warehouse, second, "1")).StatusCode);
        var before = await MovementCountAsync();

        var refused = await CancelAsync(receipt, "Mistake");

        var body = await AssertRefusedAsync(refused, "inventory.cancel_not_enough_stock");
        var products = body.GetProperty("products").EnumerateArray().ToList();
        Assert.Equal(2, products.Count);
        var firstItem = products.Single(item => item.GetProperty("productId").GetGuid() == first);
        Assert.Equal("5", firstItem.GetProperty("received").GetString());
        Assert.Equal("3", firstItem.GetProperty("available").GetString());
        Assert.Equal(before, await MovementCountAsync());
        Assert.Equal(["0"], await RowsAsync($"SELECT count(*)::text FROM inventory.stock_documents WHERE cancelled_at IS NOT NULL AND tenant_id = '{_company.Tenant.Value}'"));
    }

    [Fact]
    public async Task One_series_with_less_left_than_it_brought_refuses_even_when_the_product_as_a_whole_has_enough()
    {
        var (warehouse, product) = await ReadyAsync();
        await UseSeriesAsync(product);

        var silver = await SeriesAsync(product, "Ag");
        var gold = await SeriesAsync(product, "Au");
        Assert.Equal(HttpStatusCode.Created, (await _company.PostJsonAsync(Receipts, new { warehouseId = warehouse, lines = new[] { new { productId = product, quantity = "10", unitCost = "10", characteristicId = gold } } })).StatusCode);
        var receipt = await PostedAsync(await _company.PostJsonAsync(Receipts, new { warehouseId = warehouse, lines = new[] { new { productId = product, quantity = "5", unitCost = "10", characteristicId = silver } } }));
        Assert.Equal(HttpStatusCode.Created, (await _company.PostJsonAsync("/api/inventory/issues", new { warehouseId = warehouse, lines = new[] { new { productId = product, quantity = "3", characteristicId = silver } } })).StatusCode);
        var before = await MovementCountAsync();

        // 12 of the product are left, more than the 5 the receipt brought, but only 2 of the silver.
        var body = await AssertRefusedAsync(await CancelAsync(receipt, "Mistake"), "inventory.cancel_not_enough_stock");

        var item = Assert.Single(body.GetProperty("products").EnumerateArray());
        Assert.Equal("5", item.GetProperty("received").GetString());
        Assert.Equal("2", item.GetProperty("available").GetString());
        Assert.Equal(before, await MovementCountAsync());
    }

    [Theory]
    [InlineData("issue")]
    [InlineData("transfer")]
    public async Task A_document_that_is_not_a_receipt_is_refused(string kind)
    {
        var (warehouse, product) = await ReadyAsync();
        await ReceivedAsync(warehouse, product, "5", "10");
        HttpResponseMessage posted;
        if (kind == "issue")
        {
            posted = await IssueAsync(warehouse, product, "1");
        }
        else
        {
            var target = await _company.CreateWarehouseAsync("SHOP");
            posted = await _company.PostJsonAsync(
                "/api/inventory/transfers",
                new { warehouseId = warehouse, targetWarehouseId = target, lines = new[] { new { productId = product, quantity = "1" } } });
        }

        var id = await PostedAsync(posted);
        var before = await MovementCountAsync();

        await AssertRefusedAsync(await CancelAsync(id, "No"), "inventory.cancel_not_receipt");
        Assert.Equal(before, await MovementCountAsync());
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("501")]
    [InlineData("bad\u0000reason")]
    [InlineData("zero\u200Bwidth")]
    public async Task A_missing_blank_or_overlong_reason_is_refused_and_nothing_is_written(string? reason)
    {
        var (warehouse, product) = await ReadyAsync();
        var receipt = await ReceivedAsync(warehouse, product, "2", "10");
        var before = await MovementCountAsync();

        var response = await CancelAsync(receipt, reason == "501" ? new string('x', 501) : reason);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(before, await MovementCountAsync());
        Assert.Equal(["0"], await RowsAsync($"SELECT count(*)::text FROM inventory.stock_documents WHERE cancelled_at IS NOT NULL AND tenant_id = '{_company.Tenant.Value}'"));
    }

    [Fact]
    public async Task Another_companys_receipt_is_not_found()
    {
        var (warehouse, product) = await ReadyAsync();
        var receipt = await ReceivedAsync(warehouse, product, "2", "10");
        await using var other = SalesHarness.OnHost(_harness, "receipt-cancel-other");
        await other.InitializeAsync();

        var response = await other.PostJsonAsync($"{Receipts}/{receipt}/cancel", new { reason = "Not mine" });

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal(["0"], await RowsAsync($"SELECT count(*)::text FROM inventory.stock_documents WHERE cancelled_at IS NOT NULL AND tenant_id = '{_company.Tenant.Value}'"));
    }

    [Fact]
    public async Task The_database_keeps_a_reason_to_a_cancelled_receipt_and_refuses_the_cancel_columns_on_a_draft_or_an_issue()
    {
        var (warehouse, product) = await ReadyAsync();
        var receipt = await ReceivedAsync(warehouse, product, "2", "10");

        var reason = await Assert.ThrowsAsync<PostgresException>(async () =>
        {
            await using var owner = await OwnerAsync();
            await TestDatabase.ExecuteAsync(owner, $"UPDATE inventory.stock_documents SET cancel_reason = 'x' WHERE id = '{receipt}'", Ct);
        });
        Assert.Equal(PostgresErrorCodes.CheckViolation, reason.SqlState);
        Assert.Contains("ck_stock_documents_cancel_reason", reason.MessageText, StringComparison.Ordinal);

        var issue = await PostedAsync(await IssueAsync(warehouse, product, "1"));
        var columns = await Assert.ThrowsAsync<PostgresException>(async () =>
        {
            await using var owner = await OwnerAsync();
            await TestDatabase.ExecuteAsync(
                owner,
                $"UPDATE inventory.stock_documents SET cancelled_at = now(), cancelled_by = gen_random_uuid(), reversal_document_id = gen_random_uuid() WHERE id = '{issue}'",
                Ct);
        });
        Assert.Equal(PostgresErrorCodes.CheckViolation, columns.SqlState);
    }

    [Fact]
    public async Task The_reason_of_a_cancelled_receipt_can_be_erased_and_never_rewritten()
    {
        var (warehouse, product) = await ReadyAsync();
        var receipt = await ReceivedAsync(warehouse, product, "2", "10");
        await CancelledAsync(await CancelAsync(receipt, "Wrong supplier"));
        await using var owner = await OwnerAsync();
        Task SetAsync(string value) =>
            TestDatabase.ExecuteAsync(owner, $"UPDATE inventory.stock_documents SET cancel_reason = {value} WHERE id = '{receipt}'", Ct);

        var rewritten = await Assert.ThrowsAsync<PostgresException>(() => SetAsync("'Another reason'"));
        Assert.Equal(PostgresErrorCodes.RestrictViolation, rewritten.SqlState);

        await SetAsync("NULL");
        Assert.Equal(["erased"], await RowsAsync($"SELECT coalesce(cancel_reason, 'erased') FROM inventory.stock_documents WHERE id = '{receipt}'"));

        var writtenAgain = await Assert.ThrowsAsync<PostgresException>(() => SetAsync("'Another reason'"));
        Assert.Equal(PostgresErrorCodes.RestrictViolation, writtenAgain.SqlState);
    }

    [Fact]
    public async Task Stock_counted_after_the_receipt_refuses_and_names_the_product()
    {
        var (warehouse, product) = await ReadyAsync();
        var untouched = await _company.CreateProductAsync("P-2");
        var receipt = await ReceivedAsync(warehouse, product, "5", "10");
        await ReceivedAsync(warehouse, untouched, "1", "10");
        var count = (await _company.PostJsonAsync("/api/inventory/counts", new { warehouseId = warehouse, lines = new[] { new { productId = product, countedQuantity = "5" } } }));
        var counted = JsonDocument.Parse(await count.Content.ReadAsStringAsync(Ct)).RootElement.GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.OK, (await _company.PostJsonAsync($"/api/inventory/counts/{counted}/post", new { })).StatusCode);
        var before = await MovementCountAsync();

        var body = await AssertRefusedAsync(await CancelAsync(receipt, "Mistake"), "inventory.cancel_counted_after");

        var named = Assert.Single(body.GetProperty("products").EnumerateArray());
        Assert.Equal(product, named.GetProperty("productId").GetGuid());
        var by = Assert.Single(named.GetProperty("counts").EnumerateArray());
        Assert.StartsWith("IV/", by.GetProperty("number").GetString(), StringComparison.Ordinal);
        Assert.Contains($"{by.GetProperty("number").GetString()} of {by.GetProperty("date").GetString()}", body.GetProperty("title").GetString(), StringComparison.Ordinal);
        Assert.Equal(before, await MovementCountAsync());
        Assert.Equal(["0"], await RowsAsync($"SELECT count(*)::text FROM inventory.stock_documents WHERE cancelled_at IS NOT NULL AND tenant_id = '{_company.Tenant.Value}'"));
    }

    [Fact]
    public async Task A_receipt_whose_journal_entry_was_reversed_by_hand_is_refused()
    {
        var (warehouse, product) = await ReadyAsync();
        Guid receipt = default;
        await _company.TrackedAsync(async () => receipt = await ReceivedAsync(warehouse, product, "5", "10"));
        await using (var owner = await OwnerAsync())
        {
            var inserted = await TestDatabase.ExecuteAsync(
                owner,
                $"""
                INSERT INTO ledger.journal_entries (id, tenant_id, date, reverses_entry_id, description, source_type, source_event_id, posted_at)
                SELECT gen_random_uuid(), tenant_id, date, id, 'Hand reversal', 'inventory.movement_reversal', gen_random_uuid(), now()
                  FROM ledger.journal_entries WHERE tenant_id = '{_company.Tenant.Value}' AND source_type = 'inventory.movement'
                """,
                Ct);
            Assert.True(inserted > 0);
        }

        var before = await MovementCountAsync();

        await AssertRefusedAsync(await CancelAsync(receipt, "Mistake"), "inventory.cancel_entry_reversed");

        Assert.Equal(before, await MovementCountAsync());
        Assert.Equal(["5.0000|50.00|10.0000"], await BalancesAsync());
    }

    [Fact]
    public async Task Stock_that_holds_no_value_refuses_the_cancel()
    {
        var (warehouse, product) = await ReadyAsync();
        var receipt = await ReceivedAsync(warehouse, product, "5", "10");
        await using (var owner = await OwnerAsync())
        {
            await TestDatabase.ExecuteAsync(owner, $"UPDATE inventory.stock_balances SET total_cost = 0 WHERE tenant_id = '{_company.Tenant.Value}'", Ct);
        }

        var body = await AssertRefusedAsync(await CancelAsync(receipt, "Mistake"), "inventory.cancel_no_value");

        Assert.Equal(product, Assert.Single(body.GetProperty("products").EnumerateArray()).GetProperty("productId").GetGuid());
        Assert.Equal(["0"], await RowsAsync($"SELECT count(*)::text FROM inventory.stock_documents WHERE cancelled_at IS NOT NULL AND tenant_id = '{_company.Tenant.Value}'"));
    }

    [Fact]
    public async Task A_cancel_in_a_closed_period_is_refused_and_writes_nothing()
    {
        var (warehouse, product) = await ReadyAsync();
        var receipt = await ReceivedAsync(warehouse, product, "5", "10");
        var before = await MovementCountAsync();
        var closed = _company.Today;

        // The route refuses a closing day that is not past; the cancel is dated today, so only a clock that moved on or a hand edit reaches it.
        await using (var owner = await OwnerAsync())
        {
            await TestDatabase.ExecuteAsync(owner, $"UPDATE identity.tenants SET closed_until = '{closed}' WHERE id = '{_company.Tenant.Value}'", Ct);
        }

        var body = await AssertRefusedAsync(await CancelAsync(receipt, "Mistake"), "inventory.cancel_period_closed");

        Assert.Equal(closed, body.GetProperty("closedUntil").GetString());
        Assert.Equal(before, await MovementCountAsync());
        Assert.Equal(["5.0000|50.00|10.0000"], await BalancesAsync());
    }

    [Fact]
    public async Task An_opening_stock_is_allowed_again_once_the_only_receipt_is_cancelled_and_not_while_it_stands()
    {
        var (warehouse, product) = await ReadyAsync();
        var receipt = await ReceivedAsync(warehouse, product, "5", "10");
        await using (var owner = await OwnerAsync())
        {
            await TestDatabase.ExecuteAsync(owner, $"UPDATE identity.tenants SET country_code = 'AZ' WHERE id = '{_company.Tenant.Value}'", Ct);
        }

        var opening = new { warehouseId = warehouse, asOf = _company.Today, lines = new[] { new { productId = product, quantity = "1", unitCost = "10.00" } } };
        var standing = await _company.PostJsonAsync("/api/inventory/opening-stock", opening);
        Assert.True(standing.StatusCode == HttpStatusCode.Conflict, await standing.Content.ReadAsStringAsync(Ct));

        await CancelledAsync(await CancelAsync(receipt, "Mistake"));

        var allowed = await _company.PostJsonAsync("/api/inventory/opening-stock", opening);
        Assert.True(allowed.StatusCode == HttpStatusCode.Created, await allowed.Content.ReadAsStringAsync(Ct));
    }

    [Fact]
    public async Task A_cancel_of_a_receipt_with_four_series_never_gives_one_a_negative_share_and_the_shares_add_up()
    {
        var (warehouse, product) = await ReadyAsync();
        await UseSeriesAsync(product);

        var series = new List<Guid>();
        foreach (var value in new[] { "R", "G", "B", "S" })
        {
            series.Add(await SeriesAsync(product, value));
        }

        Assert.Equal(
            HttpStatusCode.Created,
            (await _company.PostJsonAsync(Receipts, new { warehouseId = warehouse, lines = series.Select(id => new { productId = product, quantity = "1", unitCost = "0.25", characteristicId = id }) })).StatusCode);
        var receipt = await PostedAsync(await _company.PostJsonAsync(
            Receipts,
            new
            {
                warehouseId = warehouse,
                lines = series.Select((id, index) => new { productId = product, quantity = "1", unitCost = index == 3 ? "0" : "1.00", characteristicId = id }),
            }));
        foreach (var id in series)
        {
            Assert.Equal(HttpStatusCode.Created, (await _company.PostJsonAsync("/api/inventory/issues", new { warehouseId = warehouse, lines = new[] { new { productId = product, quantity = "1", characteristicId = id } } })).StatusCode);
        }

        await _company.TrackedAsync(async () => await CancelledAsync(await CancelAsync(receipt, "Mistake")));

        var shares = await RowsAsync(
            $"""
            SELECT m.total_cost::numeric(18, 2)::text
              FROM inventory.stock_movements m
              JOIN inventory.stock_documents d ON d.reversal_document_id = m.document_id
             WHERE d.id = '{receipt}' AND m.tenant_id = '{_company.Tenant.Value}' ORDER BY m.line_no
            """);
        Assert.Equal(4, shares.Count);
        Assert.All(shares, share => Assert.True(decimal.Parse(share, CultureInfo.InvariantCulture) <= 0m, string.Join(", ", shares)));
        var remaining = Assert.Single(await RowsAsync($"SELECT total_cost::numeric(18, 2)::text FROM inventory.stock_balances WHERE tenant_id = '{_company.Tenant.Value}' AND product_id = '{product}'"));
        Assert.Equal(-2.00m, shares.Sum(share => decimal.Parse(share, CultureInfo.InvariantCulture)));
        Assert.Equal("0.00", remaining);

        // Every entry posts: no failure is left open, and the books hold what the stock holds.
        Assert.Equal(["0"], await RowsAsync($"SELECT count(*)::text FROM ledger.posting_failures WHERE tenant_id = '{_company.Tenant.Value}' AND resolved_at IS NULL"));
        Assert.Equal(["330|0.00"], await NetByAccountAsync("330"));
    }

    [Fact]
    public async Task A_cancel_that_takes_out_two_cents_over_four_equal_parts_leaves_every_movement_at_or_below_zero_and_every_entry_posts()
    {
        var (warehouse, product) = await ReadyAsync();
        await UseSeriesAsync(product);

        var series = new List<Guid>();
        foreach (var value in new[] { "R", "G", "B", "S" })
        {
            series.Add(await SeriesAsync(product, value));
        }

        Assert.Equal(
            HttpStatusCode.Created,
            (await _company.PostJsonAsync(Receipts, new { warehouseId = warehouse, lines = series.Select(id => new { productId = product, quantity = "1", unitCost = "0", characteristicId = id }) })).StatusCode);
        var receipt = await PostedAsync(await _company.PostJsonAsync(
            Receipts,
            new { warehouseId = warehouse, lines = series.Select(id => new { productId = product, quantity = "1", unitCost = "0.01", characteristicId = id }) }));
        foreach (var id in series)
        {
            Assert.Equal(HttpStatusCode.Created, (await _company.PostJsonAsync("/api/inventory/issues", new { warehouseId = warehouse, lines = new[] { new { productId = product, quantity = "1", characteristicId = id } } })).StatusCode);
        }

        await _company.TrackedAsync(async () => await CancelledAsync(await CancelAsync(receipt, "Mistake")));

        var shares = await RowsAsync(
            $"""
            SELECT m.total_cost::numeric(18, 2)::text
              FROM inventory.stock_movements m
              JOIN inventory.stock_documents d ON d.reversal_document_id = m.document_id
             WHERE d.id = '{receipt}' AND m.tenant_id = '{_company.Tenant.Value}' ORDER BY m.line_no
            """);
        Assert.Equal(4, shares.Count);
        Assert.All(shares, share => Assert.True(decimal.Parse(share, CultureInfo.InvariantCulture) <= 0m, string.Join(", ", shares)));
        Assert.Equal(-0.02m, shares.Sum(share => decimal.Parse(share, CultureInfo.InvariantCulture)));
        Assert.Equal(["0"], await RowsAsync($"SELECT count(*)::text FROM ledger.posting_failures WHERE tenant_id = '{_company.Tenant.Value}' AND resolved_at IS NULL"));
        Assert.Equal(["330|0.00"], await NetByAccountAsync("330"));
    }

    [Fact]
    public async Task A_cancel_of_a_receipt_with_two_series_splits_what_the_balance_gave_up_by_series_and_it_equals_the_receipts_cost()
    {
        var (warehouse, product) = await ReadyAsync();
        await UseSeriesAsync(product);
        var red = await SeriesAsync(product, "R");
        var green = await SeriesAsync(product, "G");

        // An earlier receipt stays in stock: only this receipt's own cost (3.00 + 1.00) leaves, not an average of the balance.
        Assert.Equal(
            HttpStatusCode.Created,
            (await _company.PostJsonAsync(Receipts, new { warehouseId = warehouse, lines = new[] { new { productId = product, quantity = "1", unitCost = "0.25", characteristicId = red }, new { productId = product, quantity = "1", unitCost = "0.25", characteristicId = green } } })).StatusCode);
        var receipt = await PostedAsync(await _company.PostJsonAsync(
            Receipts,
            new { warehouseId = warehouse, lines = new[] { new { productId = product, quantity = "1", unitCost = "3.00", characteristicId = red }, new { productId = product, quantity = "1", unitCost = "1.00", characteristicId = green } } }));

        await CancelledAsync(await CancelAsync(receipt, "Mistake"));

        var parts = await RowsAsync(
            $"""
            SELECT m.quantity::numeric(18, 4)::text || '|' || m.total_cost::numeric(18, 2)::text
              FROM inventory.stock_movements m
              JOIN inventory.stock_documents d ON d.reversal_document_id = m.document_id
             WHERE d.id = '{receipt}' AND m.tenant_id = '{_company.Tenant.Value}' ORDER BY m.total_cost
            """);
        Assert.Equal(["-1.0000|-3.00", "-1.0000|-1.00"], parts);
        var received = Assert.Single(await RowsAsync($"SELECT sum(total_cost)::numeric(18, 2)::text FROM inventory.stock_movements WHERE document_id = '{receipt}'"));
        Assert.Equal("4.00", received);
        Assert.Equal(["2.0000|0.50|0.2500"], await BalancesAsync());
    }

    private async Task UseSeriesAsync(Guid product)
    {
        await using var owner = await OwnerAsync();
        await TestDatabase.ExecuteAsync(owner, $"UPDATE catalog.products SET has_characteristics = true WHERE id = '{product}'", Ct);
        await TestDatabase.ExecuteAsync(
            owner,
            "INSERT INTO inventory.settings (id, tenant_id, allow_negative_stock, use_characteristics) "
            + $"VALUES ('{Guid.CreateVersion7()}', '{_company.Tenant.Value}', false, true) ON CONFLICT (tenant_id) DO UPDATE SET use_characteristics = true",
            Ct);
    }

    private async Task<(Guid Warehouse, Guid Product)> ReadyAsync() =>
        (await _company.CreateWarehouseAsync(), await _company.CreateProductAsync());

    private async Task<Guid> SeriesAsync(Guid product, string value)
    {
        var created = await _company.PostJsonAsync($"/api/catalog/products/{product}/characteristics", new { value });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        return (await created.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();
    }

    private async Task<Guid> ReceivedAsync(Guid warehouse, Guid product, string quantity, string unitCost) =>
        await PostedAsync(await _company.PostJsonAsync(
            Receipts,
            new { warehouseId = warehouse, lines = new[] { new { productId = product, quantity, unitCost } } }));

    private Task<HttpResponseMessage> IssueAsync(Guid warehouse, Guid product, string quantity) =>
        _company.PostJsonAsync("/api/inventory/issues", new { warehouseId = warehouse, lines = new[] { new { productId = product, quantity } } });

    private Task<HttpResponseMessage> CancelAsync(Guid receipt, string? reason) =>
        _company.PostJsonAsync($"{Receipts}/{receipt}/cancel", new { reason });

    private static async Task<Guid> PostedAsync(HttpResponseMessage response)
    {
        var body = await response.Content.ReadAsStringAsync(Ct);
        Assert.True(response.StatusCode == HttpStatusCode.Created, $"{(int)response.StatusCode} {body}");
        return JsonDocument.Parse(body).RootElement.GetProperty("documentId").GetGuid();
    }

    private static async Task<JsonElement> CancelledAsync(HttpResponseMessage response)
    {
        var body = await response.Content.ReadAsStringAsync(Ct);
        Assert.True(response.StatusCode == HttpStatusCode.OK, $"{(int)response.StatusCode} {body}");
        return JsonDocument.Parse(body).RootElement.Clone();
    }

    private static async Task<JsonElement> AssertRefusedAsync(HttpResponseMessage response, string code)
    {
        var body = await response.Content.ReadAsStringAsync(Ct);
        Assert.True(response.StatusCode == HttpStatusCode.Conflict, $"{(int)response.StatusCode} {body}");
        var problem = JsonDocument.Parse(body).RootElement.Clone();
        Assert.Equal(code, problem.GetProperty("code").GetString());
        return problem;
    }

    private async Task<string> MovementCountAsync() =>
        Assert.Single(await RowsAsync($"SELECT count(*)::text FROM inventory.stock_movements WHERE tenant_id = '{_company.Tenant.Value}'"));

    private Task<List<string>> BalancesAsync() => RowsAsync(
        $"SELECT round(quantity, 4) || '|' || total_cost::numeric(18, 2) || '|' || round(last_unit_cost, 4) FROM inventory.stock_balances WHERE tenant_id = '{_company.Tenant.Value}'");

    private Task<List<string>> NetByAccountAsync(params string[] accounts) => RowsAsync(
        $"""
        SELECT account_code || '|' || (sum(debit) - sum(credit))::numeric(18, 2)
          FROM ledger.journal_lines
         WHERE tenant_id = '{_company.Tenant.Value}' AND account_code IN ({string.Join(", ", accounts.Select(code => $"'{code}'"))})
         GROUP BY account_code ORDER BY account_code
        """);

    private async Task<List<string>> RowsAsync(string sql)
    {
        await using var owner = await OwnerAsync();
        return await TestDatabase.StringsAsync(owner, sql, Ct);
    }

    private Task<NpgsqlConnection> OwnerAsync() => TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
}
