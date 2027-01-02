using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ErpCore.IntegrationTests.Auth;
using ErpCore.IntegrationTests.Sales;

namespace ErpCore.IntegrationTests.Inventory;

/// <summary>
/// Opening stock shop by shop, after other shops and warehouses have started working: a file says what there was at the start of its date,
/// and only what the book is missing is booked.
/// </summary>
public sealed partial class OpeningStockTests
{
    [Fact]
    public async Task A_load_adds_what_the_file_has_more_than_what_arrived_before_its_date()
    {
        var store = await _company.CreateWarehouseAsync("STORE");
        var shop = await _company.CreateWarehouseAsync("SHOP");
        var product = await ProductAsync(_company, "P-1");
        await _company.ReceiveAsync(store, product, 9m, 1m, _company.Today);
        await RequireReceiptAsync();
        var sent = await SendAsync(store, shop, product, "4");
        await TransferReceivedAsync(sent, "4");
        var day = await NextDayAsync();
        const string File = Header + "SHOP,P-1,10,10\n";

        var preview = await LoadedAsync(await SendFileAsync("import", System.Text.Encoding.UTF8.GetBytes(File), "text/csv", asOf: day));

        Assert.Equal(["new"], Texts(preview, "rows", "outcome"));
        Assert.Equal([4m], Figures(preview, "book"));
        Assert.Equal([6m], Figures(preview, "toAdd"));
        var warehouse = Assert.Single(preview.GetProperty("warehouses").EnumerateArray());
        Assert.Equal(
            (10m, 4m, 6m, 0m),
            (Number(warehouse, "fileQuantity"), Number(warehouse, "bookQuantity"), Number(warehouse, "addQuantity"), Number(warehouse, "movedSinceQuantity")));

        HttpResponseMessage response = null!;
        await _company.TrackedAsync(async () => response = await LoadOnAsync(File, day));

        Assert.Equal("60.00", (await LoadedAsync(response)).GetProperty("totalCost").GetString());
        Assert.Equal(10m, await _company.StockAsync(shop, product));
        Assert.Contains("000|0.00|60.00", await JournalAsync(_company));
    }

    [Fact]
    public async Task The_same_file_with_a_later_date_names_the_opening_it_adds_on_top_of()
    {
        var shop = await _company.CreateWarehouseAsync("SHOP");
        var product = await ProductAsync(_company, "P-1");
        await ProductAsync(_company, "P-2");
        var day = _today;
        const string File = Header + "SHOP,P-1,10,10\n";
        var first = (await LoadedAsync(await LoadOnAsync(File, day))).GetProperty("documents")[0];
        await NextDayAsync();
        await IssueAsync(shop, product, "3");
        var later = await NextDayAsync();

        var preview = await LoadedAsync(await SendFileAsync(
            "import", System.Text.Encoding.UTF8.GetBytes(File + "SHOP,P-2,1,1\n"), "text/csv", asOf: later));

        var rows = preview.GetProperty("rows");
        Assert.Equal(["new", "new"], Texts(preview, "rows", "outcome"));
        Assert.Equal([3m, 1m], Figures(preview, "toAdd"));
        var prior = rows[0].GetProperty("priorOpening");
        Assert.Equal(
            (Iso(day), first.GetProperty("id").GetGuid(), first.GetProperty("number").GetString()),
            (prior.GetProperty("date").GetString(), prior.GetProperty("documentId").GetGuid(), prior.GetProperty("documentNumber").GetString()));
        Assert.False(rows[1].TryGetProperty("priorOpening", out _));
    }

