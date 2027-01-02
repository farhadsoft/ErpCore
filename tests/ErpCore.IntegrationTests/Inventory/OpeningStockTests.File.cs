using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using ClosedXML.Excel;
using ErpCore.IntegrationTests.Auth;
using ErpCore.IntegrationTests.Sales;

namespace ErpCore.IntegrationTests.Inventory;

/// <summary>Opening stock from a file (<c>POST /api/inventory/opening-stock/import</c> checks, <c>…/apply</c> loads all of it or nothing).</summary>
public sealed partial class OpeningStockTests
{
    private const string Header = "warehouse,code,quantity,unitCost\n";

    private const string XlsxType = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";

    [Fact]
    public async Task A_check_writes_nothing_and_the_load_posts_what_it_showed()
    {
        await _company.CreateWarehouseAsync();
        await _company.CreateWarehouseAsync("SHOP");
        await ProductAsync(_company, "P-1");
        await ProductAsync(_company, "P-2");
        await ProductAsync(_company, "P-3");
        const string File = Header + "MAIN,P-1,5,10.00\nMAIN,P-2,\"2,5\",\"4,1\"\nSHOP,P-1,3,9.99\nSHOP,P-3,0,7\n";

        var preview = await LoadedAsync(await CheckFileAsync(File));

        Assert.Equal("total 4, new 3, existing 0, empty 1, invalid 0, rounded 0, notBooked 0", Counts(preview));
        Assert.Equal(["new", "new", "new", "empty"], Texts(preview, "rows", "outcome"));
        Assert.Equal(["MAIN|2|60.25", "SHOP|1|29.97"], preview.GetProperty("warehouses").EnumerateArray().Select(Summary));
        await AssertNothingPostedAsync(_company);
        await using var owner = await OwnerAsync();
        Assert.Equal(0L, await CountAsync(owner, "inventory.stock_balances", _company));

        HttpResponseMessage response = null!;
        await _company.TrackedAsync(async () => response = await ApplyFileAsync(File));
        var load = await LoadedAsync(response);

        Assert.Equal("90.22", load.GetProperty("totalCost").GetString());
        var documents = load.GetProperty("documents").EnumerateArray().ToList();
        Assert.Equal(
            [$"IQ/{_today.Year}/0001|MAIN|2|60.25", $"IQ/{_today.Year}/0002|SHOP|1|29.97"],
            documents.Select(document => $"{document.GetProperty("number").GetString()}|{Summary(document)}"));
        Assert.Equal(
            ["1|5.0000|10.0000|50.00", "2|2.5000|4.1000|10.25"],
            await TestDatabase.StringsAsync(
                owner,
                $"""
                SELECT line_no || '|' || round(quantity, 4) || '|' || round(unit_cost, 4) || '|' || round(total_cost, 2)
                  FROM inventory.stock_movements WHERE document_id = '{documents[0].GetProperty("id").GetGuid()}' ORDER BY line_no
                """,
                Ct));
        Assert.Equal(3L, await CountAsync(owner, "ledger.journal_entries", _company));
        Assert.Equal(["205|90.22|0.00", "000|0.00|90.22"], await JournalAsync(_company));

        // The row without stock left no balance behind.
        Assert.Equal(3L, await CountAsync(owner, "inventory.stock_balances", _company));
    }

    [Theory]
    [InlineData("SHOP,P-2,1,0", "inventory.opening_row_cost")]
    [InlineData("SHOP,NONE,1,1", "inventory.opening_row_product")]
    public async Task A_bad_row_in_the_second_warehouse_leaves_nothing_in_the_first(string bad, string code)
    {
        await _company.CreateWarehouseAsync();
        await _company.CreateWarehouseAsync("SHOP");
        await ProductAsync(_company, "P-1");
        await ProductAsync(_company, "P-2");

        await RowsRefusedAsync(await ApplyFileAsync($"{Header}MAIN,P-1,5,10\n{bad}\n"), $"3|{code}");

        await AssertNothingPostedAsync(_company);
        await using var owner = await OwnerAsync();
        Assert.Equal(0L, await CountAsync(owner, "inventory.stock_balances", _company));

        // Put right, the file loads, and the refused attempt has used no number.
        var load = await LoadedAsync(await ApplyFileAsync($"{Header}MAIN,P-1,5,10\nSHOP,P-2,1,1\n"));
        Assert.Equal([$"IQ/{_today.Year}/0001", $"IQ/{_today.Year}/0002"], Texts(load, "documents", "number"));
    }

