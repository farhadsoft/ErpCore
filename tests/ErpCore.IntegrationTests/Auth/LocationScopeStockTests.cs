using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ErpCore.Infrastructure.Authorization;
using ErpCore.IntegrationTests.Sales;
using Microsoft.Extensions.DependencyInjection;
using static ErpCore.IntegrationTests.Auth.LocationScopeSetup;

namespace ErpCore.IntegrationTests.Auth;

/// <summary>The two-warehouse checks of the Filtered routes of inventory, and the transfer rule (GH #620, decision 124).</summary>
public sealed partial class LocationScopeTests
{
    private const string NotFound = "inventory.not_found";

    private const string Drafts = "/api/inventory/documents/drafts";

    /// <summary>
    /// A member of warehouse A works with A's documents, counts and movements, and with A's side of a transfer. B's are absent from
    /// lists, pages and files, not found one by one, and refused as the target of a write, which then changes nothing. A new Filtered
    /// inventory route needs a row here.
    /// </summary>
    [Fact]
    public async Task Every_filtered_stock_route_keeps_a_limited_member_to_their_warehouses()
    {
        var company = SalesHarness.OnHost(_harness, "scope-stock");
        await company.InitializeAsync();
        var a = await company.CreateWarehouseAsync("SHOPA");
        var b = await company.CreateWarehouseAsync("SHOPB");
        var c = await company.CreateWarehouseAsync("SHOPC");
        var product = await company.CreateProductAsync("STK-1");

        // B's and C's come after A's, so they are the newest: a page filled before the filter would hold them.
        var receiptA = await PostedAsync(company, "receipts", Receipt(a, product, "30"));
        var fromA = await PostedAsync(company, "transfers", Transfer(a, b, product, "2"));
        var receiptB = await PostedAsync(company, "receipts", Receipt(b, product, "30"));
        var intoA = await PostedAsync(company, "transfers", Transfer(b, a, product, "0.5"));
        await PostedAsync(company, "receipts", Receipt(c, product, "30"));
        var between = await PostedAsync(company, "transfers", Transfer(b, c, product, "1"));
        var issueB = await PostedAsync(company, "issues", Issue(b, product, "1"));
        var countA = await CountAsync(company, a, product);
        var secondA = await CountAsync(company, a, product);
        var countB = await CountAsync(company, b, product);
        var secondB = await CountAsync(company, b, product);

        // Sent in two steps: these wait for the target to record what arrived.
        await TwoStepAsync(company);
        var comingA = await PostedAsync(company, "transfers", Transfer(b, a, product, "3"));
        var goingB = await PostedAsync(company, "transfers", Transfer(a, b, product, "4"));
        var goingC = await PostedAsync(company, "transfers", Transfer(b, c, product, "5"));

        var keeper = await MemberAsync(_harness, company.Client, "Sales");
        var every = _harness.Factory.Services.GetRequiredService<PermissionSet>().All;
        await GrantAsync(_harness, company.Client, keeper.Email, [.. every]);
        await RestrictAsync(_harness, keeper.Email, a);
        var member = keeper.Browser;

        // Saved and not posted: A's own to C, B's, and one from B to A, which is B's until it is sent.
        async Task<Guid> SavedAsync(string kind, Guid warehouse, Guid? target = null) => await CreatedAsync(
            company.Client,
            Drafts,
            new { kind, warehouseId = warehouse, targetWarehouseId = target, lines = new[] { new { productId = product, quantity = "1" } } });
        var draftA = await SavedAsync("transfer", a, c);
        var draftB = await SavedAsync("receipt", b);
        var draftToA = await SavedAsync("transfer", b, a);

        // Newest first: what the member of A sees of the documents.
        Guid[] seen = [goingB, comingA, intoA, fromA, receiptA];
        Guid[] unseen = [receiptB, between, issueB, goingC];
        var stockOfB = await company.StockAsync(b, product);
        var documentsOfB = await PageAsync(company.Client, $"/api/inventory/documents?warehouseId={b}&limit=200");

        List<string> wrong = [];

        async Task AnswersAsync(string what, HttpResponseMessage response, HttpStatusCode status, string? code = null)
        {
            var actual = await CodeAsync(response);
            if (response.StatusCode != status || (code is not null && actual != code))
            {
                wrong.Add($"{what}: {(int)response.StatusCode} {actual}, expected {(int)status} {code}");
            }
        }

        async Task GetsAsync(string path, HttpStatusCode status, string? code = null) =>
            await AnswersAsync($"GET {path}", await member.GetAsync(path, Ct), status, code);

        async Task PostsAsync(string what, string path, object body, HttpStatusCode status, string? code = null) =>
            await AnswersAsync($"{what}: POST {path}", await BffHarness.PostJsonAsync(member, path, body), status, code);

        void Same(string what, IEnumerable<Guid> actual, params Guid[] expected)
        {
            if (!actual.SequenceEqual(expected))
            {
                wrong.Add($"{what}: {string.Join(",", actual)}, expected {string.Join(",", expected)}");
            }
        }

        async Task FileHoldsAsync(string path, IEnumerable<Guid> shown, IEnumerable<Guid> hidden)
        {
            using var response = await member.GetAsync(path, Ct);
            var file = await response.Content.ReadAsStringAsync(Ct);
            if (response.StatusCode != HttpStatusCode.OK
                || shown.Any(id => !file.Contains(id.ToString(), StringComparison.OrdinalIgnoreCase))
                || hidden.Any(id => file.Contains(id.ToString(), StringComparison.OrdinalIgnoreCase)))
            {
                wrong.Add($"GET {path}: {(int)response.StatusCode}, not exactly the member's rows");
            }
        }

        const string OutOfScope = DataScopeMiddleware.OutOfScopeCode;

        // What closes goods on the way is the sending warehouse's: not the target's, and not a third one's.
        async Task SenderOnlyAsync(string action, object body)
        {
            async Task ActsAsync(string what, Guid document, HttpStatusCode status, string? code = null) =>
                await AnswersAsync(
                    $"{action} {what}",
                    await BffHarness.PostJsonAsync(member, $"/api/inventory/documents/{document}/{action}", body, Key()),
                    status,
                    code);

            await ActsAsync("between two other warehouses", goingC, HttpStatusCode.NotFound, NotFound);
            await ActsAsync("sent to the member's own", comingA, HttpStatusCode.Forbidden, OutOfScope);
            await ActsAsync("sent from the member's own", goingB, HttpStatusCode.OK);
        }

        // For the report of differences: a piece written off from a transfer of A's, from one sent to A, and from one between two others.
        var d = Guid.Empty;
        var lostFromA = Guid.Empty;
        var lostComingToA = Guid.Empty;
        var lostElsewhere = Guid.Empty;

        async Task LostOnTheWayAsync()
        {
            d = await company.CreateWarehouseAsync("FAR");
            lostFromA = await PostedAsync(company, "transfers", Transfer(a, c, product, "1"));
            lostComingToA = await PostedAsync(company, "transfers", Transfer(c, a, product, "1"));
            lostElsewhere = await PostedAsync(company, "transfers", Transfer(c, d, product, "1"));
            foreach (var document in new[] { lostFromA, lostComingToA, lostElsewhere })
            {
                using var written = await BffHarness.PostJsonAsync(
                    company.Client,
                    $"/api/inventory/documents/{document}/write-offs",
                    new { lines = new[] { new { lineNo = 1, neverArrived = "1" } } },
                    Key());
                await AnswersAsync("write off", written, HttpStatusCode.OK);
            }
        }

        // Reads first, then writes: the lists are compared with the documents made above.
        var checks = new Dictionary<string, Func<Task>>(StringComparer.Ordinal)
        {
            ["GET /inventory/documents"] = async () =>
            {
                Same("documents", (await PageAsync(member, "/api/inventory/documents")).Ids, seen);
                Same("documents of B", (await PageAsync(member, $"/api/inventory/documents?warehouseId={b}")).Ids, goingB, comingA, intoA, fromA);
                Same("documents of C", (await PageAsync(member, $"/api/inventory/documents?warehouseId={c}")).Ids);

                List<Guid> paged = [];
                Guid? cursor = null;
                do
                {
                    var page = await PageAsync(member, $"/api/inventory/documents?limit=1{(cursor is null ? null : $"&cursor={cursor}")}");
                    paged.AddRange(page.Ids);
                    cursor = page.Next;
                }
                while (cursor is not null && paged.Count <= seen.Length);

                Same("documents by page", paged, seen);
                await GetsAsync($"/api/inventory/documents?cursor={issueB}", HttpStatusCode.BadRequest, "inventory.request_invalid");
            },
            ["GET /inventory/documents/drafts"] = async () =>
            {
                Same("drafts", (await PageAsync(member, Drafts)).Ids, draftA);
                Same("drafts of B", (await PageAsync(member, $"{Drafts}?warehouseId={b}")).Ids);
                Same("drafts to C", (await PageAsync(member, $"{Drafts}?warehouseId={c}")).Ids, draftA);
            },
            ["GET /inventory/documents/drafts/count"] = async () =>
                Assert.Equal(1, (await member.GetFromJsonAsync<JsonElement>($"{Drafts}/count", Ct)).GetProperty("count").GetInt32()),
            ["GET /inventory/documents/drafts/{id:guid}"] = async () =>
            {
                await GetsAsync($"{Drafts}/{draftA}", HttpStatusCode.OK);
                await GetsAsync($"{Drafts}/{draftB}", HttpStatusCode.NotFound, NotFound);
                await GetsAsync($"{Drafts}/{draftToA}", HttpStatusCode.NotFound, NotFound);
            },
            ["PUT /inventory/documents/drafts/{id:guid}"] = async () =>
            {
                async Task SavesAsync(string what, Guid id, Guid warehouse, HttpStatusCode status, string? code = null) => await AnswersAsync(
                    $"save draft {what}",
                    await BffHarness.PutJsonAsync(member, $"{Drafts}/{id}", new { warehouseId = warehouse, version = 1 }),
                    status,
                    code);

                await SavesAsync("of the other", draftB, b, HttpStatusCode.NotFound, NotFound);
                await SavesAsync("of the other into the own", draftB, a, HttpStatusCode.NotFound, NotFound);
                await SavesAsync("into the other", draftA, b, HttpStatusCode.Forbidden, OutOfScope);
            },
            ["POST /inventory/documents/drafts"] = async () =>
            {
                await PostsAsync("own draft", Drafts, new { kind = "receipt", warehouseId = a }, HttpStatusCode.Created);
                await PostsAsync("other's draft", Drafts, new { kind = "receipt", warehouseId = b }, HttpStatusCode.Forbidden, OutOfScope);
            },
            ["POST /inventory/documents/drafts/{id:guid}/mark-for-deletion"] = async () =>
            {
                await PostsAsync("other", $"{Drafts}/{draftB}/mark-for-deletion", new { }, HttpStatusCode.NotFound, NotFound);
                await PostsAsync("own", $"{Drafts}/{draftA}/mark-for-deletion", new { }, HttpStatusCode.OK);
            },
            ["POST /inventory/documents/drafts/{id:guid}/unmark-for-deletion"] = async () =>
            {
                await PostsAsync("other", $"{Drafts}/{draftB}/unmark-for-deletion", new { }, HttpStatusCode.NotFound, NotFound);
                await PostsAsync("own", $"{Drafts}/{draftA}/unmark-for-deletion", new { }, HttpStatusCode.OK);
            },
            ["POST /inventory/documents/drafts/{id:guid}/post"] = async () =>
            {
                await PostsAsync("other", $"{Drafts}/{draftToA}/post", new { version = 1 }, HttpStatusCode.NotFound, NotFound);
                await PostsAsync("own", $"{Drafts}/{draftA}/post", new { version = 3 }, HttpStatusCode.Created);
            },
            ["GET /inventory/documents/{id:guid}"] = async () =>
            {
                foreach (var id in seen)
                {
                    await GetsAsync($"/api/inventory/documents/{id}", HttpStatusCode.OK);
                }

                foreach (var id in unseen)
                {
                    await GetsAsync($"/api/inventory/documents/{id}", HttpStatusCode.NotFound, NotFound);
                }
            },
            ["GET /inventory/warehouses/{id:guid}/open-transfers"] = async () =>
            {
                async Task<IEnumerable<Guid>> OnTheWayAsync(Guid warehouse) =>
                    (await member.GetFromJsonAsync<JsonElement>($"/api/inventory/warehouses/{warehouse}/open-transfers", Ct))
                        .EnumerateArray()
                        .Select(row => row.GetProperty("documentId").GetGuid())
                        .Order();

                // B's to C is none of the member's: only what touches their own warehouse is listed.
                // draftA was posted above, from A to C.
                Same("on the way at A", await OnTheWayAsync(a), [.. new[] { comingA, goingB, draftA }.Order()]);
                Same("on the way at B", await OnTheWayAsync(b), [.. new[] { comingA, goingB }.Order()]);
                Same("on the way at C", await OnTheWayAsync(c), draftA);
            },
            ["GET /inventory/movements"] = async () =>
            {
                var expected = (await PageAsync(company.Client, $"/api/inventory/movements?warehouseId={a}&limit=200")).Ids;
                Same("movements", (await PageAsync(member, "/api/inventory/movements?limit=200")).Ids, [.. expected]);
                Same("movements of B", (await PageAsync(member, $"/api/inventory/movements?warehouseId={b}")).Ids);

                List<Guid> paged = [];
                Guid? cursor = null;
                do
                {
                    var page = await PageAsync(member, $"/api/inventory/movements?limit=1{(cursor is null ? null : $"&cursor={cursor}")}");
                    paged.AddRange(page.Ids);
                    cursor = page.Next;
                }
                while (cursor is not null && paged.Count <= expected.Count);

                Same("movements by page", paged, [.. expected]);
            },
            ["GET /inventory/movements/export"] = () => FileHoldsAsync("/api/inventory/movements/export?format=csv", [a, receiptA, fromA], [b, c, .. unseen]),
            ["GET /inventory/counts"] = async () =>
            {
                Same("counts", await IdsAsync(member, "/api/inventory/counts"), secondA, countA);
                Same("counts of B", await IdsAsync(member, $"/api/inventory/counts?warehouseId={b}"));
                using var first = await member.GetAsync("/api/inventory/counts?limit=1", Ct);
                var next = first.Headers.TryGetValues("Next-Cursor", out var values) ? values.Single() : null;
                Same("counts page", [Guid.Parse(next ?? Guid.Empty.ToString())], secondA);
                using var second = await member.GetAsync($"/api/inventory/counts?limit=1&cursor={next}", Ct);
                if (second.Headers.Contains("Next-Cursor"))
                {
                    wrong.Add("counts: a page after the member's last count");
                }

                await GetsAsync($"/api/inventory/counts?limit=1&cursor={secondB}", HttpStatusCode.BadRequest, "inventory.request_invalid");
            },
            ["GET /inventory/counts/export"] = () => FileHoldsAsync("/api/inventory/counts/export?format=csv", [countA, secondA], [countB, secondB]),
            ["GET /inventory/counts/{id:guid}"] = async () =>
            {
                await GetsAsync($"/api/inventory/counts/{countA}", HttpStatusCode.OK);
                await GetsAsync($"/api/inventory/counts/{countB}", HttpStatusCode.NotFound, NotFound);
            },
            ["POST /inventory/counts"] = async () =>
            {
                await PostsAsync("own", "/api/inventory/counts", Count(a, product), HttpStatusCode.Created);
                await PostsAsync("other", "/api/inventory/counts", Count(b, product), HttpStatusCode.Forbidden, OutOfScope);
                await PostsAsync("unknown", "/api/inventory/counts", Count(Guid.CreateVersion7(), product), HttpStatusCode.Forbidden, OutOfScope);
            },
            ["PUT /inventory/counts/{id:guid}/lines"] = async () =>
            {
                // Counted again: goods left A after the draft was made, so its book quantity is read anew.
                var lines = new[] { new { productId = product, countedQuantity = "7", recounted = true } };
                await AnswersAsync("other", await BffHarness.PutJsonAsync(member, $"/api/inventory/counts/{countB}/lines", lines), HttpStatusCode.NotFound, NotFound);
                await AnswersAsync("own", await BffHarness.PutJsonAsync(member, $"/api/inventory/counts/{countA}/lines", lines), HttpStatusCode.OK);
            },
            ["POST /inventory/counts/unposted-documents"] = async () =>
            {
                object Asked(Guid warehouse) => new { warehouseId = warehouse, productIds = new[] { product } };
                const string Path = "/api/inventory/counts/unposted-documents";
                await PostsAsync("own", Path, Asked(a), HttpStatusCode.OK);
                await PostsAsync("other", Path, Asked(b), HttpStatusCode.Forbidden, OutOfScope);
                await PostsAsync("unknown", Path, Asked(Guid.CreateVersion7()), HttpStatusCode.Forbidden, OutOfScope);
            },
            ["POST /inventory/counts/{id:guid}/post"] = async () =>
            {
                await PostsAsync("other", $"/api/inventory/counts/{countB}/post", new { }, HttpStatusCode.NotFound, NotFound);
                await PostsAsync("own", $"/api/inventory/counts/{countA}/post", new { }, HttpStatusCode.OK);
            },
            ["POST /inventory/documents/{id:guid}/receipts"] = async () =>
            {
                async Task ReceivesAsync(string what, Guid document, string good, HttpStatusCode status, string? code = null) =>
                    await AnswersAsync(
                        $"receive {what}",
                        await BffHarness.PostJsonAsync(member, $"/api/inventory/documents/{document}/receipts", Arrived(good), Key()),
                        status,
                        code);

                await ReceivesAsync("between two other warehouses", goingC, "5", HttpStatusCode.NotFound, NotFound);
                await ReceivesAsync("sent from the member's own", goingB, "4", HttpStatusCode.Forbidden, OutOfScope);
                await ReceivesAsync("a receipt, not a transfer", receiptA, "1", HttpStatusCode.Conflict, "inventory.transfer_not_on_the_way");
                await ReceivesAsync("sent to the member's own", comingA, "3", HttpStatusCode.OK);
            },
            ["POST /inventory/documents/{id:guid}/return-confirmations"] = async () =>
            {
                // The target sends one unit of the member's transfer back.
                using var back = await BffHarness.PostJsonAsync(
                    company.Client,
                    $"/api/inventory/documents/{goingB}/receipts",
                    new { lines = new[] { new { lineNo = 1, good = "0", damagedBack = "1" } } },
                    Key());
                await AnswersAsync("send back", back, HttpStatusCode.OK);
                await SenderOnlyAsync("return-confirmations", new { lines = new[] { new { lineNo = 1, quantity = "1" } } });
            },
            ["POST /inventory/documents/{id:guid}/returns"] = () =>
                SenderOnlyAsync("returns", new { lines = new[] { new { lineNo = 1, quantity = "1" } } }),
            ["POST /inventory/documents/{id:guid}/write-offs"] = () =>
                SenderOnlyAsync("write-offs", new { lines = new[] { new { lineNo = 1, neverArrived = "1" } } }),
            // The rows a member sees of a product kept by series are in SeriesSaleTests; here the named warehouse is refused.
            ["GET /inventory/stock/characteristics"] = async () =>
            {
                var path = $"/api/inventory/stock/characteristics?productId={product}";
                await GetsAsync(path, HttpStatusCode.OK);
                await GetsAsync($"{path}&warehouseId={a}", HttpStatusCode.OK);
                await GetsAsync($"{path}&warehouseId={b}", HttpStatusCode.Forbidden, OutOfScope);
                await GetsAsync($"{path}&warehouseId={Guid.CreateVersion7()}", HttpStatusCode.Forbidden, OutOfScope);
            },
            ["GET /inventory/stock/goods"] = async () =>
            {
                await GetsAsync($"/api/inventory/stock/goods?warehouseId={a}", HttpStatusCode.OK);
                await GetsAsync($"/api/inventory/stock/goods?warehouseId={b}", HttpStatusCode.Forbidden, OutOfScope);
                await GetsAsync($"/api/inventory/stock/goods?warehouseId={Guid.CreateVersion7()}", HttpStatusCode.Forbidden, OutOfScope);
            },
            ["POST /inventory/receipts"] = async () =>
            {
                await PostsAsync("own", "/api/inventory/receipts", Receipt(a, product, "1"), HttpStatusCode.Created);
                await PostsAsync("other", "/api/inventory/receipts", Receipt(b, product, "1"), HttpStatusCode.Forbidden, OutOfScope);
            },
            ["POST /inventory/issues"] = async () =>
            {
                await PostsAsync("own", "/api/inventory/issues", Issue(a, product, "1"), HttpStatusCode.Created);
                await PostsAsync("other", "/api/inventory/issues", Issue(b, product, "1"), HttpStatusCode.Forbidden, OutOfScope);
            },
            ["POST /inventory/transfers"] = async () =>
            {
                await PostsAsync("to any warehouse", "/api/inventory/transfers", Transfer(a, c, product, "1"), HttpStatusCode.Created);
                await PostsAsync("out of the other", "/api/inventory/transfers", Transfer(b, a, product, "1"), HttpStatusCode.Forbidden, OutOfScope);
            },
            // Last, so their transfers change no list above; neither touches B.
            ["GET /inventory/transfer-differences"] = async () =>
            {
                await LostOnTheWayAsync();
                var rows = (await member.GetFromJsonAsync<JsonElement>("/api/inventory/transfer-differences?limit=200", Ct))
                    .GetProperty("items")
                    .EnumerateArray()
                    .ToList();
                var documents = rows.Select(row => row.GetProperty("documentId").GetGuid()).ToList();
                if (!documents.Contains(lostFromA) || !documents.Contains(lostComingToA) || documents.Contains(lostElsewhere)
                    || rows.Any(row => row.GetProperty("fromWarehouseId").GetGuid() != a && row.GetProperty("toWarehouseId").GetGuid() != a))
                {
                    wrong.Add($"differences: {string.Join(",", documents)}, expected only those from or to A");
                }

                var elsewhere = await member.GetFromJsonAsync<JsonElement>($"/api/inventory/transfer-differences?toWarehouseId={d}", Ct);
                Same("differences to D", elsewhere.GetProperty("items").EnumerateArray().Select(row => row.GetProperty("id").GetGuid()));
            },
            ["GET /inventory/transfer-differences/export"] = async () =>
            {
                using var response = await member.GetAsync("/api/inventory/transfer-differences/export?format=csv", Ct);
                var file = await response.Content.ReadAsStringAsync(Ct);
                if (response.StatusCode != HttpStatusCode.OK || !file.Contains("SHOPA", StringComparison.Ordinal)
                    || file.Contains("Warehouse FAR", StringComparison.Ordinal))
                {
                    wrong.Add($"GET /inventory/transfer-differences/export: {(int)response.StatusCode}, not exactly the member's rows");
                }
            },
        };

        Assert.Equal(
            LocationScopeTable.Keys(LocationScopeTable.FilteredStock).Order(StringComparer.Ordinal),
            checks.Keys.Order(StringComparer.Ordinal));
        foreach (var check in checks.Values)
        {
            await check();
        }

        Assert.True(wrong.Count == 0, string.Join("\n", wrong));

        // The refused writes changed nothing in warehouse B: the same stock, documents and draft counts.
        Assert.Equal(stockOfB, await company.StockAsync(b, product));
        Assert.Equal(documentsOfB.Ids, (await PageAsync(company.Client, $"/api/inventory/documents?warehouseId={b}&limit=200")).Ids);
        var untouched = await company.Client.GetFromJsonAsync<JsonElement>($"/api/inventory/counts/{countB}", Ct);
        Assert.Equal("draft", untouched.GetProperty("status").GetString());

        // A member limited to no warehouse at all has no stock documents and cannot make one.
        var idle = await MemberAsync(_harness, company.Client, "Warehouse");
        await RestrictAsync(_harness, idle.Email);
        Assert.Empty((await PageAsync(idle.Browser, "/api/inventory/documents")).Ids);
        Assert.Empty((await PageAsync(idle.Browser, "/api/inventory/movements")).Ids);
        Assert.Empty(await IdsAsync(idle.Browser, "/api/inventory/counts"));
        await AssertProblemAsync(HttpStatusCode.NotFound, NotFound, await idle.Browser.GetAsync($"/api/inventory/documents/{receiptA}", Ct));
        await AssertProblemAsync(HttpStatusCode.NotFound, NotFound, await idle.Browser.GetAsync($"/api/inventory/counts/{secondA}", Ct));
        await AssertProblemAsync(
            HttpStatusCode.NotFound, NotFound, await BffHarness.PostJsonAsync(idle.Browser, $"/api/inventory/documents/{goingB}/receipts", Arrived("4"), Key()));
        Assert.Equal("[]", await idle.Browser.GetStringAsync($"/api/inventory/warehouses/{a}/open-transfers", Ct));
        await AssertProblemAsync(
            HttpStatusCode.Forbidden, OutOfScope, await BffHarness.PostJsonAsync(idle.Browser, "/api/inventory/receipts", Receipt(a, product, "1")));
        await AssertProblemAsync(
            HttpStatusCode.Forbidden, OutOfScope, await BffHarness.PostJsonAsync(idle.Browser, "/api/inventory/counts", Count(a, product)));
    }