    [Fact]
    public async Task The_next_file_of_a_warehouse_does_not_ask_to_count_what_an_earlier_one_loaded()
    {
        var shop = await _company.CreateWarehouseAsync("SHOP");
        var first = await ProductAsync(_company, "A-FIRST");
        var received = await ProductAsync(_company, "B-RECEIVED");
        var mixed = await ProductAsync(_company, "C-MIXED");
        var earlier = await ProductAsync(_company, "D-EARLIER");
        await ProductAsync(_company, "E-NEXT");
        var day = _today;
        Assert.True((await ReceiveDatedAsync(shop, received, "1", "1", day.AddDays(-1))).IsSuccessStatusCode);
        Assert.True((await ReceiveDatedAsync(shop, mixed, "2", "1", day.AddDays(-1))).IsSuccessStatusCode);
        await OpenedAsync(shop, day.AddDays(-1), Line(earlier, "3", "1"));
        await LoadedAsync(await LoadOnAsync(Header + "SHOP,A-FIRST,5,1\nSHOP,C-MIXED,6,1\n", day));
        await IssueAsync(shop, first, "1");
        const string Next = Header + "SHOP,E-NEXT,4,1\n";

        // Only what the first file brought whole is left out, before the next file is loaded and when it is chosen again.
        Assert.Equal(["B-RECEIVED", "C-MIXED", "D-EARLIER"], await LeftOutAsync(day));
        await LoadedAsync(await LoadOnAsync(Next, day));
        Assert.Equal(["B-RECEIVED", "C-MIXED", "D-EARLIER"], await LeftOutAsync(day));

        // A file of another day says what there was on that day, so all of it is still to be counted.
        Assert.Equal(["A-FIRST", "B-RECEIVED", "C-MIXED", "D-EARLIER"], await LeftOutAsync(await NextDayAsync()));

        async Task<IEnumerable<string?>> LeftOutAsync(DateOnly asOf)
        {
            var preview = await LoadedAsync(await SendFileAsync("import", System.Text.Encoding.UTF8.GetBytes(Next), "text/csv", asOf: asOf));
            Assert.Equal(preview.GetProperty("notInFile").GetArrayLength(), preview.GetProperty("notInFileCount").GetInt32());
            return Texts(preview, "notInFile", "productCode");
        }
    }

    [Fact]
    public async Task What_moved_on_the_date_or_later_stays_on_top_of_what_the_file_adds()
    {
        var shop = await _company.CreateWarehouseAsync("SHOP");
        var product = await ProductAsync(_company, "P-1");
        var day = _today.AddDays(-3);
        await _company.ReceiveAsync(shop, product, 3m, 8m, _company.Today);
        Assert.True((await ReceiveDatedAsync(shop, product, "1", "8", day)).IsSuccessStatusCode);
        await IssueAsync(shop, product, "2");
        const string File = Header + "SHOP,P-1,10,10\n";

        var load = await LoadedAsync(await LoadOnAsync(File, day));

        Assert.Equal("total 1, new 1, existing 0, empty 0, invalid 0, rounded 0, notBooked 0", Counts(load));
        Assert.Equal(12m, await _company.StockAsync(shop, product));

        // The document is dated the file's day; its movement is not put before what has already moved.
        var document = load.GetProperty("documents")[0].GetProperty("id").GetGuid();
        await using var owner = await OwnerAsync();
        Assert.Equal(
            [$"{Iso(day)}|{Iso(_today)}"],
            await TestDatabase.StringsAsync(
                owner,
                $"""
                SELECT d.document_date::text || '|' || m.movement_date::text FROM inventory.stock_documents d
                  JOIN inventory.stock_movements m ON m.document_id = d.id WHERE d.id = '{document}'
                """,
                Ct));

        // Loaded again, and checked for the day after, the file finds its pieces in the book.
        foreach (var asOf in new[] { day, day.AddDays(1) })
        {
            var again = await LoadedAsync(await LoadOnAsync(File, asOf));
            Assert.Equal(asOf == day ? 1 : 0, again.GetProperty("counts").GetProperty("existing").GetInt32());
            Assert.Empty(again.GetProperty("documents").EnumerateArray());
        }
    }

