using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ErpCore.IntegrationTests.Auth;
using ErpCore.IntegrationTests.Payments;
using ErpCore.IntegrationTests.Sales;
using ErpCore.SharedKernel;

namespace ErpCore.IntegrationTests.Inventory;

/// <summary>
/// The document journal and the document itself (GH #772, PR C): <c>GET /api/inventory/documents</c> and <c>/documents/{id}</c>, and
/// the paging of <c>GET /api/inventory/counts</c>. The host is shared by the class; every Fact opens its own company, because the
/// Facts assert whole lists.
/// </summary>
public sealed class StockDocumentReadTests(PostgresFixture postgres, SharedHost host) : IAsyncLifetime, IClassFixture<SharedHost>, IClassFixture<PostgresFixture>
{
    private const string Documents = "/api/inventory/documents";

    private BffHarness _harness = null!;

    private SalesHarness _company = null!;

    private int _inserted;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private int Year => CompanyTime.Today(_harness.Clock.UtcNow, "Europe/Warsaw").Year;

    private string Today => CompanyTime.Today(_harness.Clock.UtcNow, "Europe/Warsaw").ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    public async ValueTask InitializeAsync()
    {
        _harness = await host.EnsureStartedAsync(postgres);
        _company = SalesHarness.OnHost(_harness, "docreads");
        await _company.InitializeAsync();
    }

    public async ValueTask DisposeAsync() => await _company.DisposeAsync();

    [Fact]
    public async Task The_journal_lists_each_kind_with_its_number_and_line_count()
    {
        var source = await _company.CreateWarehouseAsync("MAIN");
        var target = await _company.CreateWarehouseAsync("SHOP");
        var first = await _company.CreateProductAsync("P-1");
        var second = await _company.CreateProductAsync("P-2");
        var receipt = await PostAsync("receipts", new { warehouseId = source, lines = new[] { Received(first, "10", "4"), Received(second, "5", "2") } });
        var issue = await PostAsync("issues", new { warehouseId = source, lines = new[] { Moved(first, "3") }, comment = "broken box" });
        var transfer = await PostAsync("transfers", new { warehouseId = source, targetWarehouseId = target, lines = new[] { Moved(first, "2"), Moved(second, "1") } });

        var page = await GetAsync(Documents);

        Assert.Equal(JsonValueKind.Null, page.GetProperty("nextCursor").ValueKind);
        var rows = page.GetProperty("items").EnumerateArray().ToList();
        Assert.Equal([transfer, issue, receipt], rows.Select(Id));
        Assert.Equal([$"YR/{Year}/0001", $"MX/{Year}/0001", $"MD/{Year}/0001"], rows.Select(row => row.GetProperty("number").GetString()));
        Assert.Equal(["transfer", "issue", "receipt"], rows.Select(row => row.GetProperty("kind").GetString()));

        // A moved product is one line, not one per warehouse.
        Assert.Equal([2, 1, 2], rows.Select(row => row.GetProperty("lineCount").GetInt32()));
        Assert.Equal([null, "broken box", null], rows.Select(row => row.GetProperty("comment").GetString()));
        Assert.All(rows, row =>
        {
            Assert.Equal(Today, row.GetProperty("documentDate").GetString());
            Assert.Equal("posted", row.GetProperty("status").GetString());
            Assert.Equal(source, row.GetProperty("warehouseId").GetGuid());
            Assert.False(row.GetProperty("hasZeroCost").GetBoolean());
        });
        Assert.Equal(target, rows[0].GetProperty("targetWarehouseId").GetGuid());
        Assert.Equal(JsonValueKind.Null, rows[1].GetProperty("targetWarehouseId").ValueKind);

        foreach (var (kind, id) in new[] { ("receipt", receipt), ("issue", issue), ("transfer", transfer) })
        {
            Assert.Equal([id], await IdsAsync($"{Documents}?kind={kind}"));
        }
    }