    /// <summary>
    /// Decision 124: a seller receives at their own shop what another warehouse sent, sees no cost in any answer, and still sends
    /// nothing. The other side of the transfer stays out of their movements.
    /// </summary>
    [Fact]
    public async Task A_limited_seller_receives_a_transfer_at_their_shop_and_sees_no_cost()
    {
        var company = SalesHarness.OnHost(_harness, "scope-receive");
        await company.InitializeAsync();
        var store = await company.CreateWarehouseAsync("STORE");
        var shop = await company.CreateWarehouseAsync("SHOP");
        var product = await company.CreateProductAsync("STK-2");
        await company.ReceiveAsync(store, product, 10m, 7m);
        await TwoStepAsync(company);
        var transfer = await PostedAsync(company, "transfers", Transfer(store, shop, product, "4"));

        var seller = await MemberAsync(_harness, company.Client, "Sales");
        await RestrictAsync(_harness, seller.Email, shop);

        Assert.Empty(Costs(await seller.Browser.GetFromJsonAsync<JsonElement>($"/api/inventory/documents/{transfer}", Ct)));
        Assert.Empty((await PageAsync(seller.Browser, "/api/inventory/movements")).Ids);

        using var response = await BffHarness.PostJsonAsync(seller.Browser, $"/api/inventory/documents/{transfer}/receipts", Arrived("4"), Key());
        var answer = await response.Content.ReadAsStringAsync(Ct);
        Assert.True(response.StatusCode == HttpStatusCode.OK, $"{(int)response.StatusCode} {answer}");
        using (var received = JsonDocument.Parse(answer))
        {
            Assert.Empty(Costs(received.RootElement));
        }

        Assert.Equal(4m, await company.StockAsync(shop, product));

        var movements = await seller.Browser.GetFromJsonAsync<JsonElement>("/api/inventory/movements", Ct);
        var arrived = Assert.Single(movements.GetProperty("items").EnumerateArray());
        Assert.Equal(shop, arrived.GetProperty("warehouseId").GetGuid());
        Assert.Empty(Costs(movements));

        // Receiving is its own right: the seller posts no receipt, not even into their own shop.
        using var posting = await BffHarness.PostJsonAsync(seller.Browser, "/api/inventory/receipts", Receipt(shop, product, "1"));
        Assert.Equal(HttpStatusCode.Forbidden, posting.StatusCode);
    }