    [Fact]
    public async Task Each_row_that_is_not_booked_is_listed_beside_the_rows_that_load()
    {
        var shop = await _company.CreateWarehouseAsync("SHOP");
        var more = await ProductAsync(_company, "A-MORE");
        var below = await ProductAsync(_company, "B-BELOW");
        var counted = await ProductAsync(_company, "C-COUNTED");
        var later = await ProductAsync(_company, "D-LATER");
        var free = await ProductAsync(_company, "E-FREE");
        var loads = await ProductAsync(_company, "F-LOADS");
        var unnamed = await ProductAsync(_company, "G-UNNAMED");
        var day = _today.AddDays(-1);
        foreach (var (product, quantity, cost) in new[] { (more, "5", "1"), (counted, "3", "1"), (free, "2", "0"), (unnamed, "1", "1") })
        {
            Assert.True((await ReceiveDatedAsync(shop, product, quantity, cost, day.AddDays(-1))).IsSuccessStatusCode);
        }

        Assert.Equal(HttpStatusCode.OK, (await _company.PutJsonAsync("/api/inventory/settings", new { allowNegativeStock = true })).StatusCode);
        await IssueAsync(shop, below, "1");

        // The count finds what the book says and posts no movement.
        await CountAsync(shop, counted, "3");
        await OpenedAsync(shop, _today, Line(later, "2", "1"));
        const string File = Header
            + "SHOP,A-MORE,3,1\nSHOP,B-BELOW,2,1\nSHOP,C-COUNTED,5,1\nSHOP,D-LATER,5,1\nSHOP,E-FREE,5,1\nSHOP,F-LOADS,4,1\n";
        var file = System.Text.Encoding.UTF8.GetBytes(File);

        var preview = await LoadedAsync(await SendFileAsync("import", file, "text/csv", asOf: day));

        Assert.Equal(["more", "below_zero", "counted", "later_opening", "no_cost", "new"], Texts(preview, "rows", "outcome"));
        Assert.Equal(1, preview.GetProperty("notInFileCount").GetInt32());
        var left = Assert.Single(preview.GetProperty("notInFile").EnumerateArray());
        Assert.Equal(("SHOP", "G-UNNAMED", 1m), (left.GetProperty("warehouseCode").GetString(), left.GetProperty("productCode").GetString(), Number(left, "quantity")));

        var load = await LoadedAsync(await LoadOnAsync(File, day));

        Assert.Equal("total 6, new 1, existing 0, empty 0, invalid 0, rounded 0, notBooked 5", Counts(load));
        Assert.Equal(1, Assert.Single(load.GetProperty("documents").EnumerateArray()).GetProperty("lineCount").GetInt32());
        var held = new List<decimal>();
        foreach (var product in new[] { more, below, counted, later, free, loads })
        {
            held.Add(await _company.StockAsync(shop, product));
        }

        Assert.Equal([5m, -1m, 3m, 2m, 2m, 4m], held);
    }

