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
/// Receipts and transfers saved to go on later (ERPCO-807): saving, two people on one draft, the cost that stays hidden, posting once,
/// and that no list, report or balance changes by a draft. Every Fact opens its own company.
/// </summary>
public sealed class StockDraftTests(PostgresFixture postgres, SharedHost host) : IAsyncLifetime, IClassFixture<SharedHost>, IClassFixture<PostgresFixture>
{
    private const string Drafts = "/api/inventory/documents/drafts";

    private BffHarness _harness = null!;

    private SalesHarness _company = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private DateOnly Today => CompanyTime.Today(_harness.Clock.UtcNow, "Europe/Warsaw");

    public async ValueTask InitializeAsync()
    {
        _harness = await host.EnsureStartedAsync(postgres);
        _company = SalesHarness.OnHost(_harness, "drafts");
        await _company.InitializeAsync();
    }

    public async ValueTask DisposeAsync() => await _company.DisposeAsync();

    [Fact]
    public async Task A_receipt_is_saved_changed_and_posted_under_its_own_id()
    {
        var warehouse = await _company.CreateWarehouseAsync();
        var (first, second) = (await _company.CreateProductAsync("P-1"), await _company.CreateProductAsync("P-2"));
        var supplier = await _company.SupplierAsync("Alfa MMC");

        var saved = await OkAsync(_company.PostJsonAsync(Drafts, new { kind = "receipt", warehouseId = warehouse, lines = new[] { Line(first) } }), HttpStatusCode.Created);
        var id = saved.GetProperty("id").GetGuid();
        Assert.Equal(1, saved.GetProperty("version").GetInt32());
        Assert.Equal(Day(Today), saved.GetProperty("savedOn").GetString());

        var changed = await OkAsync(SaveAsync(id, 1, warehouse, new
        {
            supplierId = supplier,
            supplierDocumentNumber = "A-17",
            comment = "second box is late",
            lines = new[] { Line(first, "3", "7.3137"), Line(second, "5", "2") },
        }));
        var read = await GetAsync($"{Drafts}/{id}");
        Assert.Equal(Lines(changed), Lines(read));
        Assert.Equal(changed.GetProperty("totalCost").GetRawText(), read.GetProperty("totalCost").GetRawText());
        Assert.Equal(2, read.GetProperty("version").GetInt32());
        Assert.Equal("Alfa MMC", read.GetProperty("supplierName").GetString());
        Assert.Equal("31.94", read.GetProperty("totalCost").GetProperty("amount").GetString());
        Assert.Equal([(first, "3", "7.3137"), (second, "5", "2")], Lines(read));
        Assert.Equal(0m, await _company.StockAsync(warehouse, first));

        var posted = await OkAsync(PostAsync(id, 2), HttpStatusCode.Created);

        Assert.Equal(id, posted.GetProperty("documentId").GetGuid());
        Assert.Equal($"MD/{Today.Year}/0001", posted.GetProperty("number").GetString());
        Assert.Equal((3m, 5m), (await _company.StockAsync(warehouse, first), await _company.StockAsync(warehouse, second)));
        var document = await GetAsync($"/api/inventory/documents/{id}");
        Assert.Equal("A-17", document.GetProperty("supplierDocumentNumber").GetString());
        Assert.Equal("second box is late", document.GetProperty("comment").GetString());
        Assert.Equal(2, document.GetProperty("lines").GetArrayLength());
        Assert.Empty(await IdsAsync(Drafts));
        Assert.Equal(0, await CountAsync($"SELECT count(*) FROM inventory.stock_document_draft_lines WHERE document_id = '{id}'"));

        // Whoever still has it open is told its number, whatever they press.
        foreach (var late in new[]
        {
            await _company.Client.GetAsync($"{Drafts}/{id}", Ct),
            await SaveAsync(id, 2, warehouse, new { }),
            await PostAsync(id, 2),
            await _company.PostJsonAsync($"{Drafts}/{id}/mark-for-deletion", new { }),
        })
        {
            var problem = await ProblemAsync(late, HttpStatusCode.Conflict, "inventory.draft_posted");
            Assert.Equal($"MD/{Today.Year}/0001", problem.GetProperty("number").GetString());
        }
    }