    [Fact]
    public async Task The_same_file_again_adds_nothing_and_a_changed_one_adds_only_the_difference()
    {
        await _company.CreateWarehouseAsync();
        await ProductAsync(_company, "P-1");

        // More decimals than are stored: compared as they were stored, or the second load would call them different.
        const string File = Header + "MAIN,P-1,1.234567,2.000051\n";
        var first = await LoadedAsync(await ApplyFileAsync(File));
        Assert.Equal("total 1, new 1, existing 0, empty 0, invalid 0, rounded 1, notBooked 0", Counts(first));
        var document = first.GetProperty("documents")[0].GetProperty("id").GetGuid();
        var before = await StockSnapshotAsync();

        var again = await LoadedAsync(await ApplyFileAsync(File));

        Assert.Equal("total 1, new 0, existing 1, empty 0, invalid 0, rounded 1, notBooked 0", Counts(again));
        Assert.Empty(again.GetProperty("documents").EnumerateArray());
        var row = (await LoadedAsync(await CheckFileAsync(File))).GetProperty("rows")[0];
        Assert.Equal(document, row.GetProperty("documentId").GetGuid());
        Assert.False(row.TryGetProperty("costDiffers", out _));

        // Another cost changes nothing and is said; fewer pieces than the book holds are for a count.
        var otherCost = (await LoadedAsync(await CheckFileAsync($"{Header}MAIN,P-1,1.2346,3\n"))).GetProperty("rows")[0];
        Assert.Equal(("existing", true), (otherCost.GetProperty("outcome").GetString(), otherCost.GetProperty("costDiffers").GetBoolean()));
        var fewer = await LoadedAsync(await ApplyFileAsync($"{Header}MAIN,P-1,0,0\n"));
        Assert.Equal("total 1, new 0, existing 0, empty 0, invalid 0, rounded 0, notBooked 1", Counts(fewer));
        Assert.Equal(before, await StockSnapshotAsync());

        Tick();
        var more = await LoadedAsync(await ApplyFileAsync($"{Header}MAIN,P-1,2,2.0001\n"));
        Assert.Equal("total 1, new 1, existing 0, empty 0, invalid 0, rounded 0, notBooked 0", Counts(more));
        Assert.Equal(2m, await _company.StockAsync(await WarehouseIdAsync("MAIN"), await ProductIdAsync("P-1")));

        // The later document goes first; then both are gone and the file loads whole again.
        await CancelledAsync(await CancelAsync(more.GetProperty("documents")[0].GetProperty("id").GetGuid()));
        await CancelledAsync(await CancelAsync(document));
        var reloaded = await LoadedAsync(await ApplyFileAsync(File));
        Assert.Equal("total 1, new 1, existing 0, empty 0, invalid 0, rounded 1, notBooked 0", Counts(reloaded));
    }

    /// <summary>A wrong row is compared with the book too: pieces that are there already need no cost.</summary>
    [Fact]
    public async Task A_wrong_row_is_not_told_to_have_a_cost_for_pieces_the_book_holds()
    {
        await _company.CreateWarehouseAsync();
        await ProductAsync(_company, "P-1");
        await LoadedAsync(await ApplyFileAsync(Header + "MAIN,P-1,5,10\n"));

        var row = (await LoadedAsync(await CheckFileAsync(Header + "MAIN,P-1,5,\nMAIN,P-1,5,10\n"))).GetProperty("rows")[0];

        Assert.Equal(["metadata.import_duplicate_row"], Texts(row, "errors", "code"));
    }

    /// <summary>What happened on the file's date or later is not in the book it is compared with.</summary>
    [Fact]
    public async Task A_file_loaded_again_after_sales_is_compared_with_the_start_of_its_day()
    {
        var warehouse = await _company.CreateWarehouseAsync();
        var sold = await ProductAsync(_company, "P-1");
        await ProductAsync(_company, "P-2");
        const string File = Header + "MAIN,P-1,5,10\nMAIN,P-2,5,10\n";
        await LoadedAsync(await ApplyFileAsync(File));
        await PostedAsync(await _company.PostJsonAsync(
            "/api/inventory/issues", new { warehouseId = warehouse, lines = new[] { new { productId = sold, quantity = "1" } } }));

        var again = await LoadedAsync(await CheckFileAsync(File));

        Assert.Equal(["existing", "existing"], Texts(again, "rows", "outcome"));
        Assert.Equal([-1m, 0m], Figures(again, "movedSince"));
        var changed = await LoadedAsync(await ApplyFileAsync(Header + "MAIN,P-1,4,10\nMAIN,P-2,6,10\n"));
        Assert.Equal("total 2, new 1, existing 0, empty 0, invalid 0, rounded 0, notBooked 1", Counts(changed));
        Assert.Equal(4m, await _company.StockAsync(warehouse, sold));
    }