    [Fact]
    public async Task Goods_sent_here_before_the_date_and_not_taken_in_before_it_keep_their_rows_out()
    {
        var store = await _company.CreateWarehouseAsync("STORE");
        var shop = await _company.CreateWarehouseAsync("SHOP");
        var waiting = await ProductAsync(_company, "A-WAITING");
        var part = await ProductAsync(_company, "B-PART");
        var onTheDay = await ProductAsync(_company, "C-ON-THE-DAY");
        var countedBefore = await ProductAsync(_company, "D-COUNTED-BEFORE");
        foreach (var product in new[] { waiting, part, onTheDay })
        {
            await _company.ReceiveAsync(store, product, 10m, 1m, _company.Today);
        }

        await _company.ReceiveAsync(shop, countedBefore, 1m, 1m, _company.Today);
        await CountAsync(shop, countedBefore, "1");
        await RequireReceiptAsync();
        await SendAsync(store, shop, waiting, "4");
        var partly = await SendAsync(store, shop, part, "4");
        await TransferReceivedAsync(partly, "1");
        var day = await NextDayAsync();
        var today = await SendAsync(store, shop, onTheDay, "2");
        const string File = Header + "SHOP,A-WAITING,5,1\nSHOP,B-PART,5,1\nSHOP,C-ON-THE-DAY,5,1\nSHOP,D-COUNTED-BEFORE,5,1\n";

        var load = await LoadedAsync(await LoadOnAsync(File, day));

        Assert.Equal("total 4, new 2, existing 0, empty 0, invalid 0, rounded 0, notBooked 2", Counts(load));
        var preview = await LoadedAsync(await SendFileAsync("import", System.Text.Encoding.UTF8.GetBytes(File), "text/csv", asOf: day));
        Assert.Equal(["not_received", "not_received", "existing", "existing"], Texts(preview, "rows", "outcome"));

        // Taken in today, the pieces still did not arrive before the date.
        await TransferReceivedAsync(partly, "3");
        await TransferReceivedAsync(today, "2");
        var after = await LoadedAsync(await SendFileAsync("import", System.Text.Encoding.UTF8.GetBytes(File), "text/csv", asOf: day));
        Assert.Equal(["not_received", "not_received", "existing", "existing"], Texts(after, "rows", "outcome"));
    }

    /// <summary>
    /// Auditor R0825-1 S2, ruled by the Advisor on 25 Dec 08:50: one rule for both ways in. A typed opening refuses a line whose product
    /// has a piece sent to this warehouse before the date and not taken in before it, as the file does. RED on main 792063db0: the typed
    /// opening is taken (201) and, after "Receive", the shop holds 14 of a product it has 10 of.
    /// </summary>
    [Fact]
    public async Task A_typed_opening_refuses_a_product_sent_here_before_the_date_and_not_taken_in_before_it()
    {
        var store = await _company.CreateWarehouseAsync("STORE");
        var shop = await _company.CreateWarehouseAsync("SHOP");
        var waiting = await ProductAsync(_company, "A-WAITING");
        var alsoWaiting = await ProductAsync(_company, "B-WAITING");
        var onTheDay = await ProductAsync(_company, "C-ON-THE-DAY");
        foreach (var product in new[] { waiting, alsoWaiting, onTheDay })
        {
            await _company.ReceiveAsync(store, product, 10m, 1m, _company.Today);
        }

        await RequireReceiptAsync();
        var sent = await SendAsync(store, shop, waiting, "4");
        var alsoSent = await SendAsync(store, shop, alsoWaiting, "4");
        var day = await NextDayAsync();
        await SendAsync(store, shop, onTheDay, "2");

        // The file's answer to the same row.
        var file = await LoadedAsync(await SendFileAsync(
            "import", System.Text.Encoding.UTF8.GetBytes(Header + "SHOP,A-WAITING,10,10\n"), "text/csv", asOf: day));
        Assert.Equal(["not_received"], Texts(file, "rows", "outcome"));

        // The screen reads the code and the line pointers: every waiting line is named, the one between them is not.
        var typed = await OpenAsync(
            _company, shop, day, Line(waiting, "10", "10.00"), Line(onTheDay, "5", "1.00"), Line(alsoWaiting, "10", "10.00"));
        Assert.Equal(HttpStatusCode.Conflict, typed.StatusCode);
        var refusal = await typed.Content.ReadFromJsonAsync<JsonElement>(Ct);
        Assert.Equal("inventory.opening_stock_not_received", refusal.GetProperty("code").GetString());
        Assert.Equal(
            ["/lines/0/productId", "/lines/2/productId"],
            refusal.GetProperty("errors").EnumerateObject().Select(error => error.Name).Order(StringComparer.Ordinal));
        var first = (await ReadAsync(_company, $"/api/inventory/documents/{sent}")).GetProperty("number").GetString();
        var second = (await ReadAsync(_company, $"/api/inventory/documents/{alsoSent}")).GetProperty("number").GetString();
        Assert.Equal(
            [$"transfer {first}", $"transfer {second}"],
            refusal.GetProperty("products").EnumerateArray().Select(product => Assert.Single(Named(product))));

        await TransferReceivedAsync(sent, "4");
        await TransferReceivedAsync(alsoSent, "4");
        Assert.Equal(4m, await _company.StockAsync(shop, waiting));
        Assert.Equal(4m, await _company.StockAsync(shop, alsoWaiting));

        // Sent on the date itself is not "before" it: the file books that row, and so does the typed opening.
        await PostedAsync(await OpenAsync(_company, shop, day, Line(onTheDay, "5", "1.00")));
    }