    [Fact]
    public async Task A_transfer_is_saved_without_its_target_and_moves_stock_when_posted()
    {
        var (source, target) = (await _company.CreateWarehouseAsync("MAIN"), await _company.CreateWarehouseAsync("SHOP"));
        var product = await _company.CreateProductAsync();
        await ReceiveAsync(source, product, "10");
        var id = await DraftAsync(new { kind = "transfer", warehouseId = source, lines = new[] { Line(product, "4") } });
        Assert.False((await GetAsync($"{Drafts}/{id}")).TryGetProperty("totalCost", out _));

        var problem = await ProblemAsync(await PostAsync(id, 1), HttpStatusCode.BadRequest, "inventory.posting_invalid");
        Assert.True(problem.GetProperty("errors").TryGetProperty("/targetWarehouseId", out _), problem.GetRawText());

        await OkAsync(SaveAsync(id, 1, source, new { targetWarehouseId = target, lines = new[] { Line(product, "4") } }));
        await OkAsync(PostAsync(id, 2), HttpStatusCode.Created);

        Assert.Equal((6m, 4m), (await _company.StockAsync(source, product), await _company.StockAsync(target, product)));
    }

    [Fact]
    public async Task Everything_unfinished_is_named_at_once_when_a_draft_is_posted()
    {
        var warehouse = await _company.CreateWarehouseAsync();
        var (first, second) = (await _company.CreateProductAsync("P-1"), await _company.CreateProductAsync("P-2"));
        var id = await DraftAsync(new { kind = "receipt", warehouseId = warehouse, lines = new[] { Line(first, "3", "1"), Line(first, "0", "1"), Line(second) } });

        var problem = await ProblemAsync(await PostAsync(id, 1), HttpStatusCode.BadRequest, "inventory.posting_invalid");

        Assert.Equal(
            [("/lines/1/quantity", 2, "quantity"), ("/lines/2/quantity", 3, "quantity"), ("/lines/2/unitCost", 3, "cost")],
            Faults(problem));
        Assert.Equal("Widget", problem.GetProperty("faults")[2].GetProperty("product").GetString());
        Assert.Contains("Line 3, Widget:", problem.GetProperty("errors").GetProperty("/lines/2/unitCost")[0].GetString(), StringComparison.Ordinal);
        Assert.Equal(1, (await GetAsync($"{Drafts}/{id}")).GetProperty("version").GetInt32());

        var empty = await DraftAsync(new { kind = "receipt", warehouseId = warehouse });
        var nothing = await ProblemAsync(await PostAsync(empty, 1), HttpStatusCode.BadRequest, "inventory.posting_invalid");
        Assert.True(nothing.GetProperty("errors").TryGetProperty("/lines", out _), nothing.GetRawText());
    }

    [Fact]
    public async Task Saving_refuses_what_no_document_could_hold_every_fault_at_once()
    {
        var warehouse = await _company.CreateWarehouseAsync();
        var product = await _company.CreateProductAsync("P-1");
        var service = await _company.CreateProductAsync("S-1", kind: "service");
        object[] lines =
        [
            Line(product, "-1", "1.23456"),
            Line(service, "1", "1"),
            Line(Guid.CreateVersion7(), "1", "1"),
            new { productId = product, stateId = Guid.CreateVersion7(), characteristicId = Guid.CreateVersion7() },
            new { productId = product, characteristic = new string('x', 101) },
            Line(product, "1", "99999999.0001"),
        ];

        var problem = await ProblemAsync(
            await _company.PostJsonAsync(Drafts, new { kind = "receipt", warehouseId = warehouse, comment = new string('x', 501), targetWarehouseId = warehouse, lines }),
            HttpStatusCode.BadRequest,
            "inventory.posting_invalid");

        Assert.Equal(
            [
                "/comment", "/lines/0/quantity", "/lines/0/unitCost", "/lines/1/productId", "/lines/2/productId", "/lines/3/characteristicId",
                "/lines/3/stateId", "/lines/4/characteristic", "/lines/5/unitCost", "/targetWarehouseId",
            ],
            problem.GetProperty("errors").EnumerateObject().Select(error => error.Name).Order(StringComparer.Ordinal));

        // A transfer takes no supplier, comment or cost, and does not go where it leaves.
        var supplier = await _company.SupplierAsync();
        var transfer = await ProblemAsync(
            await _company.PostJsonAsync(Drafts, new
            {
                kind = "transfer", warehouseId = warehouse, targetWarehouseId = warehouse, supplierId = supplier, supplierDocumentNumber = "1", comment = "x", lines = new[] { Line(product, "1", "1") },
            }),
            HttpStatusCode.BadRequest,
            "inventory.posting_invalid");
        Assert.Equal(
            ["/comment", "/lines/0/unitCost", "/supplierDocumentNumber", "/supplierId", "/targetWarehouseId"],
            transfer.GetProperty("errors").EnumerateObject().Select(error => error.Name).Order(StringComparer.Ordinal));

        await ProblemAsync(await _company.PostJsonAsync(Drafts, new { kind = "issue", warehouseId = warehouse }), HttpStatusCode.BadRequest, "inventory.request_invalid");
        var many = Enumerable.Range(0, 501).Select(_ => Line(product)).ToArray();
        Assert.Equal(HttpStatusCode.BadRequest, (await _company.PostJsonAsync(Drafts, new { kind = "receipt", warehouseId = warehouse, lines = many })).StatusCode);
        Assert.Empty(await IdsAsync(Drafts));
    }