    [Fact]
    public async Task The_journal_shows_the_supplier_and_the_sum_of_a_receipt_and_of_nothing_else()
    {
        var source = await _company.CreateWarehouseAsync("MAIN");
        var target = await _company.CreateWarehouseAsync("SHOP");
        var first = await _company.CreateProductAsync("P-1");
        var second = await _company.CreateProductAsync("P-2");
        var supplier = await _company.SupplierAsync("Alfa MMC");
        var named = await PostAsync("receipts", new { warehouseId = source, supplierId = supplier, lines = new[] { Received(first, "3", "7.3137"), Received(second, "5", "2") } });
        var unnamed = await PostAsync("receipts", new { warehouseId = source, lines = new[] { Received(first, "1", "4") } });
        var issue = await PostAsync("issues", new { warehouseId = source, lines = new[] { Moved(first, "3") } });
        var transfer = await PostAsync("transfers", new { warehouseId = source, targetWarehouseId = target, lines = new[] { Moved(second, "2") } });

        var rows = (await GetAsync(Documents)).GetProperty("items").EnumerateArray().ToDictionary(Id);

        Assert.Equal("Alfa MMC", rows[named].GetProperty("supplierName").GetString());
        // 21.94 (3 at 7.3137) and 10.00: the value the document itself shows, not one changed by what left the stock later.
        var lines = Lines(await GetAsync($"{Documents}/{named}"));
        Assert.Equal(31.94m, StockPostingTests.Amount(rows[named].GetProperty("totalCost").GetProperty("amount")));
        Assert.Equal(31.94m, lines.Sum(line => line.TotalCost));
        Assert.Equal("4.00", rows[unnamed].GetProperty("totalCost").GetProperty("amount").GetString());
        Assert.False(rows[unnamed].TryGetProperty("supplierName", out _));
        Assert.All([rows[issue], rows[transfer]], row => Assert.False(row.TryGetProperty("totalCost", out _) || row.TryGetProperty("supplierName", out _)));
    }

    [Fact]
    public async Task The_journal_pages_without_gaps_or_repeats()
    {
        var warehouse = await _company.CreateWarehouseAsync();

        // Two dates share the page borders, and the newest id has the oldest date: the order is by date first, then by id.
        var third = await InsertAsync(warehouse, "2026-03-02");
        var second = await InsertAsync(warehouse, "2026-03-02");
        var first = await InsertAsync(warehouse, "2026-03-02");
        var fourth = await InsertAsync(warehouse, "2026-03-01");
        var last = await InsertAsync(warehouse, "2026-02-01");
        Guid[] expected = [first, second, third, fourth, last];

        var seen = new List<Guid>();
        var sizes = new List<int>();
        string? cursor = null;
        do
        {
            var page = await GetAsync($"{Documents}?limit=2{(cursor is null ? string.Empty : $"&cursor={cursor}")}");
            var ids = page.GetProperty("items").EnumerateArray().Select(Id).ToList();
            seen.AddRange(ids);
            sizes.Add(ids.Count);
            cursor = page.GetProperty("nextCursor").GetString();
        }
        while (cursor is not null && sizes.Count < 10);

        Assert.Equal(expected, seen);
        Assert.Equal([2, 2, 1], sizes);

        // A limit out of range is brought into it.
        Assert.Equal([first], await IdsAsync($"{Documents}?limit=0"));
        Assert.Equal(expected, await IdsAsync($"{Documents}?limit=100000"));

        // A page that ends on the last document has no next one.
        Assert.Equal(JsonValueKind.Null, (await GetAsync($"{Documents}?limit=5")).GetProperty("nextCursor").ValueKind);
    }

    [Fact]
    public async Task The_journal_filters_by_date_and_by_either_warehouse()
    {
        var main = await _company.CreateWarehouseAsync("MAIN");
        var shop = await _company.CreateWarehouseAsync("SHOP");
        var january = await InsertAsync(main, "2026-01-31");
        var february = await InsertAsync(shop, "2026-02-01");
        var moved = await InsertAsync(main, "2026-02-28", "transfer", shop);
        var march = await InsertAsync(main, "2026-03-01");

        Assert.Equal([moved, february], await IdsAsync($"{Documents}?from=2026-02-01&to=2026-02-28"));
        Assert.Equal([march, moved], await IdsAsync($"{Documents}?from=2026-02-28"));
        Assert.Equal([february, january], await IdsAsync($"{Documents}?to=2026-02-01"));
        Assert.Equal([moved, february], await IdsAsync($"{Documents}?warehouseId={shop}"));
        Assert.Equal([march, moved, january], await IdsAsync($"{Documents}?warehouseId={main}"));
        Assert.Empty(await IdsAsync($"{Documents}?warehouseId={Guid.NewGuid()}"));
    }