    [Fact]
    public async Task A_receipt_dated_before_a_products_latest_opening_there_is_refused()
    {
        var shop = await _company.CreateWarehouseAsync("SHOP");
        var other = await _company.CreateWarehouseAsync("OTHER");
        var product = await ProductAsync(_company, "P-1");
        var unopened = await ProductAsync(_company, "P-2");
        var first = _today.AddDays(-4);
        var second = _today.AddDays(-2);
        await LoadedAsync(await LoadOnAsync(Header + "SHOP,P-1,5,1\n", first));
        Tick();
        var later = await LoadedAsync(await LoadOnAsync(Header + "SHOP,P-1,7,1\n", second));

        // Between the two openings and before both: the later opening covers it.
        foreach (var date in new[] { first.AddDays(-1), first, second.AddDays(-1) })
        {
            var refused = await ReceiveDatedAsync(shop, product, "1", "1", date);

            Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
            var body = await refused.Content.ReadFromJsonAsync<JsonElement>(Ct);
            Assert.Equal(
                ("inventory.opened_since", "P-1", Iso(second)),
                (body.GetProperty("code").GetString(), body.GetProperty("productCode").GetString(), body.GetProperty("openedOn").GetString()));
        }

        Assert.True((await ReceiveDatedAsync(other, product, "1", "1", first.AddDays(-1))).IsSuccessStatusCode);
        Assert.True((await ReceiveDatedAsync(shop, unopened, "1", "1", first.AddDays(-1))).IsSuccessStatusCode);

        // A cancelled opening covers nothing.
        await CancelledAsync(await CancelAsync(later.GetProperty("documents")[0].GetProperty("id").GetGuid()));
        Assert.True((await ReceiveDatedAsync(shop, product, "1", "1", first)).IsSuccessStatusCode);
        Assert.True((await ReceiveDatedAsync(shop, product, "1", "1", second)).IsSuccessStatusCode);
    }

    [Fact]
    public async Task A_cancel_stands_after_earlier_movements_and_keeps_the_last_cost_paid_before()
    {
        var shop = await _company.CreateWarehouseAsync("SHOP");
        var product = await ProductAsync(_company, "P-1");
        var matched = await ProductAsync(_company, "P-2");
        Assert.True((await ReceiveDatedAsync(shop, product, "2", "3", _today.AddDays(-2))).IsSuccessStatusCode);
        Tick();
        var first = await DocumentOfAsync(Header + "SHOP,P-1,5,10\n");
        Tick();
        var second = await DocumentOfAsync(Header + "SHOP,P-1,6,12\n");

        // A later opening of the product stands in the way of an earlier one.
        Assert.Equal("inventory.opening_cancel_moved", await SalesHarness.CodeOf(await CancelAsync(first)));
        Tick();
        await CancelledAsync(await CancelAsync(second));
        Assert.Equal("5.0000|36.00|10.0000", await BalanceAsync(shop, product));
        await CancelledAsync(await CancelAsync(first));
        Assert.Equal("2.0000|6.00|3.0000", await BalanceAsync(shop, product));

        // A movement recorded after the document does, and so does a count that found nothing to change.
        Tick();
        var third = await DocumentOfAsync(Header + "SHOP,P-1,5,10\n");
        var counted = await DocumentOfAsync(Header + "SHOP,P-2,4,10\n");
        Tick();
        await _company.ReceiveAsync(shop, product, 1m, 1m, _company.Today);
        await CountAsync(shop, matched, "4");
        foreach (var document in new[] { third, counted })
        {
            Assert.Equal("inventory.opening_cancel_moved", await SalesHarness.CodeOf(await CancelAsync(document)));
        }
    }