    [Fact]
    public async Task Of_two_loads_at_once_one_is_refused()
    {
        var warehouse = await _company.CreateWarehouseAsync();
        var product = await ProductAsync(_company, "P-1");
        await CancelledAsync(await CancelAsync(await OpenedAsync(warehouse, _today, Line(product, "1", "1"))));
        const string File = Header + "MAIN,P-1,5,10\n";

        await using var app = await TestDatabase.OpenAppConnectionAsync(postgres.AppConnectionString, _company.Tenant, Ct);
        await using var holder = await app.BeginTransactionAsync(Ct);
        await LockBalanceAsync(app, warehouse, product);
        var first = ApplyFileAsync(File);
        await WaitForBlockedAsync(app.ProcessID, 1);

        var second = await ApplyFileAsync(File).WaitAsync(TimeSpan.FromSeconds(20), Ct);
        Assert.Equal(HttpStatusCode.Conflict, second.StatusCode);
        Assert.Equal("metadata.import_running", await SalesHarness.CodeOf(second));

        await holder.CommitAsync(Ct);
        Assert.Equal("total 1, new 1, existing 0, empty 0, invalid 0, rounded 0, notBooked 0", Counts(await LoadedAsync(await first)));

        // The lock went with the load.
        await LoadedAsync(await ApplyFileAsync(File));
    }

    /// <summary>
    /// The other posting is first in the queue for a balance of the second warehouse, the load behind it. A load that took its number, or
    /// decided about its rows, before the locks would deadlock with the opening or act on stock that has changed.
    /// </summary>
    [Theory]
    [InlineData("opening")]
    [InlineData("transfer")]
    [InlineData("receipt")]
    [InlineData("transfer receipt")]
    [InlineData("cancel")]
    public async Task A_load_waits_for_a_posting_in_flight_and_then_sees_it(string other)
    {
        await _company.CreateWarehouseAsync("AMAIN");
        var shop = await _company.CreateWarehouseAsync("SHOP");
        var store = await _company.CreateWarehouseAsync("STORE");
        await ProductAsync(_company, "P-1");
        var product = await ProductAsync(_company, "P-2");
        await _company.ReceiveAsync(store, product, 9m, 1m, _company.Today);
        var opening = await OpenedAsync(shop, _today, Line(product, "5", "10"));
        if (other != "cancel")
        {
            await CancelledAsync(await CancelAsync(opening));
        }

        var sent = Guid.Empty;
        if (other == "transfer receipt")
        {
            await RequireReceiptAsync();
            sent = await SendAsync(store, shop, product, "1");
        }

        await using var app = await TestDatabase.OpenAppConnectionAsync(postgres.AppConnectionString, _company.Tenant, Ct);
        await using var holder = await app.BeginTransactionAsync(Ct);
        await LockBalanceAsync(app, shop, product);
        var posting = other switch
        {
            "opening" => OpenAsync(_company, shop, _today, Line(product, "5", "10")),
            "transfer" => _company.PostJsonAsync(
                "/api/inventory/transfers",
                new { warehouseId = store, targetWarehouseId = shop, lines = new[] { new { productId = product, quantity = "1" } } }),
            "receipt" => ReceiveDatedAsync(shop, product, "5", "10", _today.AddDays(-1)),
            "transfer receipt" => ReceiveTransferAsync(sent, "1"),
            _ => CancelAsync(opening),
        };
        await WaitForBlockedAsync(app.ProcessID, 1);
        var load = ApplyFileAsync(Header + "AMAIN,P-1,1,1\nSHOP,P-2,5,10\n");
        await WaitForBlockedAsync(app.ProcessID, 2);
        await holder.CommitAsync(Ct);

        Assert.True((await posting).IsSuccessStatusCode, await (await posting).Content.ReadAsStringAsync(Ct));
        // What was recorded today is not in the book of a file of today; an opening and a receipt of yesterday are.
        Assert.Equal(
            other is "opening" or "receipt"
                ? "total 2, new 1, existing 1, empty 0, invalid 0, rounded 0, notBooked 0"
                : "total 2, new 2, existing 0, empty 0, invalid 0, rounded 0, notBooked 0",
            Counts(await LoadedAsync(await load)));
    }