    [Fact]
    public async Task A_document_shows_its_lines_as_they_were_entered()
    {
        var source = await _company.CreateWarehouseAsync("MAIN");
        var target = await _company.CreateWarehouseAsync("SHOP");
        var first = await _company.CreateProductAsync("P-1");
        var second = await _company.CreateProductAsync("P-2");
        var receipt = await PostAsync("receipts", new { warehouseId = source, lines = new[] { Received(second, "5", "2.5"), Received(first, "10", "4") } });
        var issue = await PostAsync("issues", new { warehouseId = source, lines = new[] { Moved(first, "3") } });
        var transfer = await PostAsync("transfers", new { warehouseId = source, targetWarehouseId = target, lines = new[] { Moved(first, "2"), Moved(second, "1") } });

        var received = await GetAsync($"{Documents}/{receipt}");
        Assert.Equal(receipt, Id(received));
        Assert.Equal("receipt", received.GetProperty("kind").GetString());
        Assert.Equal($"MD/{Year}/0001", received.GetProperty("number").GetString());
        Assert.Equal(Today, received.GetProperty("documentDate").GetString());
        Assert.Equal("posted", received.GetProperty("status").GetString());
        Assert.Equal(source, received.GetProperty("warehouseId").GetGuid());
        Assert.Equal(JsonValueKind.Null, received.GetProperty("targetWarehouseId").ValueKind);
        Assert.Equal(JsonValueKind.Null, received.GetProperty("comment").ValueKind);
        Assert.Equal([(1, second, 5m, 2.5m, 12.5m), (2, first, 10m, 4m, 40m)], Lines(received));

        Assert.Equal([(1, first, 3m, 4m, 12m)], Lines(await GetAsync($"{Documents}/{issue}")));

        var transferred = await GetAsync($"{Documents}/{transfer}");
        Assert.Equal(target, transferred.GetProperty("targetWarehouseId").GetGuid());
        Assert.Equal([(1, first, 2m, 4m, 8m), (2, second, 1m, 2.5m, 2.5m)], Lines(transferred));

        // The cost is in the company's currency, as in the movements.
        var movements = await GetAsync($"/api/inventory/movements?productId={first}");
        Assert.Equal(
            movements.GetProperty("items")[0].GetProperty("totalCost").GetProperty("currency").GetString(),
            received.GetProperty("lines")[0].GetProperty("totalCost").GetProperty("currency").GetString());
    }