    /// <summary>Every cost an answer shows, at any depth.</summary>
    private static IEnumerable<string> Costs(JsonElement element) => element.ValueKind switch
    {
        JsonValueKind.Object => element.EnumerateObject().SelectMany(property =>
            property.Name is "cost" or "unitCost" or "totalCost" && property.Value.ValueKind != JsonValueKind.Null
                ? [$"{property.Name}: {property.Value}"]
                : Costs(property.Value)),
        JsonValueKind.Array => element.EnumerateArray().SelectMany(Costs),
        _ => [],
    };

    private static object Receipt(Guid warehouse, Guid product, string quantity) =>
        new { warehouseId = warehouse, lines = new[] { new { productId = product, quantity, unitCost = "10" } } };

    private static object Issue(Guid warehouse, Guid product, string quantity) =>
        new { warehouseId = warehouse, lines = new[] { new { productId = product, quantity } } };

    private static object Transfer(Guid source, Guid target, Guid product, string quantity) =>
        new { warehouseId = source, targetWarehouseId = target, lines = new[] { new { productId = product, quantity } } };

    private static object Count(Guid warehouse, Guid product) =>
        new { warehouseId = warehouse, lines = new[] { new { productId = product, countedQuantity = "5" } } };

    /// <summary>All of the only line of a transfer arrived.</summary>
    private static object Arrived(string good) => new { lines = new[] { new { lineNo = 1, good } } };