    private void Tick() => _harness.Clock.Advance(TimeSpan.FromSeconds(1));

    /// <summary>Moves the shared clock on by a day and signs in again; the day it gives is the company's today.</summary>
    private async Task<DateOnly> NextDayAsync()
    {
        _harness.Clock.Advance(TimeSpan.FromDays(1));
        await _company.SignInAgainAsync();
        _today = await TodayAsync(_company);
        return _today;
    }

    private Task<HttpResponseMessage> LoadOnAsync(string csv, DateOnly asOf) =>
        SendFileAsync("import/apply", System.Text.Encoding.UTF8.GetBytes(csv), "text/csv", asOf: asOf);

    private async Task<Guid> DocumentOfAsync(string csv) =>
        (await LoadedAsync(await ApplyFileAsync(csv))).GetProperty("documents")[0].GetProperty("id").GetGuid();

    private Task<HttpResponseMessage> ReceiveDatedAsync(Guid warehouse, Guid product, string quantity, string unitCost, DateOnly date) =>
        _company.PostJsonAsync(
            "/api/inventory/receipts",
            new { warehouseId = warehouse, documentDate = Iso(date), lines = new[] { new { productId = product, quantity, unitCost } } });

    private async Task IssueAsync(Guid warehouse, Guid product, string quantity) =>
        await PostedAsync(await _company.PostJsonAsync(
            "/api/inventory/issues", new { warehouseId = warehouse, lines = new[] { new { productId = product, quantity } } }));

    [Fact]
    public async Task A_count_on_the_files_own_date_keeps_the_row_out_though_it_matched()
    {
        var shop = await _company.CreateWarehouseAsync("SHOP");
        var product = await ProductAsync(_company, "P-1");
        Assert.True((await ReceiveDatedAsync(shop, product, "2", "1", _today.AddDays(-1))).IsSuccessStatusCode);
        await CountAsync(shop, product, "2");

        const string File = Header + "SHOP,P-1,5,1\n";
        var preview = await LoadedAsync(await CheckFileAsync(File));
        var load = await LoadedAsync(await ApplyFileAsync(File));

        Assert.Equal(["counted"], Texts(preview, "rows", "outcome"));
        Assert.Equal("total 1, new 0, existing 0, empty 0, invalid 0, rounded 0, notBooked 1", Counts(load));
        Assert.Equal(2m, await _company.StockAsync(shop, product));
    }

    /// <summary>The receipt asked for the locks before the load committed, and its movement is still newer than the opening.</summary>
    [Fact]
    public async Task A_transfer_receipt_that_waits_behind_a_load_is_recorded_after_it()
    {
        var shop = await _company.CreateWarehouseAsync("SHOP");
        var store = await _company.CreateWarehouseAsync("STORE");
        var product = await ProductAsync(_company, "P-1");
        await _company.ReceiveAsync(store, product, 9m, 1m, _company.Today);

        // Leaves the shop a balance row to hold.
        await CancelledAsync(await CancelAsync(await OpenedAsync(shop, _today, Line(product, "1", "1"))));
        await RequireReceiptAsync();
        var sent = await SendAsync(store, shop, product, "1");

        await using var app = await TestDatabase.OpenAppConnectionAsync(postgres.AppConnectionString, _company.Tenant, Ct);
        await using var holder = await app.BeginTransactionAsync(Ct);
        await LockBalanceAsync(app, shop, product);
        var load = ApplyFileAsync(Header + "SHOP,P-1,5,10\n");
        await WaitForBlockedAsync(app.ProcessID, 1);
        var receipt = ReceiveTransferAsync(sent, "1");
        await WaitForBlockedAsync(app.ProcessID, 2);
        Tick();
        await holder.CommitAsync(Ct);

        var opening = (await LoadedAsync(await load)).GetProperty("documents")[0].GetProperty("id").GetGuid();
        Assert.True((await receipt).IsSuccessStatusCode, await (await receipt).Content.ReadAsStringAsync(Ct));
        Assert.Equal("inventory.opening_cancel_moved", await SalesHarness.CodeOf(await CancelAsync(opening)));
    }