    [Fact]
    public async Task The_journal_marks_the_documents_that_were_posted_at_zero_cost()
    {
        var source = await _company.CreateWarehouseAsync("MAIN");
        var target = await _company.CreateWarehouseAsync("SHOP");
        var free = await _company.CreateProductAsync("P-1");
        var paid = await _company.CreateProductAsync("P-2");
        var freeReceipt = await PostAsync("receipts", new { warehouseId = source, lines = new[] { Received(paid, "5", "2"), Received(free, "5", "0") } });
        var paidReceipt = await PostAsync("receipts", new { warehouseId = source, lines = new[] { Received(paid, "5", "2") } });
        var freeIssue = await PostAsync("issues", new { warehouseId = source, lines = new[] { Moved(free, "1"), Moved(paid, "1") } });
        var freeTransfer = await PostAsync("transfers", new { warehouseId = source, targetWarehouseId = target, lines = new[] { Moved(free, "1") } });
        var paidTransfer = await PostAsync("transfers", new { warehouseId = source, targetWarehouseId = target, lines = new[] { Moved(paid, "1") } });

        var marks = (await GetAsync(Documents)).GetProperty("items").EnumerateArray()
            .ToDictionary(Id, row => row.GetProperty("hasZeroCost").GetBoolean());

        Assert.Equal(
            new Dictionary<Guid, bool>
            {
                [freeReceipt] = true,
                [paidReceipt] = false,
                [freeIssue] = true,
                [freeTransfer] = true,
                [paidTransfer] = false,
            },
            marks);

        // A zero has no minus sign.
        var line = (await GetAsync($"{Documents}/{freeTransfer}")).GetProperty("lines")[0];
        Assert.DoesNotContain("-", line.GetProperty("totalCost").GetProperty("amount").GetString()!, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_document_older_than_the_numbering_has_no_number_and_keeps_its_signs()
    {
        var warehouse = await _company.CreateWarehouseAsync();
        var product = await _company.CreateProductAsync();
        var document = await InsertAsync(warehouse, "2026-01-15", "legacy");
        await using (var owner = await OwnerAsync())
        {
            foreach (var (line, quantity) in new[] { (1, 4), (2, -3) })
            {
                await TestDatabase.ExecuteAsync(
                    owner,
                    $"""
                    INSERT INTO inventory.stock_movements
                      (id, tenant_id, document_id, line_no, kind, warehouse_id, product_id, quantity, unit_cost, total_cost, occurred_at, source_key, created_by)
                    VALUES ('{Guid.CreateVersion7()}', '{_company.Tenant.Value}', '{document}', {line}, 'receipt', '{warehouse}', '{product}', {quantity}, 2, {quantity * 2}, now(), NULL, NULL)
                    """,
                    Ct);
            }
        }

        var row = Assert.Single((await GetAsync($"{Documents}?kind=legacy")).GetProperty("items").EnumerateArray());
        Assert.Equal(document, Id(row));
        Assert.Equal(JsonValueKind.Null, row.GetProperty("number").ValueKind);
        Assert.Equal("2026-01-15", row.GetProperty("documentDate").GetString());
        Assert.Equal(2, row.GetProperty("lineCount").GetInt32());

        var detail = await GetAsync($"{Documents}/{document}");
        Assert.Equal(JsonValueKind.Null, detail.GetProperty("number").ValueKind);
        Assert.Equal([(1, product, 4m, 2m, 8m), (2, product, -3m, 2m, -6m)], Lines(detail));
    }

    [Fact]
    public async Task Another_company_sees_none_of_the_documents()
    {
        var warehouse = await _company.CreateWarehouseAsync();
        var document = await InsertAsync(warehouse, "2026-03-01");
        var other = await host.OpenCompanyAsync("docreads-other");

        var list = await other.Browser.GetFromJsonAsync<JsonElement>(Documents, Ct);
        Assert.Empty(list.GetProperty("items").EnumerateArray());

        using var detail = await other.Browser.GetAsync($"{Documents}/{document}", Ct);
        Assert.Equal(HttpStatusCode.NotFound, detail.StatusCode);
        Assert.Equal("inventory.not_found", await CodeAsync(detail));

        // A foreign id is refused as a cursor exactly like one that does not exist.
        using var cursor = await other.Browser.GetAsync($"{Documents}?cursor={document}", Ct);
        Assert.Equal(HttpStatusCode.BadRequest, cursor.StatusCode);
        Assert.Equal("inventory.request_invalid", await CodeAsync(cursor));
    }

    [Theory]
    [InlineData("kind=count")]
    [InlineData("kind=Receipt")]
    [InlineData("from=2026-03-02&to=2026-03-01")]
    [InlineData("cursor=0199b0c0-0000-7000-8000-000000000000")]
    public async Task A_filter_that_cannot_be_read_is_refused(string query)
    {
        using var refused = await _company.Client.GetAsync($"{Documents}?{query}", Ct);

        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        Assert.Equal("inventory.request_invalid", await CodeAsync(refused));
    }

    [Fact]
    public async Task An_old_style_counts_call_is_unchanged()
    {
        var warehouse = await _company.CreateWarehouseAsync();
        var first = await CreateCountAsync(warehouse);
        var second = await CreateCountAsync(warehouse);
        var third = await CreateCountAsync(warehouse);

        // A cursor without a limit was never read, so it still changes nothing.
        foreach (var path in new[] { "/api/inventory/counts", $"/api/inventory/counts?cursor={second}" })
        {
            using var answer = await _company.Client.GetAsync(path, Ct);

            Assert.Equal(HttpStatusCode.OK, answer.StatusCode);
            Assert.False(answer.Headers.Contains("Next-Cursor"));
            var body = await answer.Content.ReadFromJsonAsync<JsonElement>(Ct);
            Assert.Equal(JsonValueKind.Array, body.ValueKind);
            Assert.Equal([third, second, first], body.EnumerateArray().Select(Id));
        }
    }

    [Fact]
    public async Task Counts_with_a_limit_come_in_pages()
    {
        var warehouse = await _company.CreateWarehouseAsync();
        var expected = new List<Guid>();
        for (var i = 0; i < 5; i++)
        {
            expected.Insert(0, await CreateCountAsync(warehouse));
        }

        // Counts started at one instant are told apart by their id.
        await using (var owner = await OwnerAsync())
        {
            await TestDatabase.ExecuteAsync(
                owner,
                $"UPDATE inventory.stock_counts SET created_at = TIMESTAMPTZ '2026-03-01 10:00:00+00' WHERE tenant_id = '{_company.Tenant.Value}' AND id <> '{expected[0]}'",
                Ct);
            await TestDatabase.ExecuteAsync(
                owner,
                $"UPDATE inventory.stock_counts SET created_at = TIMESTAMPTZ '2026-03-02 10:00:00+00' WHERE id = '{expected[0]}'",
                Ct);
        }

        var seen = new List<Guid>();
        var sizes = new List<int>();
        string? cursor = null;
        do
        {
            using var answer = await _company.Client.GetAsync($"/api/inventory/counts?limit=2{(cursor is null ? string.Empty : $"&cursor={cursor}")}", Ct);
            Assert.Equal(HttpStatusCode.OK, answer.StatusCode);
            var ids = (await answer.Content.ReadFromJsonAsync<JsonElement>(Ct)).EnumerateArray().Select(Id).ToList();
            seen.AddRange(ids);
            sizes.Add(ids.Count);
            cursor = answer.Headers.TryGetValues("Next-Cursor", out var values) ? Assert.Single(values) : null;
        }
        while (cursor is not null && sizes.Count < 10);

        Assert.Equal(expected, seen);
        Assert.Equal([2, 2, 1], sizes);

        using var unknown = await _company.Client.GetAsync($"/api/inventory/counts?limit=2&cursor={Guid.NewGuid()}", Ct);
        Assert.Equal(HttpStatusCode.BadRequest, unknown.StatusCode);
        Assert.Equal("inventory.request_invalid", await CodeAsync(unknown));
    }

    [Fact]
    public async Task The_counts_list_shows_the_number_and_date_of_a_posted_count()
    {
        var warehouse = await _company.CreateWarehouseAsync();
        var product = await _company.CreateProductAsync();
        var posted = await CreateCountAsync(warehouse, new { productId = product, countedQuantity = "0" });
        Assert.Equal(HttpStatusCode.OK, (await _company.PostJsonAsync($"/api/inventory/counts/{posted}/post", new { })).StatusCode);
        var draft = await CreateCountAsync(warehouse);

        var rows = (await GetAsync("/api/inventory/counts")).EnumerateArray().ToDictionary(Id);

        Assert.Equal($"IV/{Year}/0001", rows[posted].GetProperty("number").GetString());
        Assert.Equal(Today, rows[posted].GetProperty("documentDate").GetString());
        Assert.Equal(JsonValueKind.Null, rows[draft].GetProperty("number").ValueKind);
        Assert.Equal(JsonValueKind.Null, rows[draft].GetProperty("documentDate").ValueKind);
    }

    /// <summary>
    /// The period goes by the date the journal shows: the document date of a posted count, otherwise the company's day the count
    /// was started (GH #862). The download uses the same rows.
    /// </summary>
    [Fact]
    public async Task The_counts_period_goes_by_the_document_date_and_else_by_the_start_day()
    {
        var warehouse = await _company.CreateWarehouseAsync();
        var product = await _company.CreateProductAsync();
        var posted = await CreateCountAsync(warehouse, new { productId = product, countedQuantity = "0" });
        Assert.Equal(HttpStatusCode.OK, (await _company.PostJsonAsync($"/api/inventory/counts/{posted}/post", new { })).StatusCode);
        var draft = await CreateCountAsync(warehouse);
        var undated = await CreateCountAsync(warehouse);

        // All three were started in March; the undated one was posted before counts had a date, after midnight in Warsaw.
        await using (var owner = await OwnerAsync())
        {
            foreach (var (count, change) in new[]
            {
                (posted, "created_at = TIMESTAMPTZ '2026-03-01 09:00:00+00'"),
                (draft, "created_at = TIMESTAMPTZ '2026-03-01 10:00:00+00'"),
                (undated, "created_at = TIMESTAMPTZ '2026-03-01 23:30:00+00', posted_at = TIMESTAMPTZ '2026-03-05 10:00:00+00', status = 'posted'"),
            })
            {
                await TestDatabase.ExecuteAsync(owner, $"UPDATE inventory.stock_counts SET {change} WHERE id = '{count}'", Ct);
            }
        }

        var names = new Dictionary<Guid, string> { [posted] = "posted", [draft] = "draft", [undated] = "undated" };
        var date = (await GetAsync("/api/inventory/counts")).EnumerateArray().Single(row => Id(row) == posted).GetProperty("documentDate").GetString();

        var listed = new List<string>();
        var downloaded = new List<string>();
        var periods = new[]
        {
            $"from={date}&to={date}", "from=2026-03-01&to=2026-03-01", "from=2026-03-02&to=2026-03-02", "from=2026-03-02", "to=2026-03-31",
        };
        foreach (var period in periods)
        {
            listed.Add(string.Join(' ', (await GetAsync($"/api/inventory/counts?{period}")).EnumerateArray().Select(row => names[Id(row)])));
            var csv = await _company.Client.GetStringAsync($"/api/inventory/counts/export?format=csv&{period}", Ct);
            downloaded.Add(string.Join(' ', names.Where(name => csv.Contains(name.Key.ToString(), StringComparison.Ordinal)).Select(name => name.Value)));
        }

        Assert.Equal(["posted", "draft", "undated", "undated posted", "undated draft"], listed);
        Assert.Equal(["posted", "draft", "undated", "posted undated", "draft undated"], downloaded);
    }

    private static object Received(Guid product, string quantity, string unitCost) => new { productId = product, quantity, unitCost };

    private static object Moved(Guid product, string quantity) => new { productId = product, quantity };

    private static Guid Id(JsonElement element) => element.GetProperty("id").GetGuid();

    private static List<(int LineNo, Guid Product, decimal Quantity, decimal UnitCost, decimal TotalCost)> Lines(JsonElement document) =>
        [.. document.GetProperty("lines").EnumerateArray().Select(line => (
            line.GetProperty("lineNo").GetInt32(),
            line.GetProperty("productId").GetGuid(),
            StockPostingTests.Amount(line.GetProperty("quantity")),
            StockPostingTests.Amount(line.GetProperty("unitCost")),
            StockPostingTests.Amount(line.GetProperty("totalCost").GetProperty("amount"))))];

    private static async Task<string?> CodeAsync(HttpResponseMessage response) =>
        (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("code").GetString();

    private async Task<JsonElement> GetAsync(string path)
    {
        using var response = await _company.Client.GetAsync(path, Ct);
        var body = await response.Content.ReadAsStringAsync(Ct);
        Assert.True(response.StatusCode == HttpStatusCode.OK, $"{(int)response.StatusCode} {body}");
        return JsonDocument.Parse(body).RootElement.Clone();
    }

    private async Task<List<Guid>> IdsAsync(string path) =>
        [.. (await GetAsync(path)).GetProperty("items").EnumerateArray().Select(Id)];

    /// <summary>Posts a receipt, an issue or a transfer and returns the document's id.</summary>
    private async Task<Guid> PostAsync(string route, object body)
    {
        using var response = await _company.PostJsonAsync($"/api/inventory/{route}", body);
        var answer = await response.Content.ReadAsStringAsync(Ct);
        Assert.True(response.StatusCode == HttpStatusCode.Created, $"{(int)response.StatusCode} {answer}");
        return JsonDocument.Parse(answer).RootElement.GetProperty("documentId").GetGuid();
    }

    private async Task<Guid> CreateCountAsync(Guid warehouse, params object[] lines)
    {
        using var response = await _company.PostJsonAsync("/api/inventory/counts", new { warehouseId = warehouse, lines });
        var answer = await response.Content.ReadAsStringAsync(Ct);
        Assert.True(response.StatusCode == HttpStatusCode.Created, $"{(int)response.StatusCode} {answer}");
        return JsonDocument.Parse(answer).RootElement.GetProperty("id").GetGuid();
    }

    /// <summary>A posted header with a date of its own and no number, as the migration left the old ones; it has no movements.</summary>
    private async Task<Guid> InsertAsync(Guid warehouse, string date, string kind = "receipt", Guid? target = null)
    {
        // One millisecond apart: ids made within one millisecond have no order.
        var id = Guid.CreateVersion7(new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero).AddMilliseconds(_inserted++));
        await using var owner = await OwnerAsync();
        await TestDatabase.ExecuteAsync(
            owner,
            $"""
            INSERT INTO inventory.stock_documents (id, tenant_id, kind, status, number, document_date, warehouse_id, target_warehouse_id, deletion_marked, created_at, posted_at)
            VALUES ('{id}', '{_company.Tenant.Value}', '{kind}', 'posted', NULL, DATE '{date}', '{warehouse}', {(target is { } other ? $"'{other}'" : "NULL")}, false, now(), now())
            """,
            Ct);
        return id;
    }

    private Task<Npgsql.NpgsqlConnection> OwnerAsync() => TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
}