    private static async Task<Guid> PostedAsync(SalesHarness company, string kind, object body)
    {
        var response = await company.PostJsonAsync($"/api/inventory/{kind}", body);
        var answer = await response.Content.ReadAsStringAsync(Ct);
        Assert.True(response.StatusCode == HttpStatusCode.Created, $"{kind}: {(int)response.StatusCode} {answer}");
        using var json = JsonDocument.Parse(answer);
        return json.RootElement.GetProperty("documentId").GetGuid();
    }

    private static async Task<Guid> CountAsync(SalesHarness company, Guid warehouse, Guid product) =>
        await CreatedAsync(company.Client, "/api/inventory/counts", Count(warehouse, product));

    /// <summary>Turns on receiving in two steps, which has no settings route yet.</summary>
    private async Task TwoStepAsync(SalesHarness company)
    {
        var saved = await company.PutJsonAsync("/api/inventory/settings", new { allowNegativeStock = false });
        Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(_harness.OwnerConnectionString, Ct);
        Assert.Equal(1, await TestDatabase.ExecuteAsync(
            owner,
            $"UPDATE inventory.settings SET require_transfer_receipt = true WHERE tenant_id = '{company.Tenant.Value}'",
            Ct));
    }

    /// <summary>The ids of one page of documents or movements, and where the next one starts.</summary>
    private static async Task<(List<Guid> Ids, Guid? Next)> PageAsync(HttpClient browser, string path)
    {
        var page = await browser.GetFromJsonAsync<JsonElement>(path, Ct);
        List<Guid> ids = [.. page.GetProperty("items").EnumerateArray().Select(item => item.GetProperty("id").GetGuid())];
        var next = page.TryGetProperty("nextCursor", out var cursor) && cursor.ValueKind == JsonValueKind.String ? cursor.GetGuid() : (Guid?)null;
        return (ids, next);
    }
}