    private async Task CountAsync(Guid warehouse, Guid product, string counted)
    {
        var created = await _company.PostJsonAsync(
            "/api/inventory/counts",
            new { warehouseId = warehouse, lines = new[] { new { productId = product, countedQuantity = counted } } });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var id = (await created.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();
        var posted = await _company.PostJsonAsync($"/api/inventory/counts/{id}/post", new { });
        Assert.True(posted.IsSuccessStatusCode, await posted.Content.ReadAsStringAsync(Ct));
    }

    /// <summary>From here a transfer is on the way until the receiving side records what arrived.</summary>
    private async Task RequireReceiptAsync()
    {
        Assert.Equal(HttpStatusCode.OK, (await _company.PutJsonAsync("/api/inventory/settings", new { allowNegativeStock = false })).StatusCode);
        await using var owner = await OwnerAsync();
        await TestDatabase.ExecuteAsync(
            owner,
            $"UPDATE inventory.settings SET require_transfer_receipt = true WHERE tenant_id = '{_company.Tenant.Value}'",
            Ct);
    }

    private async Task<Guid> SendAsync(Guid from, Guid to, Guid product, string quantity) =>
        (await PostedAsync(await _company.PostJsonAsync(
            "/api/inventory/transfers",
            new { warehouseId = from, targetWarehouseId = to, lines = new[] { new { productId = product, quantity } } })))
        .GetProperty("documentId").GetGuid();

    private Task<HttpResponseMessage> ReceiveTransferAsync(Guid document, string good) =>
        BffHarness.PostJsonAsync(
            _company.Client,
            $"/api/inventory/documents/{document}/receipts",
            new { lines = new[] { new { lineNo = 1, good } } },
            new Dictionary<string, string> { ["Idempotency-Key"] = Guid.NewGuid().ToString() });

    private async Task TransferReceivedAsync(Guid document, string good)
    {
        var response = await ReceiveTransferAsync(document, good);
        Assert.True(response.StatusCode == HttpStatusCode.OK, await response.Content.ReadAsStringAsync(Ct));
    }

    /// <summary>Quantity, cost and last unit cost of a product in a warehouse.</summary>
    private async Task<string> BalanceAsync(Guid warehouse, Guid product)
    {
        await using var owner = await OwnerAsync();
        return Assert.Single(await TestDatabase.StringsAsync(
            owner,
            $"""
            SELECT round(quantity, 4) || '|' || total_cost::numeric(18, 2) || '|' || round(last_unit_cost, 4)
              FROM inventory.stock_balances WHERE warehouse_id = '{warehouse}' AND product_id = '{product}'
            """,
            Ct));
    }

    private async Task<Guid> WarehouseIdAsync(string code) => await IdAsync("inventory.warehouses", code);

    private async Task<Guid> ProductIdAsync(string code) => await IdAsync("catalog.products", code);

    private async Task<Guid> IdAsync(string table, string code)
    {
        await using var owner = await OwnerAsync();
        return Guid.Parse(Assert.Single(await TestDatabase.StringsAsync(
            owner, $"SELECT id::text FROM {table} WHERE tenant_id = '{_company.Tenant.Value}' AND code = '{code}'", Ct)));
    }

    private static decimal Number(JsonElement element, string name) =>
        SalesHarness.Amount(element.GetProperty(name));

    private static IEnumerable<decimal> Figures(JsonElement answer, string property) =>
        answer.GetProperty("rows").EnumerateArray().Select(row => Number(row, property));
}