    [Fact]
    public async Task A_refused_save_leaves_the_draft_as_it_was()
    {
        var warehouse = await _company.CreateWarehouseAsync();
        var product = await _company.CreateProductAsync();
        var id = await DraftAsync(new { kind = "receipt", warehouseId = warehouse, comment = "Morning", lines = new[] { Line(product, "2", "1.5") } });
        var before = await GetAsync($"{Drafts}/{id}");

        var problem = await ProblemAsync(
            await SaveAsync(id, 1, warehouse, new { comment = "Evening", lines = new[] { Line(product, "3", "1"), Line(product, "-1", "100000000") } }),
            HttpStatusCode.BadRequest,
            "inventory.posting_invalid");

        Assert.Equal(
            ["/lines/1/quantity", "/lines/1/unitCost"],
            problem.GetProperty("errors").EnumerateObject().Select(error => error.Name).Order(StringComparer.Ordinal));
        Assert.Equal(before.GetRawText(), (await GetAsync($"{Drafts}/{id}")).GetRawText());
        await OkAsync(SaveAsync(id, 1, warehouse, new { lines = new[] { Line(product, "3", "1") } }));
    }

    [Fact]
    public async Task Of_two_saves_of_one_version_the_second_is_told()
    {
        var warehouse = await _company.CreateWarehouseAsync();
        var product = await _company.CreateProductAsync();
        var id = await DraftAsync(new { kind = "receipt", warehouseId = warehouse });

        await ProblemAsync(
            await _company.PutJsonAsync($"{Drafts}/{id}", new { warehouseId = warehouse }), HttpStatusCode.BadRequest, "inventory.request_invalid");

        // Both read version 1; the table lock lets both past that look before either may write.
        var saves = await TableLockRace.RunBehindAsync(
            postgres.MigrationsConnectionString,
            "LOCK TABLE inventory.stock_documents IN EXCLUSIVE MODE",
            Ct,
            () => SaveAsync(id, 1, warehouse, new { lines = new[] { Line(product, "1") } }),
            () => SaveAsync(id, 1, warehouse, new { lines = new[] { Line(product, "2") } }));

        Assert.Single(saves, save => save.StatusCode == HttpStatusCode.OK);
        await ProblemAsync(saves.Single(save => save.StatusCode != HttpStatusCode.OK), HttpStatusCode.Conflict, "inventory.draft_stale");
        await ProblemAsync(await PostAsync(id, 1), HttpStatusCode.Conflict, "inventory.draft_stale");
        var draft = await GetAsync($"{Drafts}/{id}");
        Assert.Equal((2, 1), (draft.GetProperty("version").GetInt32(), draft.GetProperty("lines").GetArrayLength()));
    }

    [Fact]
    public async Task Pressing_post_twice_posts_once()
    {
        var warehouse = await _company.CreateWarehouseAsync();
        var product = await _company.CreateProductAsync();
        var id = await DraftAsync(new { kind = "receipt", warehouseId = warehouse, lines = new[] { Line(product, "5", "1") } });

        var posts = await TableLockRace.RunBehindAsync(
            postgres.MigrationsConnectionString,
            "LOCK TABLE inventory.stock_documents IN EXCLUSIVE MODE",
            Ct,
            () => PostAsync(id, 1),
            () => PostAsync(id, 1));

        Assert.Single(posts, post => post.StatusCode == HttpStatusCode.Created);
        await ProblemAsync(posts.Single(post => post.StatusCode != HttpStatusCode.Created), HttpStatusCode.Conflict, "inventory.draft_posted");
        Assert.Equal(5m, await _company.StockAsync(warehouse, product));
        Assert.Equal(1, await CountAsync($"SELECT count(*) FROM inventory.stock_movements WHERE document_id = '{id}'"));
    }