    [Fact]
    public async Task A_file_may_hold_more_lines_than_a_typed_document()
    {
        const int Lines = 501;
        var warehouse = await _company.CreateWarehouseAsync();
        var seed = await ProductAsync(_company, "SEED");
        await using var owner = await OwnerAsync();
        // The database computes some columns itself and takes no value for them, so the copy names the others.
        var columns = await TestDatabase.StringsAsync(
            owner,
            "SELECT quote_ident(column_name) FROM information_schema.columns WHERE table_schema = 'catalog' "
            + "AND table_name = 'products' AND is_generated = 'NEVER' ORDER BY ordinal_position",
            Ct);
        await TestDatabase.ExecuteAsync(
            owner,
            $"""
            INSERT INTO catalog.products ({string.Join(", ", columns)})
            SELECT {string.Join(", ", columns.Select(column => "copy." + column))}
              FROM catalog.products p CROSS JOIN generate_series(1, {Lines}) i,
                   jsonb_populate_record(p, jsonb_build_object('id', gen_random_uuid(), 'code', 'B-' || i)) AS copy
             WHERE p.id = '{seed}'
            """,
            Ct);
        var typed = Enumerable.Repeat(Line(seed, "1", "1"), Lines).ToArray();
        foreach (var refused in new[]
                 {
                     await OpenAsync(_company, warehouse, _today, typed),
                     await _company.PostJsonAsync("/api/inventory/receipts", new { warehouseId = warehouse, lines = typed }),
                 })
        {
            Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
            Assert.Contains("line_count", await refused.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
        }

        var load = await LoadedAsync(await ApplyFileAsync(
            Header + string.Concat(Enumerable.Range(1, Lines).Select(i => string.Create(CultureInfo.InvariantCulture, $"MAIN,B-{i},{i},1\n")))));

        var document = Assert.Single(load.GetProperty("documents").EnumerateArray());
        Assert.Equal("MAIN|501|125751.00", Summary(document));
        var read = await ReadAsync(_company, $"/api/inventory/documents/{document.GetProperty("id").GetGuid()}");
        Assert.Equal(Lines, read.GetProperty("lines").GetArrayLength());

        await CancelledAsync(await CancelAsync(document.GetProperty("id").GetGuid()));
        Assert.Equal(
            0L,
            await TestDatabase.CountAsync(
                owner,
                $"SELECT count(*) FROM inventory.stock_balances WHERE tenant_id = '{_company.Tenant.Value}' AND (quantity <> 0 OR total_cost <> 0)",
                Ct));
    }

    [Fact]
    public async Task The_template_of_a_company_that_pays_no_VAT_asks_for_the_price_paid()
    {
        var status = await _company.PostJsonAsync("/api/sales/vat-statuses", new { effectiveFrom = "2026-01-01", isVatPayer = false });
        Assert.Equal(HttpStatusCode.Created, status.StatusCode);

        var response = await _company.Client.GetAsync($"{Route}/import/template?language=az", Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var workbook = new XLWorkbook(new MemoryStream(await response.Content.ReadAsByteArrayAsync(Ct)));

        Assert.Equal(
            ["Anbar", "Kod", "Miqdar", "Vahidin qiyməti (ödədiyiniz)", "Ad"],
            workbook.Worksheet(1).Row(1).CellsUsed().Select(cell => cell.GetString()));
        Assert.DoesNotContain(workbook.Worksheets.SelectMany(sheet => sheet.CellsUsed()), cell => cell.GetString().Contains("ƏDV-siz", StringComparison.Ordinal));
    }

    [Fact]
    public async Task The_template_takes_a_full_file_and_not_one_row_more()
    {
        const int Rows = 2_000;
        var response = await _company.Client.GetAsync($"{Route}/import/template?language=az", Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var workbook = new XLWorkbook(new MemoryStream(await response.Content.ReadAsByteArrayAsync(Ct)));
        var sheet = workbook.Worksheet(1);
        Assert.Equal(["Anbar", "Kod", "Miqdar", "Maya dəyəri (ƏDV-siz)", "Ad"], sheet.Row(1).CellsUsed().Select(cell => cell.GetString()));
        void Fill(int row)
        {
            sheet.Cell(row, 1).Value = "MAIN";
            sheet.Cell(row, 2).Value = $"PRODUCT-CODE-{row:D6}";
            sheet.Cell(row, 3).Value = row + 0.125;
            sheet.Cell(row, 4).Value = row + 0.3725;
            sheet.Cell(row, 5).Value = $"A product with a name of a usual length, number {row}";
        }

        for (var row = 2; row <= Rows + 1; row++)
        {
            Fill(row);
        }

        var full = await LoadedAsync(await SendFileAsync("import", Saved(workbook), XlsxType));
        Assert.Equal(Rows, full.GetProperty("counts").GetProperty("total").GetInt32());

        Fill(Rows + 2);
        foreach (var path in (string[])["import", "import/apply"])
        {
            var refused = await SendFileAsync(path, Saved(workbook), XlsxType);
            Assert.False(refused.IsSuccessStatusCode);
            Assert.Equal("metadata.import_limit_exceeded", await SalesHarness.CodeOf(refused));
        }

        await AssertNothingPostedAsync(_company);
    }

    [Fact]
    public async Task A_member_needs_the_right_and_sees_a_cost_only_with_the_cost_right()
    {
        await _company.CreateWarehouseAsync();
        await ProductAsync(_company, "P-1");
        const string File = Header + "MAIN,P-1,5,10\n";
        using var without = await MemberAsync("inventory.read", "inventory.write", "inventory.cost.read");
        foreach (var path in (string[])["import", "import/apply"])
        {
            Assert.Equal(HttpStatusCode.Forbidden, (await SendFileAsync(path, Encoding.UTF8.GetBytes(File), "text/csv", without)).StatusCode);
        }

        using var opener = await MemberAsync("inventory.opening");
        foreach (var path in (string[])["import", "import/apply"])
        {
            var body = (await LoadedAsync(await SendFileAsync(path, Encoding.UTF8.GetBytes(File), "text/csv", opener))).GetRawText();
            Assert.DoesNotContain("cost", body, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("\"new\":1", body, StringComparison.Ordinal);
        }

        // Nor is it told that a cost differs.
        await LoadedAsync(await ApplyFileAsync(File));
        var other = await SendFileAsync("import", Encoding.UTF8.GetBytes(Header + "MAIN,P-1,5,11\n"), "text/csv", opener);
        var answer = (await LoadedAsync(other)).GetRawText();
        Assert.DoesNotContain("cost", answer, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("\"existing\":1", answer, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_refused_row_says_what_was_typed_and_a_cost_only_to_who_may_read_it()
    {
        await _company.CreateWarehouseAsync();
        await ProductAsync(_company, "P-1");
        var file = Encoding.UTF8.GetBytes(Header + "MAIN,NOPE,5,1\nMAIN,P-1,5,77x\n");
        using var opener = await MemberAsync("inventory.opening");

        // The check of a file, and the refusal of a load.
        foreach (var path in (string[])["import", "import/apply"])
        {
            var hidden = await (await SendFileAsync(path, file, "text/csv", opener)).Content.ReadAsStringAsync(Ct);
            Assert.Contains("\"typed\":\"NOPE\"", hidden, StringComparison.Ordinal);
            Assert.DoesNotContain("77x", hidden, StringComparison.Ordinal);

            var shown = await (await SendFileAsync(path, file, "text/csv")).Content.ReadAsStringAsync(Ct);
            Assert.Contains("\"typed\":\"77x\"", shown, StringComparison.Ordinal);
        }
    }

    /// <summary>The stock file of another program (ERPCO-960): no warehouse column, other names, and columns nobody loads.</summary>
    [Fact]
    public async Task A_file_of_another_program_is_loaded_into_the_named_warehouse()
    {
        await _company.CreateWarehouseAsync();
        await ProductAsync(_company, "P-1");
        await using var owner = await OwnerAsync();
        var warehouse = Assert.Single(await TestDatabase.StringsAsync(
            owner, $"SELECT id::text FROM inventory.warehouses WHERE tenant_id = '{_company.Tenant.Value}' AND code = 'MAIN'", Ct));
        var file = Encoding.UTF8.GetBytes("Kod,Adı,Satış qiyməti,Alış qiyməti,Qalıq\nP-1,Kabel,15,10,5\n");
        const string Columns = "&columns=3:-,4:unitCost";

        foreach (var path in (string[])["import", "import/apply"])
        {
            var refused = await (await SendFileAsync(path, file, "text/csv", more: Columns)).Content.ReadAsStringAsync(Ct);
            Assert.Contains("metadata.import_header_invalid", refused, StringComparison.Ordinal);
            var unknown = await SendFileAsync(path, file, "text/csv", more: $"{Columns}&warehouseId={Guid.CreateVersion7()}");
            Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
            var unread = await SendFileAsync(path, file, "text/csv", more: "&columns=3");
            Assert.Contains("metadata.import_choice_invalid", await unread.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
        }

        var preview = await LoadedAsync(await SendFileAsync("import", file, "text/csv", more: $"{Columns}&warehouseId={warehouse}"));
        Assert.Equal(["MAIN|1|50.00"], preview.GetProperty("warehouses").EnumerateArray().Select(Summary));
        await AssertNothingPostedAsync(_company);

        var load = await LoadedAsync(await SendFileAsync("import/apply", file, "text/csv", more: $"{Columns}&warehouseId={warehouse}"));
        Assert.Equal(["MAIN|1|50.00"], load.GetProperty("documents").EnumerateArray().Select(Summary));
    }

    /// <summary>The corrected stock file is checked at once, and the cost it was told about is still a cost (ERPCO-996).</summary>
    [Fact]
    public async Task What_was_said_about_a_stock_file_is_remembered_for_the_next_one()
    {
        await _company.CreateWarehouseAsync();
        await ProductAsync(_company, "P-1");
        const string Names = "Anbar,Artikul,Qalıq,Alış qiyməti\n";
        var file = Encoding.UTF8.GetBytes(Names + "MAIN,NOPE,5,10\n");

        var look = await LoadedAsync(await SendFileAsync("import/columns", file, "text/csv"));
        Assert.Equal(["warehouse", "code", "quantity", "unitCost"], Texts(look, "columns", "field"));
        Assert.Equal([null, "suggested", null, "suggested"], Texts(look, "columns", "problem"));
        Assert.Contains("metadata.import_header_invalid", await (await SendFileAsync("import", file, "text/csv")).Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);

        var bad = await LoadedAsync(await SendFileAsync("import", file, "text/csv", more: "&columns=2:code,4:unitCost"));
        Assert.Equal((1, false), (bad.GetProperty("counts").GetProperty("invalid").GetInt32(), bad.GetProperty("remembered").GetBoolean()));

        // Who may not see costs takes another column for the cost in their own check, and the next person still gets the first one.
        var corrected = Encoding.UTF8.GetBytes(Names + "MAIN,P-1,5,10\n");
        using var without = await MemberAsync("inventory.read", "inventory.opening");
        var twoPrices = Encoding.UTF8.GetBytes("Anbar,Artikul,Qalıq,Alış qiyməti,Satış qiyməti\nMAIN,P-1,5,10,20\n");
        await LoadedAsync(await SendFileAsync("import", twoPrices, "text/csv", browser: without, more: "&columns=4:-,5:unitCost"));

        var preview = await LoadedAsync(await SendFileAsync("import", corrected, "text/csv"));
        Assert.True(preview.GetProperty("remembered").GetBoolean());
        Assert.Equal(["MAIN|1|50.00"], preview.GetProperty("warehouses").EnumerateArray().Select(Summary));
        var load = await LoadedAsync(await SendFileAsync("import/apply", corrected, "text/csv"));
        Assert.Equal(["MAIN|1|50.00"], load.GetProperty("documents").EnumerateArray().Select(Summary));
    }

    /// <summary>A batch column left out before series were on is asked about again, not silently dropped (ERPCO-1098).</summary>
    [Fact]
    public async Task A_column_left_out_while_series_were_off_is_asked_about_again()
    {
        await _company.CreateWarehouseAsync();
        await ProductAsync(_company, "P-1");
        var file = Encoding.UTF8.GetBytes("Anbar,Kod,Qalıq,Maya dəyəri (ƏDV-siz),Lot\nMAIN,P-1,5,10,L-1\n");
        await LoadedAsync(await SendFileAsync("import", file, "text/csv", more: "&columns=5:-"));
        Assert.Equal(HttpStatusCode.OK, (await _company.PutJsonAsync(
            "/api/inventory/settings", new { allowNegativeStock = false, useCharacteristics = true })).StatusCode);

        var next = await (await SendFileAsync("import", file, "text/csv")).Content.ReadAsStringAsync(Ct);

        Assert.Contains("metadata.import_header_invalid", next, StringComparison.Ordinal);
    }

    /// <summary>The stock report of another program (ERPCO-995): the total is not stock, and the rows keep the file's own numbers.</summary>
    [Fact]
    public async Task A_title_and_a_total_row_are_not_loaded_as_stock()
    {
        await _company.CreateWarehouseAsync();
        await ProductAsync(_company, "P-1");
        var file = Encoding.UTF8.GetBytes("Anbar qalığı,,,\n,,,\nAnbar,Kod,Qalıq,Alış qiyməti\nMAIN,P-1,5,10\n,Cəmi,5,\n");
        const string Columns = "&columns=4:unitCost";

        var preview = await LoadedAsync(await SendFileAsync("import", file, "text/csv", more: Columns));
        Assert.Equal(["MAIN|1|50.00"], preview.GetProperty("warehouses").EnumerateArray().Select(Summary));
        Assert.Equal((3, 4), (preview.GetProperty("headerRow").GetInt32(), Assert.Single(preview.GetProperty("rows").EnumerateArray()).GetProperty("row").GetInt32()));
        Assert.Equal(5, Assert.Single(preview.GetProperty("totals").EnumerateArray()).GetProperty("row").GetInt32());

        var kept = await SendFileAsync("import/apply", file, "text/csv", more: Columns + "&keepTotals=true");
        Assert.Contains("metadata.import_rows_invalid", await kept.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
        await AssertNothingPostedAsync(_company);

        var load = await LoadedAsync(await SendFileAsync("import/apply", file, "text/csv", more: Columns + "&headerRow=3"));
        Assert.Equal(["MAIN|1|50.00"], load.GetProperty("documents").EnumerateArray().Select(Summary));
    }

    [Fact]
    public async Task A_look_names_the_columns_and_shows_a_cost_only_to_who_may_read_it()
    {
        await _company.CreateWarehouseAsync();
        var file = Encoding.UTF8.GetBytes("Kod,Qalıq,Alış qiyməti,X\nP-1,5,98765,43210\n");
        using var opener = await MemberAsync("inventory.opening");

        var shown = await LoadedAsync(await SendFileAsync("import/columns", file, "text/csv", more: "&columns=3:unitCost"));
        Assert.Equal(["code", "quantity", "unitCost", null], Texts(shown, "columns", "field"));
        Assert.Contains("98765", shown.GetRawText(), StringComparison.Ordinal);
        Assert.Contains("43210", shown.GetRawText(), StringComparison.Ordinal);
        Assert.Contains(shown.GetProperty("fields").EnumerateArray(), field =>
            field.GetProperty("name").GetString() == "warehouse" && field.GetProperty("needed").GetBoolean());

        // Neither under the cost column nor under one that nothing names yet, nor when the row of figures is picked for the column names.
        foreach (var columns in (string[])["&columns=3:unitCost", string.Empty, "&headerRow=2"])
        {
            var hidden = (await LoadedAsync(await SendFileAsync("import/columns", file, "text/csv", opener, more: columns))).GetRawText();
            Assert.DoesNotContain("98765", hidden, StringComparison.Ordinal);
            Assert.DoesNotContain("43210", hidden, StringComparison.Ordinal);
            Assert.Contains("P-1", hidden, StringComparison.Ordinal);
        }

        await AssertNothingPostedAsync(_company);
    }

    /// <summary>A spreadsheet dropped the zeros of a code (ERPCO-957): it stays refused, with the code it may be.</summary>
    [Fact]
    public async Task A_code_without_its_zeros_is_refused_with_the_code_it_may_be()
    {
        await _company.CreateWarehouseAsync();
        await _company.CreateWarehouseAsync("007");
        await ProductAsync(_company, "00001");
        await ProductAsync(_company, "3");
        await using var other = await OpenCompanyAsync("AZ", "AZN");
        await ProductAsync(other, "0002");

        var refused = await RowsRefusedAsync(
            await ApplyFileAsync(Header + "MAIN,1,1,1\nMAIN,2,1,1\nMAIN,3,1,1\n7,3,1,1\n8,3,1,1\n"),
            "2|inventory.opening_row_product",
            "3|inventory.opening_row_product",
            "5|inventory.opening_row_warehouse",
            "6|inventory.opening_row_warehouse");

        var rows = refused.GetProperty("rows");
        Assert.Equal(["00001"], rows[0].GetProperty("errors")[0].GetProperty("meant").EnumerateArray().Select(code => code.GetString()));
        Assert.False(rows[1].GetProperty("errors")[0].TryGetProperty("meant", out _));
        Assert.Equal(["007"], rows[2].GetProperty("errors")[0].GetProperty("meant").EnumerateArray().Select(code => code.GetString()));
        Assert.False(rows[3].GetProperty("errors")[0].TryGetProperty("meant", out _));
    }

    /// <summary>The number 7 may be the warehouse 7 or 007 and the product 7 or 00007. A text says which one it is.</summary>
    [Fact]
    public async Task A_number_that_fits_two_codes_is_refused_with_both_and_a_text_is_not()
    {
        await _company.CreateWarehouseAsync("7");
        await _company.CreateWarehouseAsync("007");
        await _company.CreateWarehouseAsync("8");
        await ProductAsync(_company, "7");
        await ProductAsync(_company, "00007");
        await ProductAsync(_company, "8");

        using var refused = await SendFileAsync("import/apply", Book([7, 8], [8, 7], [8, 8], ["7", "7"]), ErpCore.Infrastructure.Import.ImportFormats.XlsxContentType);

        var rows = await RowsRefusedAsync(refused, "2|metadata.import_code_two_ways", "3|metadata.import_code_two_ways");
        Assert.Equal(
            ["warehouse 7 007", "code 7 00007"],
            rows.GetProperty("rows").EnumerateArray().Select(row => Assert.Single(row.GetProperty("errors").EnumerateArray())).Select(error =>
                $"{error.GetProperty("field").GetString()} {error.GetProperty("typed").GetString()} {string.Join(',', error.GetProperty("meant").EnumerateArray().Select(code => code.GetString()))}"));

        using var taken = await SendFileAsync("import/apply", Book([8, 8], ["7", "7"]), ErpCore.Infrastructure.Import.ImportFormats.XlsxContentType);
        Assert.True(taken.IsSuccessStatusCode, await taken.Content.ReadAsStringAsync(Ct));
    }

    private static byte[] Book(params object[][] codes)
    {
        using var workbook = new XLWorkbook();
        var sheet = workbook.AddWorksheet("1");
        foreach (var (row, cells) in codes.Select(pair => (object[])[.. pair, 1, 1]).Prepend(["warehouse", "code", "quantity", "unitCost"]).Index())
        {
            foreach (var (column, cell) in cells.Index())
            {
                sheet.Cell(row + 1, column + 1).Value = XLCellValue.FromObject(cell, CultureInfo.InvariantCulture);
            }
        }

        using var file = new MemoryStream();
        workbook.SaveAs(file);
        return file.ToArray();
    }

    [Fact]
    public async Task Another_company_s_codes_are_unknown()
    {
        await _company.CreateWarehouseAsync();
        await ProductAsync(_company, "P-1");
        await using var other = await OpenCompanyAsync("AZ", "AZN");
        await other.CreateWarehouseAsync("THEIRS");
        await ProductAsync(other, "P-THEIRS");

        await RowsRefusedAsync(
            await ApplyFileAsync(Header + "THEIRS,P-1,1,1\nMAIN,P-THEIRS,1,1\n"),
            "2|inventory.opening_row_warehouse",
            "3|inventory.opening_row_product");
    }

    [Fact]
    public async Task A_file_names_its_warehouse_by_the_name_and_a_refusal_names_the_company_s_own()
    {
        var warehouse = await _company.CreateWarehouseAsync();
        var product = await ProductAsync(_company, "P-1");
        await using var other = await OpenCompanyAsync("AZ", "AZN");
        await other.CreateWarehouseAsync("THEIRS");

        var refused = await RowsRefusedAsync(
            await ApplyFileAsync(Header + "Warehouse THEIRS,P-1,1,1\n"), "2|inventory.opening_row_warehouse");

        Assert.Equal(
            ["MAIN (Warehouse MAIN)"],
            refused.GetProperty("rows")[0].GetProperty("errors")[0].GetProperty("warehouses").EnumerateArray().Select(named => named.GetString()));

        await LoadedAsync(await ApplyFileAsync(Header + "warehouse main,P-1,5,10\n"));

        Assert.Equal(5m, await _company.StockAsync(warehouse, product));
    }

    [Fact]
    public async Task A_file_dated_in_a_closed_period_is_refused()
    {
        await _company.CreateWarehouseAsync();
        await ProductAsync(_company, "P-1");
        var closed = _today.AddDays(-1);
        await CloseBooksAsync(closed);

        foreach (var path in (string[])["import", "import/apply"])
        {
            await AssertPeriodClosedAsync(
                await SendFileAsync(path, Encoding.UTF8.GetBytes(Header + "MAIN,P-1,5,10\n"), "text/csv", asOf: closed), closed);
        }

        await AssertNothingPostedAsync(_company);
    }

    private Task<HttpResponseMessage> CheckFileAsync(string csv) => SendFileAsync("import", Encoding.UTF8.GetBytes(csv), "text/csv");

    private Task<HttpResponseMessage> ApplyFileAsync(string csv) => SendFileAsync("import/apply", Encoding.UTF8.GetBytes(csv), "text/csv");

    private async Task<HttpResponseMessage> SendFileAsync(string path, byte[] file, string type, HttpClient? browser = null, DateOnly? asOf = null, string more = "")
    {
        browser ??= _company.Client;
        using var request = new HttpRequestMessage(HttpMethod.Post, $"{Route}/{path}?asOf={Iso(asOf ?? _today)}{more}") { Content = new ByteArrayContent(file) };
        request.Headers.Add("X-XSRF-TOKEN", await BffHarness.XsrfTokenAsync(browser));
        request.Content.Headers.ContentType = MediaTypeHeaderValue.Parse(type);
        return await browser.SendAsync(request, Ct);
    }

    private static async Task<JsonElement> LoadedAsync(HttpResponseMessage response) => await CancelledAsync(response);

    /// <summary>The refusal of a load for its rows: exactly these, as the row's number and its one code.</summary>
    private static async Task<JsonElement> RowsRefusedAsync(HttpResponseMessage response, params string[] rows)
    {
        var body = await response.Content.ReadAsStringAsync(Ct);
        Assert.True(response.StatusCode == HttpStatusCode.UnprocessableEntity, $"{(int)response.StatusCode} {body}");
        var problem = JsonDocument.Parse(body).RootElement.Clone();
        Assert.Equal("metadata.import_rows_invalid", problem.GetProperty("code").GetString());
        Assert.Equal(
            rows,
            problem.GetProperty("rows").EnumerateArray().Select(row =>
                $"{row.GetProperty("row").GetInt32()}|{Assert.Single(row.GetProperty("errors").EnumerateArray()).GetProperty("code").GetString()}"));
        return problem;
    }

    private static string Counts(JsonElement answer) =>
        string.Join(", ", answer.GetProperty("counts").EnumerateObject().Select(count => $"{count.Name} {count.Value.GetInt32()}"));

    private static IEnumerable<string?> Texts(JsonElement answer, string list, string property) =>
        answer.GetProperty(list).EnumerateArray().Select(item => item.GetProperty(property).GetString());

    /// <summary>A warehouse of a check or a document of a load: code, lines and total.</summary>
    private static string Summary(JsonElement item) =>
        $"{(item.TryGetProperty("code", out var code) ? code : item.GetProperty("warehouseCode")).GetString()}|{item.GetProperty("lineCount").GetInt32()}|{item.GetProperty("totalCost").GetString()}";

    private static byte[] Saved(XLWorkbook workbook)
    {
        // Not disposed: ClosedXML reads the last saved stream again when the same workbook is saved a second time.
        var stream = new MemoryStream();
        workbook.SaveAs(stream);
        return stream.ToArray();
    }
}