    [Fact]
    public async Task A_refused_posting_leaves_the_draft_as_it_was()
    {
        var (source, target) = (await _company.CreateWarehouseAsync("MAIN"), await _company.CreateWarehouseAsync("SHOP"));
        var (there, missing) = (await _company.CreateProductAsync("P-1"), await _company.CreateProductAsync("P-2"));
        await ReceiveAsync(source, there, "7");
        var id = await DraftAsync(new { kind = "transfer", warehouseId = source, targetWarehouseId = target, lines = new[] { Line(there, "3"), Line(missing, "4") } });
        var before = await GetAsync($"{Drafts}/{id}");

        await ProblemAsync(await PostAsync(id, 1), HttpStatusCode.Conflict, "inventory.insufficient_stock");

        // The line that is in stock has not moved either, and the number is still free below.
        Assert.Equal(before.GetRawText(), (await GetAsync($"{Drafts}/{id}")).GetRawText());
        Assert.Equal(0, await CountAsync($"SELECT count(*) FROM inventory.stock_movements WHERE document_id = '{id}'"));
        Assert.Equal(7m, await _company.StockAsync(source, there));
        await ReceiveAsync(source, missing, "4");
        Assert.Equal($"YR/{Today.Year}/0001", (await OkAsync(PostAsync(id, 1), HttpStatusCode.Created)).GetProperty("number").GetString());
    }

    [Fact]
    public async Task A_colleague_without_the_cost_right_saves_it_as_it_was_typed()
    {
        var warehouse = await _company.CreateWarehouseAsync();
        var (first, second) = (await _company.CreateProductAsync("P-1"), await _company.CreateProductAsync("P-2"));
        var id = await DraftAsync(new { kind = "receipt", warehouseId = warehouse, lines = new[] { Line(first, "1", "7.3137"), Line(second, "1", "2") } });
        var colleague = await LocationScopeSetup.MemberAsync(_harness, _company.Client, "Sales");
        await LocationScopeSetup.GrantAsync(_harness, _company.Client, colleague.Email, ["inventory.read", "inventory.write"]);

        var seen = await colleague.Browser.GetFromJsonAsync<JsonElement>($"{Drafts}/{id}", Ct);
        Assert.DoesNotContain("7.3137", seen.GetRawText(), StringComparison.Ordinal);
        var lines = seen.GetProperty("lines").EnumerateArray().ToList();
        Assert.All(lines, line => Assert.True(line.GetProperty("costTyped").GetBoolean() && !line.TryGetProperty("unitCost", out _)));

        // The first keeps its cost with a new quantity; the second becomes another product, whose cost nobody typed.
        var ids = lines.ConvertAll(line => line.GetProperty("id").GetGuid());
        var saved = await OkAsync(BffHarness.PutJsonAsync(colleague.Browser, $"{Drafts}/{id}", new
        {
            warehouseId = warehouse,
            version = 1,
            lines = new object[] { new { id = ids[0], productId = first, quantity = "3" }, new { id = ids[1], productId = first, quantity = "1" } },
        }));
        Assert.DoesNotContain("7.3137", saved.GetRawText(), StringComparison.Ordinal);

        var draft = await GetAsync($"{Drafts}/{id}");
        Assert.Equal([(first, "3", "7.3137"), (first, "1", null)], Lines(draft));

        // Who sees costs and clears one means it.
        var kept = draft.GetProperty("lines")[0].GetProperty("id").GetGuid();
        await OkAsync(SaveAsync(id, 2, warehouse, new { lines = new[] { new { id = kept, productId = first, quantity = "3" } } }));
        Assert.Equal([(first, "3", null)], (await GetAsync($"{Drafts}/{id}")).GetProperty("lines").EnumerateArray().Select(Typed));
    }

    /// <summary>
    /// What is refused does not depend on a cost the member may not see: else they could halve a quantity until they had found it.
    /// </summary>
    [Fact]
    public async Task A_quantity_is_refused_the_same_way_whatever_the_hidden_cost_is()
    {
        var warehouse = await _company.CreateWarehouseAsync();
        var product = await _company.CreateProductAsync();
        var colleague = await LocationScopeSetup.MemberAsync(_harness, _company.Client, "Sales");
        await LocationScopeSetup.GrantAsync(_harness, _company.Client, colleague.Email, ["inventory.read", "inventory.write"]);

        var answers = new List<string>();
        foreach (var cost in new[] { "0.0001", "99999999" })
        {
            var id = await DraftAsync(new { kind = "receipt", warehouseId = warehouse, lines = new[] { Line(product, "1", cost) } });
            var line = (await GetAsync($"{Drafts}/{id}")).GetProperty("lines")[0].GetProperty("id").GetGuid();
            Task<HttpResponseMessage> ColleagueAsync(int version, params string[] quantities) => BffHarness.PutJsonAsync(
                colleague.Browser,
                $"{Drafts}/{id}",
                new { warehouseId = warehouse, version, lines = quantities.Select(quantity => new { id = line, productId = product, quantity }) });

            // One line too large, and one line sent twice, each copy with the kept cost.
            var one = await ProblemAsync(await ColleagueAsync(1, "99999999.0001"), HttpStatusCode.BadRequest, "inventory.posting_invalid");
            var two = await ProblemAsync(await ColleagueAsync(1, "99999999", "0.0001"), HttpStatusCode.BadRequest, "inventory.posting_invalid");
            answers.Add($"{one.GetProperty("errors").GetRawText()} {two.GetProperty("errors").GetRawText()}");

            // The largest draft there can be is posted, whatever it costs.
            await OkAsync(ColleagueAsync(1, "99999998", "1"));
            var other = await _company.CreateWarehouseAsync($"W{answers.Count}");
            await OkAsync(SaveAsync(id, 2, other, new { lines = new[] { Line(product, "99999999", cost) } }));
            await OkAsync(PostAsync(id, 3), HttpStatusCode.Created);
        }

        Assert.Equal(answers[0], answers[1]);
        Assert.Contains("/lines/0/quantity", answers[0], StringComparison.Ordinal);
        Assert.Contains("\"/lines\"", answers[0], StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_draft_is_posted_with_the_date_and_the_employee_given_then()
    {
        var warehouse = await _company.CreateWarehouseAsync();
        var product = await _company.CreateProductAsync();
        var employee = await OkAsync(_company.PostJsonAsync("/api/identity/employees", new { name = "Aysel" }), HttpStatusCode.Created);
        var aysel = employee.GetProperty("id").GetGuid();
        var lastYear = new DateOnly(Today.Year - 1, 12, 30);
        var id = await DraftAsync(new { kind = "receipt", warehouseId = warehouse, lines = new[] { Line(product, "1", "2") } });

        await OkAsync(
            _company.PostJsonAsync($"{Drafts}/{id}/post", new { version = 1, employeeId = aysel, documentDate = Day(lastYear) }), HttpStatusCode.Created);

        var document = await GetAsync($"/api/inventory/documents/{id}");
        Assert.Equal(
            (Day(lastYear), $"MD/{lastYear.Year}/0001", aysel, "Aysel"),
            (document.GetProperty("documentDate").GetString(), document.GetProperty("number").GetString(),
                document.GetProperty("employeeId").GetGuid(), document.GetProperty("employeeName").GetString()));
    }

    [Fact]
    public async Task A_receipt_draft_keeps_the_date_it_is_saved_with()
    {
        var warehouse = await _company.CreateWarehouseAsync();
        var product = await _company.CreateProductAsync();
        var earlier = Day(Today.AddDays(-2));
        var id = await DraftAsync(new { kind = "receipt", warehouseId = warehouse, documentDate = earlier, lines = new[] { Line(product, "1", "2") } });

        Assert.Equal(earlier, (await GetAsync($"{Drafts}/{id}")).GetProperty("savedOn").GetString());
        var listed = (await GetAsync(Drafts)).GetProperty("items").EnumerateArray().Single();
        Assert.Equal(earlier, listed.GetProperty("savedOn").GetString());

        // A save that names no date is dated the day of the save, as before.
        var saved = await OkAsync(SaveAsync(id, 1, warehouse, new { lines = new[] { Line(product, "1", "2") } }));
        Assert.Equal(Day(Today), saved.GetProperty("savedOn").GetString());

        foreach (var (date, kind, code) in new[]
        {
            (Today.AddDays(1), "receipt", "inventory.date_in_future"),
            (new DateOnly(1999, 12, 31), "receipt", "inventory.date_before_floor"),
            (Today, "transfer", "inventory.posting_invalid"),
        })
        {
            var problem = await ProblemAsync(
                await _company.PostJsonAsync(Drafts, new { kind, warehouseId = warehouse, documentDate = Day(date) }), HttpStatusCode.BadRequest, code);
            Assert.Equal(["/documentDate"], problem.GetProperty("errors").EnumerateObject().Select(error => error.Name));
        }
    }

    [Fact]
    public async Task A_marked_draft_is_not_posted_until_the_mark_is_off()
    {
        var warehouse = await _company.CreateWarehouseAsync();
        var product = await _company.CreateProductAsync();
        var id = await DraftAsync(new { kind = "receipt", warehouseId = warehouse, lines = new[] { Line(product, "1", "1") } });

        // Pressed twice, it is marked once.
        foreach (var _ in Enumerable.Range(0, 2))
        {
            var marked = await OkAsync(_company.PostJsonAsync($"{Drafts}/{id}/mark-for-deletion", new { }));
            Assert.Equal((true, 2), (marked.GetProperty("deletionMarked").GetBoolean(), marked.GetProperty("version").GetInt32()));
        }

        Assert.Equal([id], await IdsAsync(Drafts));
        await ProblemAsync(await PostAsync(id, 2), HttpStatusCode.Conflict, "inventory.draft_marked");

        Assert.Equal(3, (await OkAsync(_company.PostJsonAsync($"{Drafts}/{id}/unmark-for-deletion", new { }))).GetProperty("version").GetInt32());
        await OkAsync(PostAsync(id, 3), HttpStatusCode.Created);
    }

    [Fact]
    public async Task The_list_is_newest_first_in_pages_and_names_an_old_draft()
    {
        var (main, shop) = (await _company.CreateWarehouseAsync("MAIN"), await _company.CreateWarehouseAsync("SHOP"));
        var old = await DraftAsync(new { kind = "receipt", warehouseId = main });
        var month = await DraftAsync(new { kind = "receipt", warehouseId = shop });
        var fresh = await DraftAsync(new { kind = "transfer", warehouseId = main, targetWarehouseId = shop });
        await AgeAsync(old, 31);
        await AgeAsync(month, 30);

        var rows = (await GetAsync(Drafts)).GetProperty("items").EnumerateArray().ToList();
        Assert.Equal(
            [(fresh, 0, false), (month, 30, false), (old, 31, true)],
            rows.Select(row => (row.GetProperty("id").GetGuid(), row.GetProperty("ageDays").GetInt32(), row.GetProperty("old").GetBoolean())));

        var first = await GetAsync($"{Drafts}?limit=2");
        var rest = await GetAsync($"{Drafts}?limit=2&cursor={first.GetProperty("nextCursor").GetGuid()}");
        Assert.Equal([fresh, month, old], [.. Ids(first), .. Ids(rest)]);
        Assert.Equal(JsonValueKind.Null, rest.GetProperty("nextCursor").ValueKind);
        Assert.Equal([month, old], await IdsAsync($"{Drafts}?kind=receipt"));
        Assert.Equal([fresh, month], await IdsAsync($"{Drafts}?warehouseId={shop}"));
        foreach (var query in new[] { "kind=issue", "limit=0", "limit=201" })
        {
            await ProblemAsync(await _company.Client.GetAsync($"{Drafts}?{query}", Ct), HttpStatusCode.BadRequest, "inventory.request_invalid");
        }
    }

    /// <summary>The risk the plan names: about twenty places read the stock documents, and none may take a draft for a posted one.</summary>
    [Fact]
    public async Task A_draft_changes_no_list_report_balance_or_debt()
    {
        // Debts to suppliers are kept for a company that is not a VAT payer.
        await OkAsync(_company.PostJsonAsync("/api/sales/vat-statuses", new { effectiveFrom = "2026-01-01", isVatPayer = false }), HttpStatusCode.Created);
        var (main, shop) = (await _company.CreateWarehouseAsync("MAIN"), await _company.CreateWarehouseAsync("SHOP"));
        var product = await _company.CreateProductAsync("P-1");
        var supplier = await _company.SupplierAsync("Alfa MMC");
        await _company.BoughtAsync(main, product, supplier, "100");
        await OkAsync(_company.PostJsonAsync("/api/inventory/transfers", new { warehouseId = main, targetWarehouseId = shop, lines = new[] { Line(product, "0.5") } }), HttpStatusCode.Created);
        string[] reads =
        [
            "/api/inventory/documents",
            $"/api/inventory/documents?warehouseId={main}",
            "/api/inventory/movements",
            "/api/inventory/transfer-differences",
            $"/api/inventory/warehouses/{shop}/open-transfers",
            $"/api/inventory/balances?warehouseId={main}&productId={product}",
            $"/api/inventory/stock?warehouseId={main}&productId={product}",
            "/api/reporting/dashboard",
            "/api/reporting/stock",
            "/api/reporting/stock/reconciliation",
            "/api/reporting/income-by-product",
            "/api/payments/payables",
            $"/api/payments/payables/{supplier}",
            "/api/search?q=Alfa",
            "/api/search?q=DRAFT-77",
        ];
        async Task<List<string>> AllAsync()
        {
            List<string> answers = [];
            foreach (var read in reads)
            {
                using var response = await _company.Client.GetAsync(read, Ct);
                var body = await response.Content.ReadAsStringAsync(Ct);
                Assert.True(response.StatusCode == HttpStatusCode.OK, $"{read}: {(int)response.StatusCode} {body}");
                answers.Add($"{read}: {body}");
            }

            return answers;
        }

        var before = await AllAsync();
        var receipt = await DraftAsync(new
        {
            kind = "receipt", warehouseId = main, supplierId = supplier, supplierDocumentNumber = "DRAFT-77", lines = new[] { Line(product, "7", "50") },
        });
        var transfer = await DraftAsync(new { kind = "transfer", warehouseId = main, targetWarehouseId = shop, lines = new[] { Line(product, "0.25") } });

        Assert.Equal(before, await AllAsync());
        foreach (var id in new[] { receipt, transfer })
        {
            await ProblemAsync(await _company.Client.GetAsync($"/api/inventory/documents/{id}", Ct), HttpStatusCode.NotFound, "inventory.not_found");
        }

        // It is in no books, so it holds up no closing, and it is posted on the day it is posted.
        Assert.Equal(HttpStatusCode.NoContent, (await _company.PutJsonAsync("/api/identity/company/closed-until", new { closedUntil = Day(Today.AddDays(-1)) })).StatusCode);
        await AgeAsync(receipt, 40);
        await OkAsync(PostAsync(receipt, 1), HttpStatusCode.Created);
        Assert.Equal(Day(Today), (await GetAsync($"/api/inventory/documents/{receipt}")).GetProperty("documentDate").GetString());
    }

    [Fact]
    public async Task Another_companys_draft_does_not_exist()
    {
        var warehouse = await _company.CreateWarehouseAsync();
        var product = await _company.CreateProductAsync();
        var id = await DraftAsync(new { kind = "receipt", warehouseId = warehouse, lines = new[] { Line(product, "2", "1.5") } });
        var before = await GetAsync($"{Drafts}/{id}");
        using var stranger = (await host.OpenCompanyAsync("drafts-stranger")).Browser;
        var own = await LocationScopeSetup.WarehouseAsync(stranger);

        foreach (var answer in new[]
        {
            await stranger.GetAsync($"{Drafts}/{id}", Ct),
            await BffHarness.PutJsonAsync(stranger, $"{Drafts}/{id}", new { warehouseId = own, version = 1 }),
            await BffHarness.PostJsonAsync(stranger, $"{Drafts}/{id}/post", new { version = 1 }),
            await BffHarness.PostJsonAsync(stranger, $"{Drafts}/{id}/mark-for-deletion", new { }),
            await BffHarness.PostJsonAsync(stranger, $"{Drafts}/{id}/unmark-for-deletion", new { }),
        })
        {
            await ProblemAsync(answer, HttpStatusCode.NotFound, "inventory.not_found");
        }

        await ProblemAsync(
            await BffHarness.PostJsonAsync(stranger, Drafts, new { kind = "receipt", warehouseId = warehouse }), HttpStatusCode.NotFound, "inventory.warehouse_not_found");
        Assert.Empty(Ids(await stranger.GetFromJsonAsync<JsonElement>(Drafts, Ct)));
        Assert.Equal(before.GetRawText(), (await GetAsync($"{Drafts}/{id}")).GetRawText());
    }

    private static object Line(Guid product, string? quantity = null, string? unitCost = null) => new { productId = product, quantity, unitCost };

    private static List<(Guid Product, string? Quantity, string? UnitCost)> Lines(JsonElement draft) =>
        [.. draft.GetProperty("lines").EnumerateArray().Select(Typed)];

    private static (Guid Product, string? Quantity, string? UnitCost) Typed(JsonElement line) => (
        line.GetProperty("productId").GetGuid(),
        Plain(line.GetProperty("quantity").GetString()),
        line.TryGetProperty("unitCost", out var cost) ? Plain(cost.GetString()) : null);

    /// <summary>The number without the zeros the column adds: a draft reads "3.0000" where "3" was typed.</summary>
    private static string? Plain(string? value) => value is null
        ? null
        : decimal.Parse(value, CultureInfo.InvariantCulture).ToString("0.####", CultureInfo.InvariantCulture);

    private static IEnumerable<(string? Field, int Line, string? Rule)> Faults(JsonElement problem) =>
        problem.GetProperty("faults").EnumerateArray().Select(fault => (
            fault.GetProperty("field").GetString(), fault.GetProperty("line").GetInt32(), fault.GetProperty("rule").GetString()));

    private static string Day(DateOnly date) => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static IEnumerable<Guid> Ids(JsonElement page) => page.GetProperty("items").EnumerateArray().Select(row => row.GetProperty("id").GetGuid());

    private async Task<List<Guid>> IdsAsync(string path) => [.. Ids(await GetAsync(path))];

    private Task<JsonElement> GetAsync(string path) => OkAsync(_company.Client.GetAsync(path, Ct));

    private async Task<Guid> DraftAsync(object body) =>
        (await OkAsync(_company.PostJsonAsync(Drafts, body), HttpStatusCode.Created)).GetProperty("id").GetGuid();

    private Task<HttpResponseMessage> PostAsync(Guid id, int version) => _company.PostJsonAsync($"{Drafts}/{id}/post", new { version });

    /// <summary>Saves the draft of <paramref name="version"/> with the other fields of <paramref name="rest"/>.</summary>
    private Task<HttpResponseMessage> SaveAsync(Guid id, int version, Guid warehouse, object rest)
    {
        var body = JsonSerializer.SerializeToNode(rest)!.AsObject();
        body["warehouseId"] = warehouse;
        body["version"] = version;
        return _company.PutJsonAsync($"{Drafts}/{id}", body);
    }

    private async Task ReceiveAsync(Guid warehouse, Guid product, string quantity) =>
        await OkAsync(_company.PostJsonAsync("/api/inventory/receipts", new { warehouseId = warehouse, lines = new[] { Line(product, quantity, "1") } }), HttpStatusCode.Created);

    private static async Task<JsonElement> OkAsync(Task<HttpResponseMessage> call, HttpStatusCode status = HttpStatusCode.OK)
    {
        using var response = await call;
        var body = await response.Content.ReadAsStringAsync(Ct);
        Assert.True(response.StatusCode == status, $"{(int)response.StatusCode} {body}");
        return JsonSerializer.Deserialize<JsonElement>(body);
    }

    private static async Task<JsonElement> ProblemAsync(HttpResponseMessage response, HttpStatusCode status, string code)
    {
        var body = await response.Content.ReadAsStringAsync(Ct);
        Assert.True(response.StatusCode == status && body.Contains($"\"{code}\"", StringComparison.Ordinal), $"{(int)response.StatusCode} {body}, expected {code}");
        return JsonSerializer.Deserialize<JsonElement>(body);
    }

    private async Task AgeAsync(Guid id, int days)
    {
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        Assert.Equal(1, await TestDatabase.ExecuteAsync(
            owner, $"UPDATE inventory.stock_documents SET created_at = created_at - interval '{days} days' WHERE id = '{id}'", Ct));
    }

    private async Task<long> CountAsync(string sql)
    {
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        return await TestDatabase.CountAsync(owner, sql, Ct);
    }
}
