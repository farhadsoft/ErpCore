using System.Data.Common;
using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ErpCore.Infrastructure.Tenancy;
using ErpCore.IntegrationTests.Auth;
using ErpCore.Modules.Inventory.Application;
using ErpCore.Modules.Inventory.Contracts;
using ErpCore.Modules.Inventory.Infrastructure;
using ErpCore.SharedKernel;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Wolverine.Tracking;

namespace ErpCore.IntegrationTests.Inventory;

/// <summary>
/// The stock flow through the API: a receipt at a unit cost, an issue at the moving average, a transfer that carries the cost, a count
/// that posts one adjustment per difference, the negative-stock setting, and the row-level policy on the balances.
///
/// The host is shared by the class, but every Fact opens its own company: the Facts create the warehouses MAIN and SECOND and
/// the products P-1… and one changes the negative-stock setting, so a shared company would collide on unique codes and leak settings
/// between Facts.
/// </summary>
public sealed class StockPostingTests(PostgresFixture postgres, SharedHost host) : IAsyncLifetime, IClassFixture<SharedHost>, IClassFixture<PostgresFixture>
{
    private BffHarness _harness = null!;

    private HttpClient _client = null!;

    private TenantId _tenant;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _harness = await host.EnsureStartedAsync(postgres);
        var company = await host.OpenCompanyAsync("stock");
        _client = company.Browser;
        _tenant = company.Tenant;
    }

    public ValueTask DisposeAsync()
    {
        // The host belongs to the class, not to this Fact; only the company's browser is ours.
        _client.Dispose();
        return ValueTask.CompletedTask;
    }

    [Fact]
    public async Task A_receipt_then_an_issue_leaves_the_remaining_quantity_and_cost()
    {
        var warehouse = await CreateWarehouseAsync("MAIN");
        var product = await CreateProductAsync("P-1");

        Assert.Equal(HttpStatusCode.Created, (await ReceiveAsync(warehouse, product, 10m, 10.00m)).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await IssueAsync(warehouse, product, 3m)).StatusCode);

        var balance = await BalanceAsync(warehouse, product);
        Assert.Equal(7m, Amount(balance.GetProperty("quantity")));
        Assert.Equal(70.00m, Amount(balance.GetProperty("totalCost")));

        // Each movement is one row, and the list is the record of both.
        var movements = await _client.GetFromJsonAsync<JsonElement>($"/api/inventory/movements?productId={product}", Ct);
        Assert.Equal(2, movements.GetProperty("items").EnumerateArray().Count());
    }

    [Fact]
    public async Task An_issue_beyond_the_stock_is_refused_and_changes_nothing()
    {
        var warehouse = await CreateWarehouseAsync("MAIN");
        var product = await CreateProductAsync("P-1");
        Assert.Equal(HttpStatusCode.Created, (await ReceiveAsync(warehouse, product, 1m, 10.00m)).StatusCode);

        var response = await IssueAsync(warehouse, product, 2m);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        using var problem = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct));
        Assert.Equal("inventory.insufficient_stock", problem.RootElement.GetProperty("code").GetString());
        Assert.Equal(1m, Amount((await BalanceAsync(warehouse, product)).GetProperty("quantity")));
    }

    [Fact]
    public async Task A_refused_issue_names_the_product_by_code_and_name_and_never_by_its_id()
    {
        var warehouse = await CreateWarehouseAsync("MAIN");
        var product = await CreateProductAsync(_client, "P-271", "Ələsgər qozu");
        Assert.Equal(HttpStatusCode.Created, (await ReceiveAsync(warehouse, product, 1.5m, 10.00m)).StatusCode);

        var response = await IssueAsync(warehouse, product, 2m);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync(Ct);
        using var problem = JsonDocument.Parse(body);
        var root = problem.RootElement;
        Assert.Equal("inventory.insufficient_stock", root.GetProperty("code").GetString());
        var title = root.GetProperty("title").GetString()!;
        Assert.Contains("P-271", title, StringComparison.Ordinal);
        Assert.Contains("Ələsgər qozu", title, StringComparison.Ordinal);
        Assert.DoesNotContain(product.ToString(), title, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Only 1.5 ", title, StringComparison.Ordinal);
        Assert.Equal("P-271", root.GetProperty("productCode").GetString());
        Assert.Equal("Ələsgər qozu", root.GetProperty("productName").GetString());
        Assert.Equal(product, root.GetProperty("productId").GetGuid());
        Assert.Equal("1.5", root.GetProperty("available").GetString());
        Assert.Equal("2", root.GetProperty("requested").GetString());
    }

    [Fact]
    public async Task A_refused_issue_names_every_short_line_and_points_at_each()
    {
        var warehouse = await CreateWarehouseAsync("MAIN");
        var first = await CreateProductAsync(_client, "P-1", "First");
        var enough = await CreateProductAsync(_client, "P-2", "Enough");
        var last = await CreateProductAsync(_client, "P-3", "Last");
        Assert.Equal(HttpStatusCode.Created, (await ReceiveAsync(warehouse, enough, 5m, 10.00m)).StatusCode);

        var response = await PostAsync("/api/inventory/issues", new
        {
            warehouseId = warehouse,
            lines = new[]
            {
                new { productId = first, quantity = "1" },
                new { productId = enough, quantity = "2" },
                new { productId = last, quantity = "3" },
            },
        });

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        using var problem = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct));
        var root = problem.RootElement;
        Assert.Equal("inventory.insufficient_stock", root.GetProperty("code").GetString());
        Assert.Equal(
            ["/lines/0/quantity", "/lines/2/quantity"],
            root.GetProperty("errors").EnumerateObject().Select(field => field.Name));
        Assert.Equal(
            [(0, "P-1", "1"), (2, "P-3", "3")],
            root.GetProperty("shortages").EnumerateArray().Select(shortage => (
                shortage.GetProperty("line").GetInt32(),
                shortage.GetProperty("productCode").GetString()!,
                shortage.GetProperty("requested").GetString()!)));
        Assert.Equal(5m, Amount((await BalanceAsync(warehouse, enough)).GetProperty("quantity")));
    }

    [Fact]
    public async Task A_refused_issue_never_shows_another_companys_product_name()
    {
        var outsider = await host.OpenCompanyAsync("stock-outsider");
        using var outsiderClient = outsider.Browser;
        var foreign = await CreateProductAsync(outsiderClient, "P-271", "Outsider secret walnut");
        var warehouse = await CreateWarehouseAsync("MAIN");
        var product = await CreateProductAsync(_client, "P-271", "Own walnut");

        var shortOfOwn = await IssueAsync(warehouse, product, 1m);
        var foreignId = await IssueAsync(warehouse, foreign, 1m);

        Assert.Equal(HttpStatusCode.Conflict, shortOfOwn.StatusCode);
        var ownBody = await shortOfOwn.Content.ReadAsStringAsync(Ct);
        Assert.Contains("Own walnut", ownBody, StringComparison.Ordinal);
        Assert.DoesNotContain("Outsider secret walnut", ownBody, StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.NotFound, foreignId.StatusCode);
        Assert.DoesNotContain("Outsider secret walnut", await foreignId.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_service_product_cannot_be_stocked()
    {
        var warehouse = await CreateWarehouseAsync("MAIN");
        var service = await CreateProductAsync("S-1", kind: "service");

        var response = await ReceiveAsync(warehouse, service, 1m, 10.00m);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        using var problem = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct));
        Assert.Equal("inventory.product_not_stocked", problem.RootElement.GetProperty("code").GetString());
    }

    [Fact]
    public async Task A_quantity_or_cost_finer_than_four_decimals_is_refused_on_every_kind()
    {
        var source = await CreateWarehouseAsync("MAIN");
        var target = await CreateWarehouseAsync("SECOND");
        var product = await CreateProductAsync("P-1");
        Assert.Equal(HttpStatusCode.Created, (await ReceiveAsync(source, product, 1m, 10.00m)).StatusCode);

        var refusals = new (HttpResponseMessage Response, string Field)[]
        {
            (await ReceiveAsync(source, product, 0.00001m, 10.00m), "/lines/0/quantity"),
            (await ReceiveAsync(source, product, 1m, 0.00001m), "/lines/0/unitCost"),
            (await IssueAsync(source, product, 0.00001m), "/lines/0/quantity"),
            (await PostAsync(
                "/api/inventory/transfers",
                new { warehouseId = source, targetWarehouseId = target, lines = new[] { new { productId = product, quantity = "0.00001" } } }),
                "/lines/0/quantity"),
        };

        foreach (var (response, field) in refusals)
        {
            var body = await response.Content.ReadAsStringAsync(Ct);
            Assert.True(response.StatusCode == HttpStatusCode.BadRequest, $"{(int) response.StatusCode}: {body}");
            Assert.Contains("four decimal places", body, StringComparison.Ordinal);
            Assert.Contains(field, body, StringComparison.Ordinal);
        }

        Assert.Equal(1m, Amount((await BalanceAsync(source, product)).GetProperty("quantity")));
    }

    [Fact]
    public async Task A_transfer_moves_the_cost_to_the_other_warehouse()
    {
        var source = await CreateWarehouseAsync("MAIN");
        var target = await CreateWarehouseAsync("SECOND");
        var product = await CreateProductAsync("P-1");
        Assert.Equal(HttpStatusCode.Created, (await ReceiveAsync(source, product, 10m, 10.00m)).StatusCode);

        var moved = await PostAsync(
            "/api/inventory/transfers",
            new { warehouseId = source, targetWarehouseId = target, lines = new[] { new { productId = product, quantity = "4" } } });
        Assert.Equal(HttpStatusCode.Created, moved.StatusCode);

        var remaining = await BalanceAsync(source, product);
        Assert.Equal(6m, Amount(remaining.GetProperty("quantity")));
        Assert.Equal(60.00m, Amount(remaining.GetProperty("totalCost")));

        var received = await BalanceAsync(target, product);
        Assert.Equal(4m, Amount(received.GetProperty("quantity")));
        Assert.Equal(40.00m, Amount(received.GetProperty("totalCost")));
        Assert.Equal(10.0000m, Amount(received.GetProperty("averageCost")));
    }

    [Fact]
    public async Task The_negative_stock_setting_allows_an_issue_below_zero()
    {
        var warehouse = await CreateWarehouseAsync("MAIN");
        var product = await CreateProductAsync("P-1");

        Assert.Equal(HttpStatusCode.OK, (await PutAsync("/api/inventory/settings", new { allowNegativeStock = true })).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await ReceiveAsync(warehouse, product, 1m, 10.00m)).StatusCode);

        var response = await IssueAsync(warehouse, product, 2m);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Equal(-1m, Amount((await BalanceAsync(warehouse, product)).GetProperty("quantity")));
    }

    /// <summary>
    /// GH #32 item 11: the value of a balance below zero and after it is filled again. The receipt adds its own cost to what is there and
    /// revalues nothing, which is the behaviour the accountant has still to decide on (GH #986).
    /// </summary>
    [Fact]
    public async Task A_balance_below_zero_keeps_its_value_and_a_receipt_adds_its_own_cost_to_it()
    {
        var warehouse = await CreateWarehouseAsync("MAIN");
        var product = await CreateProductAsync("P-1");
        Assert.Equal(HttpStatusCode.OK, (await PutAsync("/api/inventory/settings", new { allowNegativeStock = true })).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await ReceiveAsync(warehouse, product, 1m, 10.00m)).StatusCode);

        Assert.Equal(HttpStatusCode.Created, (await IssueAsync(warehouse, product, 3m)).StatusCode);

        var below = await BalanceAsync(warehouse, product);
        Assert.Equal(-2m, Amount(below.GetProperty("quantity")));
        Assert.Equal(-20.00m, Amount(below.GetProperty("totalCost")));
        Assert.Equal(10.0000m, Amount(below.GetProperty("averageCost")));

        Assert.Equal(HttpStatusCode.Created, (await ReceiveAsync(warehouse, product, 5m, 12.00m)).StatusCode);

        var filled = await BalanceAsync(warehouse, product);
        Assert.Equal(3m, Amount(filled.GetProperty("quantity")));
        Assert.Equal(40.00m, Amount(filled.GetProperty("totalCost")));
        Assert.Equal(13.3333m, Amount(filled.GetProperty("averageCost")));
    }

    /// <summary>
    /// GH #32 item 7: two postings that name the same two products in opposite line order lock their balances in one order, so one waits
    /// for the other. The test holds both rows until both postings wait: taken in line order, each would then get one row and wait for
    /// the other's.
    /// </summary>
    [Fact]
    public async Task Two_issues_of_two_products_in_opposite_line_order_both_post()
    {
        var warehouse = await CreateWarehouseAsync("MAIN");
        var first = await CreateProductAsync("P-1");
        var second = await CreateProductAsync("P-2");
        foreach (var product in new[] { first, second })
        {
            Assert.Equal(HttpStatusCode.Created, (await ReceiveAsync(warehouse, product, 2m, 10.00m)).StatusCode);
        }

        Task<HttpResponseMessage> IssueBothAsync(params Guid[] products) => PostAsync(
            "/api/inventory/issues",
            new { warehouseId = warehouse, lines = products.Select(productId => new { productId, quantity = "1" }).ToArray() });

        await using var holder = await TestDatabase.OpenAppConnectionAsync(postgres.AppConnectionString, _tenant, Ct);
        await using var transaction = await holder.BeginTransactionAsync(Ct);
        await using (var take = new NpgsqlCommand(
            "SELECT id FROM inventory.stock_balances WHERE warehouse_id = @warehouse FOR UPDATE", holder, transaction))
        {
            take.Parameters.AddWithValue("warehouse", warehouse);
            await take.ExecuteNonQueryAsync(Ct);
        }

        var issues = new[] { IssueBothAsync(first, second), IssueBothAsync(second, first) };
        await WaitUntilWaitingForALockAsync(Task.WhenAny(issues), waiters: 2);
        await transaction.CommitAsync(Ct);

        foreach (var response in await Task.WhenAll(issues))
        {
            Assert.True(response.StatusCode == HttpStatusCode.Created, $"{(int)response.StatusCode} {await response.Content.ReadAsStringAsync(Ct)}");
        }

        Assert.Equal(0m, Amount((await BalanceAsync(warehouse, first)).GetProperty("quantity")));
        Assert.Equal(0m, Amount((await BalanceAsync(warehouse, second)).GetProperty("quantity")));
    }

    [Fact]
    public async Task A_count_posts_one_adjustment_per_difference()
    {
        var warehouse = await CreateWarehouseAsync("MAIN");
        var product = await CreateProductAsync("P-1");
        Assert.Equal(HttpStatusCode.Created, (await ReceiveAsync(warehouse, product, 10m, 10.00m)).StatusCode);

        var created = await PostAsync(
            "/api/inventory/counts",
            new { warehouseId = warehouse, lines = new[] { new { productId = product, countedQuantity = "7" } } });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var draft = await created.Content.ReadFromJsonAsync<JsonElement>(Ct);
        var countId = draft.GetProperty("id").GetGuid();
        Assert.Equal(7m, Amount(draft.GetProperty("lines").EnumerateArray().Single().GetProperty("countedQuantity")));

        var posted = await PostAsync($"/api/inventory/counts/{countId}/post", new { });
        Assert.Equal(HttpStatusCode.OK, posted.StatusCode);
        var count = await posted.Content.ReadFromJsonAsync<JsonElement>(Ct);
        Assert.Equal("posted", count.GetProperty("status").GetString());
        Assert.Equal(10m, Amount(count.GetProperty("lines").EnumerateArray().Single().GetProperty("expectedQuantity")));

        var balance = await BalanceAsync(warehouse, product);
        Assert.Equal(7m, Amount(balance.GetProperty("quantity")));
        Assert.Equal(70.00m, Amount(balance.GetProperty("totalCost")));

        // A posted count refuses a second edit and a second post.
        var edited = await PutAsync(
            $"/api/inventory/counts/{countId}/lines",
            new[] { new { productId = product, countedQuantity = "5" } });
        Assert.Equal(HttpStatusCode.Conflict, edited.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await PostAsync($"/api/inventory/counts/{countId}/post", new { })).StatusCode);
    }

    [Fact]
    public async Task A_count_names_each_product_once()
    {
        var warehouse = await CreateWarehouseAsync("MAIN");
        var product = await CreateProductAsync("P-1");
        Assert.Equal(HttpStatusCode.Created, (await ReceiveAsync(warehouse, product, 10m, 10.00m)).StatusCode);
        var twice = new[]
        {
            new { productId = product, countedQuantity = "7" },
            new { productId = product, countedQuantity = "7" },
        };

        // Both lines would be measured against the same expected quantity, and the second adjustment would take the stock below the count.
        var created = await PostAsync("/api/inventory/counts", new { warehouseId = warehouse, lines = twice });
        Assert.Equal(HttpStatusCode.BadRequest, created.StatusCode);
        using var problem = JsonDocument.Parse(await created.Content.ReadAsStringAsync(Ct));
        Assert.Equal("inventory.posting_invalid", problem.RootElement.GetProperty("code").GetString());
        Assert.True(problem.RootElement.GetProperty("errors").TryGetProperty("/lines/1/productId", out _));

        var draft = await PostAsync(
            "/api/inventory/counts",
            new { warehouseId = warehouse, lines = new[] { new { productId = product, countedQuantity = "7" } } });
        var countId = (await draft.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();

        var replaced = await PutAsync($"/api/inventory/counts/{countId}/lines", twice);
        Assert.Equal(HttpStatusCode.BadRequest, replaced.StatusCode);
    }

    [Fact]
    public async Task A_count_refuses_a_negative_counted_quantity_and_keeps_zero()
    {
        var warehouse = await CreateWarehouseAsync("MAIN");
        var product = await CreateProductAsync("P-1");
        Assert.Equal(HttpStatusCode.Created, (await ReceiveAsync(warehouse, product, 10m, 10.00m)).StatusCode);
        var negative = new[] { new { productId = product, countedQuantity = "-5" } };

        // A shelf holds no less than nothing: the line is refused where it is written, naming the field, not later at posting.
        var created = await PostAsync("/api/inventory/counts", new { warehouseId = warehouse, lines = negative });
        await AssertNegativeRefusedAsync(created);

        var draft = await PostAsync(
            "/api/inventory/counts",
            new { warehouseId = warehouse, lines = new[] { new { productId = product, countedQuantity = "0" } } });
        Assert.Equal(HttpStatusCode.Created, draft.StatusCode);
        var countId = (await draft.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();

        await AssertNegativeRefusedAsync(await PutAsync($"/api/inventory/counts/{countId}/lines", negative));
        var kept = await PutAsync($"/api/inventory/counts/{countId}/lines", new[] { new { productId = product, countedQuantity = "0" } });
        Assert.Equal(HttpStatusCode.OK, kept.StatusCode);
        Assert.Equal(0m, Amount((await kept.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("lines")[0].GetProperty("countedQuantity")));

        static async Task AssertNegativeRefusedAsync(HttpResponseMessage response)
        {
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            using var problem = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct));
            Assert.Equal("inventory.posting_invalid", problem.RootElement.GetProperty("code").GetString());
            Assert.True(problem.RootElement.GetProperty("errors").TryGetProperty("/lines/0/countedQuantity", out _));
        }
    }

    [Fact]
    public async Task A_movement_reaches_the_ledger_once_and_a_refused_posting_never_does()
    {
        var warehouse = await CreateWarehouseAsync("MAIN");
        var product = await CreateProductAsync("P-1");

        // Production routing is the assertion: the receipt's StockMoved reaches the ledger handler, which writes one entry. Its
        // session also proves the second window below records this type at all, so the empty assert there is not vacuous.
        HttpResponseMessage? received = null;
        var receipt = await _harness.TrackedAsync(async () => received = await PostAsync(
            "/api/inventory/receipts",
            new { warehouseId = warehouse, lines = new[] { new { productId = product, quantity = "10", unitCost = "10" } } }));
        Assert.Equal(HttpStatusCode.Created, received!.StatusCode);
        Assert.Single(receipt.Executed.MessagesOf<StockMoved>());
        Assert.Equal(1L, await LedgerInventoryEntriesAsync(expected: 1));

        // The refused issue publishes nothing, so no second entry appears (an 11 against a stock of 10). A tracked session proves
        // the absence; waiting ten seconds for an entry that must not come would prove nothing.
        HttpResponseMessage? refused = null;
        var tracked = await _harness.TrackedAsync(async () => refused = await PostAsync(
            "/api/inventory/issues",
            new { warehouseId = warehouse, lines = new[] { new { productId = product, quantity = "11" } } }));
        Assert.Equal(HttpStatusCode.Conflict, refused!.StatusCode);
        Assert.Empty(tracked.Sent.MessagesOf<StockMoved>());
        Assert.Empty(tracked.Executed.MessagesOf<StockMoved>());
        Assert.Equal(1L, await LedgerInventoryEntriesAsync(expected: 1));
    }

    /// <summary>
    /// GH #772: the web form posts under an <c>Idempotency-Key</c>, so the answer is rendered twice on the server (once into the key
    /// row, once for the client). Pins that the client still gets exactly one JSON document, a retry replays the same bytes and posts
    /// nothing, and the ledger writes one entry per priced receipt or issue and none, without a posting failure, for a receipt at
    /// cost 0 or a transfer (never posted: it nets to zero inside the one inventory account). The ledger rows are counted only after the tracked session ran the ledger handler
    /// for each of this document's movements, so a zero is a real zero and not an early return.
    /// </summary>
    [Theory]
    [InlineData("receipts", "0", 0L)]
    [InlineData("receipts", "2.5", 1L)]
    [InlineData("issues", null, 1L)]
    [InlineData("transfers", null, 0L)]
    public async Task A_keyed_posting_answers_one_document_and_replays_it(string route, string? unitCost, long entriesPerMovement)
    {
        var warehouse = await CreateWarehouseAsync("MAIN");
        var product = await CreateProductAsync("P-1");
        Guid? target = null;
        if (route == "transfers")
        {
            target = await CreateWarehouseAsync("SECOND");
        }

        if (route != "receipts")
        {
            Assert.Equal(HttpStatusCode.Created, (await ReceiveAsync(warehouse, product, 100m, 2.5m)).StatusCode);
        }

        object line = unitCost is null
            ? new { productId = product, quantity = "100" }
            : new { productId = product, quantity = "100", unitCost };
        var body = new
        {
            warehouseId = warehouse,
            targetWarehouseId = target,
            lines = new[] { line },
            sourceKey = $"web:{route}:{Guid.NewGuid()}",
        };
        var headers = new Dictionary<string, string> { ["Idempotency-Key"] = Guid.NewGuid().ToString() };
        var path = $"/api/inventory/{route}";

        HttpResponseMessage? first = null;
        var tracked = await _harness.TrackedAsync(async () => first = await BffHarness.PostJsonAsync(_client, path, body, headers));
        Assert.Equal(HttpStatusCode.Created, first!.StatusCode);
        var text = await first.Content.ReadAsStringAsync(Ct);

        // One document: a second answer written after the first would make this parse throw on the trailing content.
        var (document, movements) = OneDocument(text);
        Assert.Equal(route == "transfers" ? 2 : 1, movements.Count);
        Assert.All(movements, movement => Assert.Equal(100m, Math.Abs(movement.Quantity)));
        if (route == "transfers")
        {
            Assert.Equal(0m, movements.Sum(movement => movement.Quantity));
        }

        var cost = route == "receipts" ? decimal.Parse(unitCost!, CultureInfo.InvariantCulture) * 100m : 250m;
        Assert.All(movements, movement => Assert.Equal(cost, Math.Abs(movement.TotalCost)));

        // The retry the form makes after a lost answer replays the same bytes and posts nothing more.
        var replay = await BffHarness.PostJsonAsync(_client, path, body, headers);
        Assert.Equal(HttpStatusCode.Created, replay.StatusCode);
        Assert.Equal("true", replay.Headers.GetValues("Idempotent-Replay").Single());
        Assert.Equal(text, await replay.Content.ReadAsStringAsync(Ct));
        Assert.Equal((route == "receipts" ? 0 : 1) + movements.Count, await CommittedMovementsAsync(product));

        await AssertLedgerRanAsync(tracked, document, movements, entriesPerMovement);
    }

    /// <summary>
    /// GH #772, the count route: a keyed draft replays the same bytes, and posting it answers one JSON document whose adjustment
    /// reaches the ledger handler and writes one entry for the difference and no posting failure. The post
    /// route takes no key today, so it has no replay case.
    /// </summary>
    [Fact]
    public async Task A_count_post_answers_one_document()
    {
        var warehouse = await CreateWarehouseAsync("MAIN");
        var product = await CreateProductAsync("P-1");
        Assert.Equal(HttpStatusCode.Created, (await ReceiveAsync(warehouse, product, 10m, 2.5m)).StatusCode);

        var draftBody = new { warehouseId = warehouse, lines = new[] { new { productId = product, countedQuantity = "7" } } };
        var headers = new Dictionary<string, string> { ["Idempotency-Key"] = Guid.NewGuid().ToString() };
        var created = await BffHarness.PostJsonAsync(_client, "/api/inventory/counts", draftBody, headers);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var draftText = await created.Content.ReadAsStringAsync(Ct);
        Guid count;
        using (var draft = JsonDocument.Parse(draftText))
        {
            count = draft.RootElement.GetProperty("id").GetGuid();
        }

        var replay = await BffHarness.PostJsonAsync(_client, "/api/inventory/counts", draftBody, headers);
        Assert.Equal(HttpStatusCode.Created, replay.StatusCode);
        Assert.Equal("true", replay.Headers.GetValues("Idempotent-Replay").Single());
        Assert.Equal(draftText, await replay.Content.ReadAsStringAsync(Ct));

        HttpResponseMessage? posted = null;
        var tracked = await _harness.TrackedAsync(async () =>
            posted = await PostAsync($"/api/inventory/counts/{count}/post", new { }));
        Assert.Equal(HttpStatusCode.OK, posted!.StatusCode);
        Guid document;
        using (var answer = JsonDocument.Parse(await posted.Content.ReadAsStringAsync(Ct)))
        {
            Assert.Equal("posted", answer.RootElement.GetProperty("status").GetString());
            document = answer.RootElement.GetProperty("documentId").GetGuid();
        }

        var adjustment = Assert.Single(tracked.Executed.MessagesOf<StockMoved>(), moved => moved.DocumentId == document);
        Assert.Equal(-3m, adjustment.Quantity);
        await AssertLedgerRanAsync(tracked, document, [(adjustment.MovementId, adjustment.Quantity, 0m)], entriesPerMovement: 1);

        // Three short at the average cost of 2.5: the loss is debited and inventory credited (the PL template).
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        var lines = await TestDatabase.StringsAsync(
            owner,
            $"""
            SELECT l.account_code || '|' || (l.debit - l.credit)::numeric(18,2)::text
              FROM ledger.journal_entries e JOIN ledger.journal_lines l ON l.entry_id = e.id
             WHERE e.tenant_id = '{_tenant.Value}' AND e.source_event_id = '{adjustment.MovementId}'
             ORDER BY l.account_code
            """,
            Ct);
        Assert.Equal(["330|-7.50", "761|7.50"], lines);
    }

    private static (Guid Document, List<(Guid Id, decimal Quantity, decimal TotalCost)> Movements) OneDocument(string text)
    {
        using var answer = JsonDocument.Parse(text);
        var document = answer.RootElement.GetProperty("documentId").GetGuid();
        Assert.NotEqual(Guid.Empty, document);
        var movements = answer.RootElement.GetProperty("movements").EnumerateArray()
            .Select(movement =>
            {
                Assert.Equal(document, movement.GetProperty("documentId").GetGuid());
                return (
                    movement.GetProperty("id").GetGuid(),
                    Amount(movement.GetProperty("quantity")),
                    Amount(movement.GetProperty("totalCost").GetProperty("amount")));
            })
            .ToList();
        return (document, movements);
    }

    /// <summary>
    /// Each of the document's movements was handled inside the tracked session (the host is shared, so only this document counts),
    /// and only then are its journal rows counted, by the movement id the ledger stores as <c>source_event_id</c>. No wait: the
    /// handler already ran, so the count is final.
    /// </summary>
    private async Task AssertLedgerRanAsync(
        ITrackedSession tracked,
        Guid document,
        List<(Guid Id, decimal Quantity, decimal TotalCost)> movements,
        long entriesPerMovement)
    {
        var handled = tracked.Executed.MessagesOf<StockMoved>().Where(moved => moved.DocumentId == document).Select(moved => moved.MovementId);
        Assert.Equal(movements.Select(movement => movement.Id).Order(), handled.Order());

        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        await using var entries = new NpgsqlCommand(
            "SELECT count(*) FROM ledger.journal_entries WHERE tenant_id = @tenant AND source_type = 'inventory.movement' AND source_event_id = ANY(@ids)",
            owner);
        entries.Parameters.AddWithValue("tenant", _tenant.Value);
        entries.Parameters.AddWithValue("ids", movements.Select(movement => movement.Id).ToArray());
        Assert.Equal(entriesPerMovement * movements.Count, (long)(await entries.ExecuteScalarAsync(Ct))!);

        await using var failures = new NpgsqlCommand("SELECT count(*) FROM ledger.posting_failures WHERE tenant_id = @tenant", owner);
        failures.Parameters.AddWithValue("tenant", _tenant.Value);
        Assert.Equal(0L, (long)(await failures.ExecuteScalarAsync(Ct))!);
    }

    /// <summary>
    /// The inventory entries the ledger handler wrote for this company once at least <paramref name="expected"/> exist. The caller
    /// asserts equality, so an extra entry fails the test instead of ending the wait.
    /// </summary>
    private Task<long> LedgerInventoryEntriesAsync(long expected) =>
        Eventually.UntilAsync(
            async ct =>
            {
                await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, ct);
                await using var command = new NpgsqlCommand(
                    "SELECT count(*) FROM ledger.journal_entries WHERE tenant_id = @tenant AND source_type = 'inventory.movement'",
                    owner);
                command.Parameters.AddWithValue("tenant", _tenant.Value);
                return (long)(await command.ExecuteScalarAsync(ct))!;
            },
            count => count >= expected,
            $"{expected} inventory journal entries",
            Ct,
            TestTimeouts.Scaled(TimeSpan.FromSeconds(10)),
            describe: count => $"count={count}");

    [Fact]
    public async Task Quantities_and_costs_are_decimal_strings_on_every_inventory_response()
    {
        var warehouse = await CreateWarehouseAsync("MAIN");
        var product = await CreateProductAsync("P-1");

        var posted = await ReceiveAsync(warehouse, product, 10m, 10.50m);
        Assert.Equal(HttpStatusCode.Created, posted.StatusCode);
        AssertMovement((await posted.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("movements").EnumerateArray().Single());

        var listed = await _client.GetFromJsonAsync<JsonElement>($"/api/inventory/movements?productId={product}", Ct);
        AssertMovement(listed.GetProperty("items").EnumerateArray().Single());

        var balance = await BalanceAsync(warehouse, product);
        Assert.Equal(10m, Amount(balance.GetProperty("quantity")));
        Assert.Equal(105.00m, Amount(balance.GetProperty("totalCost")));
        Assert.Equal(10.5000m, Amount(balance.GetProperty("averageCost")));
        Assert.Equal("PLN", balance.GetProperty("currency").GetString());
    }

    [Fact]
    public async Task An_amount_that_is_a_JSON_number_or_not_a_decimal_is_refused()
    {
        var warehouse = await CreateWarehouseAsync("MAIN");
        var product = await CreateProductAsync("P-1");

        // A JSON number may already have passed through a double on the sender's side, so an amount is only ever a string.
        var number = await PostAsync(
            "/api/inventory/receipts",
            new { warehouseId = warehouse, lines = new[] { new { productId = product, quantity = "1", unitCost = 10.5m } } });
        Assert.Equal(HttpStatusCode.BadRequest, number.StatusCode);

        var text = await PostAsync(
            "/api/inventory/receipts",
            new { warehouseId = warehouse, lines = new[] { new { productId = product, quantity = "1", unitCost = "ten" } } });
        Assert.Equal(HttpStatusCode.BadRequest, text.StatusCode);
        using var problem = JsonDocument.Parse(await text.Content.ReadAsStringAsync(Ct));
        Assert.Equal("inventory.posting_invalid", problem.RootElement.GetProperty("code").GetString());
        Assert.True(problem.RootElement.GetProperty("errors").TryGetProperty("/lines/0/unitCost", out _));

        Assert.Equal(0, await CommittedMovementsAsync(product));
    }

    [Theory]
    [InlineData("receipts")]
    [InlineData("issues")]
    [InlineData("transfers")]
    public async Task A_quantity_that_is_a_JSON_number_is_refused_and_nothing_moves(string route)
    {
        var warehouse = await CreateWarehouseAsync("MAIN");
        var target = await CreateWarehouseAsync("SECOND");
        var product = await CreateProductAsync("P-1");
        Assert.Equal(HttpStatusCode.Created, (await ReceiveAsync(warehouse, product, 10m, 2.00m)).StatusCode);
        var before = await CommittedMovementsAsync(product);

        Task<HttpResponseMessage> SendAsync(object quantity) => PostAsync($"/api/inventory/{route}", new
        {
            warehouseId = warehouse,
            targetWarehouseId = route == "transfers" ? target : (Guid?)null,
            lines = new[] { new { productId = product, quantity, unitCost = route == "receipts" ? "2.00" : null } },
        });

        Assert.Equal(HttpStatusCode.BadRequest, (await SendAsync(1)).StatusCode);
        Assert.Equal(before, await CommittedMovementsAsync(product));

        // The same body with the quantity as text posts, so the number is all that was refused.
        Assert.Equal(HttpStatusCode.Created, (await SendAsync("1")).StatusCode);
    }

    [Fact]
    public async Task A_counted_quantity_that_is_a_JSON_number_is_refused_and_the_count_keeps_its_lines()
    {
        var warehouse = await CreateWarehouseAsync("MAIN");
        var product = await CreateProductAsync("P-1");

        object[] Lines(object countedQuantity) => [new { productId = product, countedQuantity }];
        Task<HttpResponseMessage> CreateAsync(object countedQuantity) =>
            PostAsync("/api/inventory/counts", new { warehouseId = warehouse, lines = Lines(countedQuantity) });

        Assert.Equal(HttpStatusCode.BadRequest, (await CreateAsync(7)).StatusCode);

        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        Assert.Equal(0, await TestDatabase.CountAsync(owner, $"SELECT count(*) FROM inventory.stock_counts WHERE warehouse_id = '{warehouse}'", Ct));

        var created = await CreateAsync("7");
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        using var draft = JsonDocument.Parse(await created.Content.ReadAsStringAsync(Ct));
        var count = draft.RootElement.GetProperty("id").GetGuid();

        var replaced = await PutAsync($"/api/inventory/counts/{count}/lines", Lines(8));
        Assert.Equal(HttpStatusCode.BadRequest, replaced.StatusCode);
        Assert.Equal(
            1,
            await TestDatabase.CountAsync(
                owner, $"SELECT count(*) FROM inventory.stock_count_lines WHERE stock_count_id = '{count}' AND counted_quantity = 7", Ct));
    }

    [Fact]
    public async Task A_company_sees_its_own_balances_only()
    {
        var warehouse = await CreateWarehouseAsync("MAIN");
        var product = await CreateProductAsync("P-1");
        Assert.Equal(HttpStatusCode.Created, (await ReceiveAsync(warehouse, product, 10m, 10.00m)).StatusCode);

        await using var asTenant = await TestDatabase.OpenAppConnectionAsync(postgres.AppConnectionString, _tenant, Ct);
        Assert.Equal(1, await TestDatabase.CountAsync(asTenant, "SELECT count(*) FROM inventory.stock_balances", Ct));

        await using var asOther = await TestDatabase.OpenAppConnectionAsync(postgres.AppConnectionString, TenantId.New(), Ct);
        Assert.Equal(0, await TestDatabase.CountAsync(asOther, "SELECT count(*) FROM inventory.stock_balances", Ct));
    }

    [Fact]
    public async Task Posting_the_same_source_key_twice_records_it_once()
    {
        var warehouse = await CreateWarehouseAsync("MAIN");
        var product = await CreateProductAsync("P-1");
        var body = new
        {
            warehouseId = warehouse,
            sourceKey = "invoice-1",
            lines = new[] { new { productId = product, quantity = "10", unitCost = "10.00" } },
        };

        Assert.Equal(HttpStatusCode.Created, (await PostAsync("/api/inventory/receipts", body)).StatusCode);
        var repeated = await PostAsync("/api/inventory/receipts", body);

        Assert.Equal(HttpStatusCode.Conflict, repeated.StatusCode);
        using var problem = JsonDocument.Parse(await repeated.Content.ReadAsStringAsync(Ct));
        Assert.Equal("inventory.already_posted", problem.RootElement.GetProperty("code").GetString());
        Assert.Equal(10m, Amount((await BalanceAsync(warehouse, product)).GetProperty("quantity")));
        Assert.Equal(1, await CommittedMovementsAsync(product));
    }

    /// <summary>
    /// The ledger and the reconciliation leave a <c>sales:</c> movement to its invoice, so a typed key must never look like one
    /// (GH #772); an <c>inventory:</c> key would block the count it names. Each posting is valid but for its key: the same body posts
    /// under a key of its own.
    /// </summary>
    [Theory]
    [InlineData("receipts", "sales:x")]
    [InlineData("issues", "sales:x")]
    [InlineData("transfers", "sales:x")]
    [InlineData("receipts", "sales:invoice:0199c0de-0000-7000-8000-000000000001")]
    [InlineData("receipts", "inventory:x")]
    [InlineData("issues", "inventory:x")]
    [InlineData("transfers", "inventory:x")]
    [InlineData("receipts", "inventory:count:0199c0de-0000-7000-8000-000000000001")]
    public async Task A_public_route_refuses_a_reserved_source_key(string route, string sourceKey)
    {
        var warehouse = await CreateWarehouseAsync("MAIN");
        var target = await CreateWarehouseAsync("SECOND");
        var product = await CreateProductAsync("P-1");
        Assert.Equal(HttpStatusCode.Created, (await ReceiveAsync(warehouse, product, 10m, 2.00m)).StatusCode);
        var before = await CommittedMovementsAsync(product);

        Task<HttpResponseMessage> SendAsync(string key) => PostAsync($"/api/inventory/{route}", new
        {
            warehouseId = warehouse,
            targetWarehouseId = route == "transfers" ? target : (Guid?)null,
            lines = new[] { new { productId = product, quantity = "1", unitCost = route == "receipts" ? "2.00" : null } },
            sourceKey = key,
        });

        var refused = await SendAsync(sourceKey);

        Assert.Equal(HttpStatusCode.UnprocessableEntity, refused.StatusCode);
        using var problem = JsonDocument.Parse(await refused.Content.ReadAsStringAsync(Ct));
        Assert.Equal("inventory.source_key_reserved", problem.RootElement.GetProperty("code").GetString());
        Assert.True(problem.RootElement.GetProperty("errors").TryGetProperty("/sourceKey", out _));
        Assert.Equal(before, await CommittedMovementsAsync(product));

        Assert.Equal(HttpStatusCode.Created, (await SendAsync($"web:{sourceKey}")).StatusCode);
    }

    [Fact]
    public async Task A_posting_joins_the_callers_transaction_and_leaves_the_commit_to_it()
    {
        var warehouse = await CreateWarehouseAsync("MAIN");
        var product = await CreateProductAsync("P-1");

        await using (var rolledBack = await OpenCallerAsync())
        {
            var posted = await rolledBack.PostAsync(Receipt(warehouse, product, 10m, 10.00m, "doc-1"), Ct);
            Assert.True(posted.IsSuccess, posted.Error?.Message);
            Assert.Single(posted.Value.Events);

            // The movement lives in the caller's transaction and nowhere else: no other connection sees it, and the caller's rollback
            // takes it back.
            Assert.Equal(1, await rolledBack.CountMovementsAsync(product));
            Assert.Equal(0, await CommittedMovementsAsync(product));
            await rolledBack.Transaction.RollbackAsync(Ct);
        }

        Assert.Equal(0, await CommittedMovementsAsync(product));

        // The rollback released the source key, and the same posting now commits with the caller.
        await using (var committed = await OpenCallerAsync())
        {
            var posted = await committed.PostAsync(Receipt(warehouse, product, 10m, 10.00m, "doc-1"), Ct);
            Assert.True(posted.IsSuccess, posted.Error?.Message);
            await committed.Transaction.CommitAsync(Ct);
        }

        Assert.Equal(1, await CommittedMovementsAsync(product));
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        Assert.Equal(
            1,
            await TestDatabase.CountAsync(
                owner,
                $"SELECT count(*) FROM inventory.stock_balances WHERE product_id = '{product}' AND quantity = 10 AND total_cost = 100",
                Ct));
    }

    [Fact]
    public async Task A_count_adjustment_through_the_stock_service_may_be_negative_but_not_zero()
    {
        var warehouse = await CreateWarehouseAsync("MAIN");
        var product = await CreateProductAsync("P-1");

        await using (var caller = await OpenCallerAsync())
        {
            Assert.True((await caller.PostAsync(Receipt(warehouse, product, 10m, 10.00m, null), Ct)).IsSuccess);

            var shortage = await caller.PostAsync(CountAdjustment(warehouse, product, -3m), Ct);
            Assert.True(shortage.IsSuccess, shortage.Error?.Message);

            // GH #26: zero still says nothing, and a negative quantity stays refused for every other kind.
            var zero = await caller.PostAsync(CountAdjustment(warehouse, product, 0m), Ct);
            Assert.Equal("inventory.posting_invalid", zero.Error?.Code);
            var issue = await caller.PostAsync(Issue(warehouse, (product, -1m)), Ct);
            Assert.Equal("inventory.posting_invalid", issue.Error?.Code);

            await caller.Transaction.CommitAsync(Ct);
        }

        var balance = await BalanceAsync(warehouse, product);
        Assert.Equal(7m, Amount(balance.GetProperty("quantity")));
        Assert.Equal(70.00m, Amount(balance.GetProperty("totalCost")));
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        Assert.Equal(
            1,
            await TestDatabase.CountAsync(
                owner,
                $"SELECT count(*) FROM inventory.stock_movements WHERE product_id = '{product}' AND kind = 'count_adjustment' AND quantity = -3 AND unit_cost = 10",
                Ct));
    }

    [Fact]
    public async Task A_count_adjustment_of_a_product_kept_by_its_characteristic_must_name_it()
    {
        var warehouse = await CreateWarehouseAsync("MAIN");
        var product = await CreateProductAsync("P-1");
        await using (var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct))
        {
            // What the settings screen and the product card will set (plan 58, PR C4).
            await TestDatabase.ExecuteAsync(
                owner,
                "INSERT INTO inventory.settings (id, tenant_id, allow_negative_stock, use_characteristics) "
                    + $"VALUES ('{Guid.CreateVersion7()}', '{_tenant.Value}', false, true) ON CONFLICT (tenant_id) DO UPDATE SET use_characteristics = true",
                Ct);
            await TestDatabase.ExecuteAsync(owner, $"UPDATE catalog.products SET has_characteristics = true WHERE id = '{product}'", Ct);
        }

        await using var caller = await OpenCallerAsync();
        var refused = await caller.PostAsync(CountAdjustment(warehouse, product, -3m), Ct);

        Assert.Equal("inventory.characteristic_required", refused.Error?.Code);

        // And nothing is counted up under a deactivated value by this way in either.
        var created = await BffHarness.PostJsonAsync(_client, $"/api/catalog/products/{product}/characteristics", new { value = "Old" });
        var value = (await created.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();
        await using (var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct))
        {
            await TestDatabase.ExecuteAsync(owner, $"UPDATE catalog.product_characteristics SET is_active = false WHERE id = '{value}'", Ct);
        }

        var inactive = await caller.PostAsync(
            CountAdjustment(warehouse, product, 2m) with { Lines = [new StockPostingLine(product, 2m, null, null, value)] },
            Ct);

        Assert.Equal("inventory.characteristic_inactive", inactive.Error?.Code);
    }

    [Fact]
    public async Task A_posting_that_loses_the_source_key_race_leaves_the_callers_transaction_usable()
    {
        var warehouse = await CreateWarehouseAsync("MAIN");
        var contested = await CreateProductAsync("P-1");
        var other = await CreateProductAsync("P-2");

        // The winner is a raw movement under the key, left uncommitted: it takes neither the source-key lock nor a balance row, so the
        // loser reaches its save and is refused there, on the caller's transaction.
        await using var winner = await UncommittedMovement.InsertAsync(
            postgres.MigrationsConnectionString, _tenant.Value, warehouse, contested, "race", Ct);
        await using var loser = await OpenCallerAsync();

        // The loser's own earlier work, in the same transaction: it has to survive losing the race.
        Assert.True((await loser.PostAsync(Receipt(warehouse, other, 1m, 5.00m, "other"), Ct)).IsSuccess);

        // The key is not committed yet, so the loser's "already posted?" check passes; its movement insert then waits on the
        // source-key index for the winner, and when the winner commits that insert is refused at the save.
        var racing = loser.PostAsync(Receipt(warehouse, contested, 10m, 10.00m, "race"), Ct);
        await WaitUntilWaitingForALockAsync(racing);
        await winner.Transaction.CommitAsync(Ct);

        var lost = await racing;
        Assert.Equal("inventory.already_posted", lost.Error?.Code);

        // A transaction PostgreSQL aborted would turn this commit into a silent rollback and take the earlier work with it.
        await loser.Transaction.CommitAsync(Ct);
        Assert.Equal(1, await CommittedMovementsAsync(contested));
        Assert.Equal(1, await CommittedMovementsAsync(other));
    }

    [Fact]
    public async Task A_racing_posting_of_the_same_source_key_to_another_warehouse_is_refused()
    {
        // The unique index includes the warehouse, and the two postings lock different balance rows, so nothing but the source
        // key itself may make the second posting wait for the first.
        var first = await CreateWarehouseAsync("MAIN");
        var second = await CreateWarehouseAsync("SECOND");
        var product = await CreateProductAsync("P-1");

        await using var winner = await OpenCallerAsync();
        await using var loser = await OpenCallerAsync();

        Assert.True((await winner.PostAsync(Receipt(first, product, 10m, 10.00m, "race"), Ct)).IsSuccess);

        // The winner has not committed, so the loser's read-only check cannot see its rows: it has to wait on the source key, or it
        // posts the same key a second time.
        var racing = loser.PostAsync(Receipt(second, product, 10m, 10.00m, "race"), Ct);
        await WaitUntilWaitingOrDoneAsync(racing);
        await winner.Transaction.CommitAsync(Ct);

        var lost = await racing;
        Assert.Equal("inventory.already_posted", lost.Error?.Code);

        await loser.Transaction.CommitAsync(Ct);
        Assert.Equal(1, await CommittedMovementsAsync(product));
    }

    [Fact]
    public async Task A_posting_refused_for_stock_leaves_the_callers_earlier_work_and_no_balance_row()
    {
        var warehouse = await CreateWarehouseAsync("MAIN");
        var other = await CreateProductAsync("P-1");
        var empty = await CreateProductAsync("P-2");

        await using var caller = await OpenCallerAsync();

        // The caller's own earlier work, in the same transaction.
        Assert.True((await caller.PostAsync(Receipt(warehouse, other, 1m, 5.00m, "earlier"), Ct)).IsSuccess);

        // A product that was never in the warehouse: the posting is refused after it has made the balance row it locks.
        var refused = await caller.PostAsync(Issue(warehouse, (empty, 1m)), Ct);
        Assert.Equal("inventory.insufficient_stock", refused.Error?.Code);

        // The refusal takes back everything the posting did, its zero-row balance included, and nothing the caller did before it.
        await caller.Transaction.CommitAsync(Ct);
        Assert.Equal(1, await CommittedMovementsAsync(other));
        Assert.Equal(1, await CommittedBalancesAsync(other));
        Assert.Equal(0, await CommittedMovementsAsync(empty));
        Assert.Equal(0, await CommittedBalancesAsync(empty));
    }

    [Fact]
    public async Task A_posting_that_times_out_on_a_balance_lock_leaves_the_callers_transaction_usable()
    {
        var warehouse = await CreateWarehouseAsync("MAIN");
        var contested = await CreateProductAsync("P-1");
        var other = await CreateProductAsync("P-2");

        await using var holder = await OpenCallerAsync();
        await using var caller = await OpenCallerAsync();

        // The caller's own earlier work, in the same transaction.
        Assert.True((await caller.PostAsync(Receipt(warehouse, other, 1m, 5.00m, "earlier"), Ct)).IsSuccess);

        // Another transaction holds the contested balance row, and the caller will not wait for it for long.
        Assert.True((await holder.PostAsync(Receipt(warehouse, contested, 10m, 10.00m, "held"), Ct)).IsSuccess);
        await caller.ExecuteAsync("SET LOCAL lock_timeout = '500ms'");

        // A lock timeout is a fault, not a refusal: the service rolls back to the savepoint and rethrows (IStockService).
        var fault = await Assert.ThrowsAnyAsync<Exception>(
            async () => await caller.PostAsync(Receipt(warehouse, contested, 1m, 10.00m, "timed-out"), Ct));
        Assert.Equal(PostgresErrorCodes.LockNotAvailable, PostgresState(fault));
        await holder.Transaction.RollbackAsync(Ct);

        // ...and the caller's transaction is still usable: a transaction PostgreSQL aborted would turn this commit into a rollback.
        await caller.Transaction.CommitAsync(Ct);
        Assert.Equal(1, await CommittedMovementsAsync(other));
        Assert.Equal(0, await CommittedMovementsAsync(contested));
        Assert.Equal(0, await CommittedBalancesAsync(contested));
    }

    [Fact]
    public async Task A_posting_with_an_already_cancelled_token_leaves_the_callers_transaction_usable()
    {
        var warehouse = await CreateWarehouseAsync("MAIN");
        var earlier = await CreateProductAsync("P-1");
        var attempted = await CreateProductAsync("P-2");

        await using var caller = await OpenCallerAsync();
        Assert.True((await caller.PostAsync(Receipt(warehouse, earlier, 1m, 5.00m, "earlier"), Ct)).IsSuccess);

        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        await Assert.ThrowsAnyAsync<Exception>(
            async () => await caller.PostAsync(Receipt(warehouse, attempted, 1m, 10.00m, "cancelled"), cancelled.Token));

        await caller.Transaction.CommitAsync(Ct);
        Assert.Equal(1, await CommittedMovementsAsync(earlier));
        Assert.Equal(0, await CommittedMovementsAsync(attempted));
        Assert.Equal(0, await CommittedBalancesAsync(attempted));
    }

    [Fact]
    public async Task A_token_cancelled_after_the_save_leaves_the_callers_transaction_usable_and_no_rows()
    {
        var warehouse = await CreateWarehouseAsync("MAIN");
        var earlier = await CreateProductAsync("P-1");
        var attempted = await CreateProductAsync("P-2");

        // An app of its own, so the interceptor sits on no other test's context.
        var canceller = new ReleaseSavepointCanceller();
        await using var app = new BffHarness(postgres, configureServices: services =>
            services.ConfigureDbContext<InventoryDbContext>(options => options.AddInterceptors(canceller)));
        await app.InitializeAsync();

        await using var caller = await OpenCallerAsync(app: app);
        Assert.True((await caller.PostAsync(Receipt(warehouse, earlier, 1m, 5.00m, "earlier"), Ct)).IsSuccess);

        // Cancel when the posting savepoint is about to be released, so the release is what sees the cancelled token (F1 on 391af73).
        using var cancelled = new CancellationTokenSource();
        canceller.Arm(cancelled);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            async () => await caller.PostAsync(Receipt(warehouse, attempted, 1m, 10.00m, "after-save"), cancelled.Token));

        await caller.Transaction.CommitAsync(Ct);
        Assert.Equal(1, await CommittedMovementsAsync(earlier));
        Assert.Equal(0, await CommittedMovementsAsync(attempted));
        Assert.Equal(0, await CommittedBalancesAsync(attempted));
    }

    [Fact]
    public async Task A_refused_posting_releases_its_balance_locks()
    {
        var warehouse = await CreateWarehouseAsync("MAIN");
        var stocked = await CreateProductAsync("P-1");
        var empty = await CreateProductAsync("P-2");
        Assert.Equal(HttpStatusCode.Created, (await ReceiveAsync(warehouse, stocked, 5m, 10.00m)).StatusCode);

        await using var caller = await OpenCallerAsync();
        var refused = await caller.PostAsync(Issue(warehouse, (stocked, 1m), (empty, 1m)), Ct);
        Assert.Equal("inventory.insufficient_stock", refused.Error?.Code);

        // The first line's balance was locked under the savepoint; after the refusal a second connection must be able to take it
        // without waiting. NOWAIT plus a lock_timeout means this cannot hang if the lock is still held.
        await using var other = await TestDatabase.OpenAppConnectionAsync(postgres.AppConnectionString, _tenant, Ct);
        await using var transaction = await other.BeginTransactionAsync(Ct);
        await using (var timeout = new NpgsqlCommand("SET LOCAL lock_timeout = '500ms'", other, transaction))
        {
            await timeout.ExecuteNonQueryAsync(Ct);
        }
        await using var command = new NpgsqlCommand(
            "SELECT 1 FROM inventory.stock_balances WHERE warehouse_id = @warehouse AND product_id = @product FOR UPDATE NOWAIT",
            other,
            transaction);
        command.Parameters.AddWithValue("warehouse", warehouse);
        command.Parameters.AddWithValue("product", stocked);
        Assert.Equal(1, await command.ExecuteScalarAsync(Ct));
    }

    [Fact]
    public async Task A_failed_or_refused_posting_leaves_the_callers_tenant_settings_unchanged()
    {
        var warehouse = await CreateWarehouseAsync("MAIN");
        var earlier = await CreateProductAsync("P-1");
        var empty = await CreateProductAsync("P-2");
        var contested = await CreateProductAsync("P-3");
        var userId = Guid.CreateVersion7();

        await using var holder = await OpenCallerAsync();
        await using var caller = await OpenCallerAsync(userId);
        Assert.True((await caller.PostAsync(Receipt(warehouse, earlier, 1m, 5.00m, "earlier"), Ct)).IsSuccess);
        var tenantBefore = await caller.SettingAsync("app.tenant_id");
        var userBefore = await caller.SettingAsync("app.user_id");
        Assert.Equal(_tenant.Value.ToString(), tenantBefore);
        Assert.Equal(userId.ToString(), userBefore);

        var refused = await caller.PostAsync(Issue(warehouse, (empty, 1m)), Ct);
        Assert.Equal("inventory.insufficient_stock", refused.Error?.Code);
        Assert.Equal(tenantBefore, await caller.SettingAsync("app.tenant_id"));
        Assert.Equal(userBefore, await caller.SettingAsync("app.user_id"));

        Assert.True((await holder.PostAsync(Receipt(warehouse, contested, 10m, 10.00m, "held"), Ct)).IsSuccess);
        await caller.ExecuteAsync("SET LOCAL lock_timeout = '500ms'");
        await Assert.ThrowsAnyAsync<Exception>(
            async () => await caller.PostAsync(Receipt(warehouse, contested, 1m, 10.00m, "timed-out"), Ct));
        Assert.Equal(tenantBefore, await caller.SettingAsync("app.tenant_id"));
        Assert.Equal(userBefore, await caller.SettingAsync("app.user_id"));
    }

    [Fact]
    public async Task A_lock_timeout_on_an_existing_balance_row_is_a_rethrown_55P03()
    {
        var warehouse = await CreateWarehouseAsync("MAIN");
        var contested = await CreateProductAsync("P-1");
        var other = await CreateProductAsync("P-2");

        // The balance row is already committed, so the caller's placeholder INSERT will not wait; the FOR UPDATE will.
        Assert.Equal(HttpStatusCode.Created, (await ReceiveAsync(warehouse, contested, 10m, 10.00m)).StatusCode);

        await using var holder = await OpenCallerAsync();
        await using var caller = await OpenCallerAsync();
        Assert.True((await caller.PostAsync(Receipt(warehouse, other, 1m, 5.00m, "earlier"), Ct)).IsSuccess);
        Assert.True((await holder.PostAsync(Receipt(warehouse, contested, 1m, 10.00m, "held"), Ct)).IsSuccess);
        await caller.ExecuteAsync("SET LOCAL lock_timeout = '500ms'");

        var fault = await Assert.ThrowsAnyAsync<Exception>(
            async () => await caller.PostAsync(Receipt(warehouse, contested, 1m, 10.00m, "timed-out"), Ct));
        Assert.Equal(PostgresErrorCodes.LockNotAvailable, PostgresState(fault));

        await holder.Transaction.RollbackAsync(Ct);
        await caller.Transaction.CommitAsync(Ct);
        Assert.Equal(1, await CommittedMovementsAsync(other));
        Assert.Equal(1, await CommittedMovementsAsync(contested));
        Assert.Equal(10m, Amount((await BalanceAsync(warehouse, contested)).GetProperty("quantity")));
    }

    [Fact]
    public async Task Two_failed_postings_then_a_successful_one_in_the_same_caller_transaction()
    {
        var warehouse = await CreateWarehouseAsync("MAIN");
        var stocked = await CreateProductAsync("P-1");
        var emptyFirst = await CreateProductAsync("P-2");
        var emptySecond = await CreateProductAsync("P-3");
        Assert.Equal(HttpStatusCode.Created, (await ReceiveAsync(warehouse, stocked, 5m, 10.00m)).StatusCode);

        await using var caller = await OpenCallerAsync();
        Assert.True((await caller.PostAsync(Receipt(warehouse, stocked, 1m, 10.00m, "earlier"), Ct)).IsSuccess);
        Assert.Equal("inventory.insufficient_stock", (await caller.PostAsync(Issue(warehouse, (emptyFirst, 1m)), Ct)).Error?.Code);
        Assert.Equal("inventory.insufficient_stock", (await caller.PostAsync(Issue(warehouse, (emptySecond, 1m)), Ct)).Error?.Code);
        Assert.True((await caller.PostAsync(Issue(warehouse, (stocked, 2m)), Ct)).IsSuccess);

        await caller.Transaction.CommitAsync(Ct);
        Assert.Equal(4m, Amount((await BalanceAsync(warehouse, stocked)).GetProperty("quantity")));
        Assert.Equal(0, await CommittedBalancesAsync(emptyFirst));
        Assert.Equal(0, await CommittedBalancesAsync(emptySecond));
        Assert.Equal(0, await CommittedMovementsAsync(emptyFirst));
        Assert.Equal(0, await CommittedMovementsAsync(emptySecond));
    }

    [Fact]
    public async Task Cancelling_a_posting_waiting_on_a_balance_lock_leaves_the_same_transaction_usable()
    {
        var warehouse = await CreateWarehouseAsync("MAIN");
        var contested = await CreateProductAsync("P-1");
        var other = await CreateProductAsync("P-2");
        Assert.Equal(HttpStatusCode.Created, (await ReceiveAsync(warehouse, contested, 10m, 10.00m)).StatusCode);

        await using var holder = await OpenCallerAsync();
        await using var caller = await OpenCallerAsync();
        Assert.True((await caller.PostAsync(Receipt(warehouse, other, 1m, 5.00m, "earlier"), Ct)).IsSuccess);
        Assert.True((await holder.PostAsync(Receipt(warehouse, contested, 1m, 10.00m, "held"), Ct)).IsSuccess);

        using var cancelled = new CancellationTokenSource();
        var posting = caller.PostAsync(Receipt(warehouse, contested, 1m, 10.00m, "cancelled"), cancelled.Token);
        await WaitUntilBlockedByAsync(posting, holder.Connection);
        cancelled.Cancel();

        var fault = await Assert.ThrowsAnyAsync<Exception>(async () => await posting);
        Assert.True(
            fault is OperationCanceledException || PostgresState(fault) == PostgresErrorCodes.QueryCanceled,
            $"Expected a cancellation, got {fault.GetType().Name} ({PostgresState(fault)}): {fault.Message}");

        await holder.Transaction.RollbackAsync(Ct);

        // The same caller transaction goes on: a rollback that used the cancelled token would leave it aborted.
        Assert.True((await caller.PostAsync(Receipt(warehouse, contested, 1m, 10.00m, "retry"), Ct)).IsSuccess);
        await caller.Transaction.CommitAsync(Ct);
        Assert.Equal(1, await CommittedMovementsAsync(other));
        // Seed receipt (10) already committed; the retry adds the second movement (11 total).
        Assert.Equal(2, await CommittedMovementsAsync(contested));
        Assert.Equal(11m, Amount((await BalanceAsync(warehouse, contested)).GetProperty("quantity")));
    }

    [Fact]
    public async Task A_refused_posting_leaves_nothing_behind_for_the_next_one_in_the_scope()
    {
        var warehouse = await CreateWarehouseAsync("MAIN");
        var stocked = await CreateProductAsync("P-1");
        var empty = await CreateProductAsync("P-2");
        Assert.Equal(HttpStatusCode.Created, (await ReceiveAsync(warehouse, stocked, 5m, 10.00m)).StatusCode);

        await using var scope = _harness.Factory.Services.CreateAsyncScope();
        var tenantContext = scope.ServiceProvider.GetRequiredService<TenantContext>();
        tenantContext.Current = _tenant;
        tenantContext.UserId = Guid.CreateVersion7();
        var stock = scope.ServiceProvider.GetRequiredService<IStockService>();

        // The first line is costed and tracked before the second one is refused.
        var refused = await stock.PostAsync(Issue(warehouse, (stocked, 1m), (empty, 1m)), null, Ct);
        Assert.Equal("inventory.insufficient_stock", refused.Error?.Code);

        // A job that posts one document after another in a scope retries: the unit is recorded once, not once for each attempt.
        var retried = await stock.PostAsync(Issue(warehouse, (stocked, 1m)), null, Ct);
        Assert.True(retried.IsSuccess, retried.Error?.Message);

        Assert.Equal(2, await CommittedMovementsAsync(stocked));
        Assert.Equal(4m, Amount((await BalanceAsync(warehouse, stocked)).GetProperty("quantity")));
    }

    [Fact]
    public async Task A_service_owned_posting_that_faults_at_the_save_leaves_nothing_for_a_retry_on_the_same_scope()
    {
        var warehouse = await CreateWarehouseAsync("MAIN");
        var product = await CreateProductAsync("P-1");

        await using var scope = _harness.Factory.Services.CreateAsyncScope();
        var tenantContext = scope.ServiceProvider.GetRequiredService<TenantContext>();
        tenantContext.Current = _tenant;
        tenantContext.UserId = Guid.CreateVersion7();
        var stock = scope.ServiceProvider.GetRequiredService<IStockService>();

        // GH #38: the movement and the balance are tracked when the save is cancelled, a fault rather than a refusal.
        using var cancelled = new CancellationTokenSource();
        using (SaveChangesCanceller.Arm(scope.ServiceProvider.GetRequiredService<InventoryDbContext>(), cancelled))
        {
            await Assert.ThrowsAnyAsync<OperationCanceledException>(
                async () => await stock.PostAsync(Receipt(warehouse, product, 5m, 10.00m, "faulted"), null, cancelled.Token));
        }

        var retried = await stock.PostAsync(Receipt(warehouse, product, 1m, 10.00m, "retried"), null, Ct);
        Assert.True(retried.IsSuccess, retried.Error?.Message);

        Assert.Equal(1, await CommittedMovementsAsync(product));
        Assert.Equal(1m, Amount((await BalanceAsync(warehouse, product)).GetProperty("quantity")));
    }

    [Fact]
    public async Task A_count_posting_that_faults_at_the_save_can_be_posted_again_on_the_same_scope()
    {
        var warehouse = await CreateWarehouseAsync("MAIN");
        var product = await CreateProductAsync("P-1");
        Assert.Equal(HttpStatusCode.Created, (await ReceiveAsync(warehouse, product, 5m, 10.00m)).StatusCode);
        var created = await PostAsync(
            "/api/inventory/counts",
            new { warehouseId = warehouse, lines = new[] { new { productId = product, countedQuantity = "7" } } });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var countId = (await created.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();

        // The scope's user is no login, so the employee is named; the default (the user's own) is covered by EmployeeOnDocumentTests.
        var employeeResponse = await PostAsync("/api/identity/employees", new { name = "Counter" });
        Assert.Equal(HttpStatusCode.Created, employeeResponse.StatusCode);
        var employee = (await employeeResponse.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();

        await using var scope = _harness.Factory.Services.CreateAsyncScope();
        var tenantContext = scope.ServiceProvider.GetRequiredService<TenantContext>();
        tenantContext.Current = _tenant;
        tenantContext.UserId = Guid.CreateVersion7();
        var inventory = scope.ServiceProvider.GetRequiredService<IInventoryService>();

        // GH #38: the count is tracked as posted, with its adjustment, when the save is cancelled.
        using var cancelled = new CancellationTokenSource();
        using (SaveChangesCanceller.Arm(scope.ServiceProvider.GetRequiredService<InventoryDbContext>(), cancelled))
        {
            await Assert.ThrowsAnyAsync<OperationCanceledException>(
                async () => await inventory.PostCountAsync(countId, employee, null, cancelled.Token));
        }

        // The retry reads the count as stored, a draft, and posts one adjustment.
        var retried = await inventory.PostCountAsync(countId, employee, null, Ct);
        Assert.True(retried.IsSuccess, retried.Error?.Message);
        Assert.Equal(2, await CommittedMovementsAsync(product));
        Assert.Equal(7m, Amount((await BalanceAsync(warehouse, product)).GetProperty("quantity")));
    }

    [Fact]
    public async Task The_scope_keeps_working_after_a_caller_has_closed_its_connection()
    {
        var warehouse = await CreateWarehouseAsync("MAIN");
        var product = await CreateProductAsync("P-1");

        await using var scope = _harness.Factory.Services.CreateAsyncScope();
        var tenantContext = scope.ServiceProvider.GetRequiredService<TenantContext>();
        tenantContext.Current = _tenant;
        tenantContext.UserId = Guid.CreateVersion7();
        var stock = scope.ServiceProvider.GetRequiredService<IStockService>();

        // Two callers, one after the other, each with a connection of its own that is gone before the next one starts.
        foreach (var key in new[] { "first", "second" })
        {
            await using var connection = await TestDatabase.OpenAppConnectionAsync(postgres.AppConnectionString, _tenant, Ct);
            await using var transaction = await connection.BeginTransactionAsync(Ct);
            var joined = await stock.PostAsync(Receipt(warehouse, product, 1m, 10.00m, key), transaction, Ct);
            Assert.True(joined.IsSuccess, joined.Error?.Message);
            await transaction.CommitAsync(Ct);
        }

        // What the scope does next must not touch those connections: a read, then a posting that owns its transaction.
        var balance = await scope.ServiceProvider.GetRequiredService<IStockQuery>().GetBalanceAsync(warehouse, product, Ct);
        Assert.Equal(2m, balance.Quantity);
        var owned = await stock.PostAsync(Receipt(warehouse, product, 1m, 10.00m, "third"), null, Ct);
        Assert.True(owned.IsSuccess, owned.Error?.Message);
        Assert.Equal(3, await CommittedMovementsAsync(product));
    }

    private async Task<Guid> CreateWarehouseAsync(string code)
    {
        var response = await PostAsync(
            "/api/inventory/warehouses",
            new { code, name = $"Warehouse {code}", isActive = true });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();
    }

    private Task<Guid> CreateProductAsync(string code, string kind = "goods") => CreateProductAsync(_client, code, "Widget", kind);

    private static async Task<Guid> CreateProductAsync(HttpClient client, string code, string name, string kind = "goods")
    {
        var response = await BffHarness.PostJsonAsync(
            client,
            "/api/metadata/records/product",
            new
            {
                data = new Dictionary<string, object?>
                {
                    ["code"] = code,
                    ["name"] = name,
                    ["kind"] = kind,
                    ["unit"] = "C62",
                    ["vatRate"] = "23",
                    ["isActive"] = true,
                },
            });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();
    }

    private Task<HttpResponseMessage> PostAsync(string path, object body) => BffHarness.PostJsonAsync(_client, path, body);

    private Task<HttpResponseMessage> PutAsync(string path, object body) => BffHarness.PutJsonAsync(_client, path, body);

    [Fact]
    public async Task A_source_key_longer_than_its_column_is_refused_and_one_that_fits_posts()
    {
        var warehouse = await CreateWarehouseAsync("MAIN");
        var product = await CreateProductAsync("P-1");

        var refused = await KeyedReceiptAsync(warehouse, product, new string('k', 101));
        await AssertLimitAsync(refused, "/sourceKey", "source_key_length", "100");

        Assert.Equal(HttpStatusCode.Created, (await KeyedReceiptAsync(warehouse, product, new string('k', 100))).StatusCode);
    }

    [Fact]
    public async Task A_quantity_or_cost_beyond_its_column_is_refused_and_the_largest_that_fits_posts()
    {
        var warehouse = await CreateWarehouseAsync("MAIN");
        var product = await CreateProductAsync("P-1");

        await AssertLimitAsync(await ReceiveTextAsync(warehouse, product, "100000000000000", "1"), "/lines/0/quantity", "amount_range", "99999999999999.9999");
        await AssertLimitAsync(await ReceiveTextAsync(warehouse, product, "1", "100000000000000"), "/lines/0/unitCost", "amount_range", "99999999999999.9999");
        await AssertLimitAsync(await ReceiveTextAsync(warehouse, product, "1000000000", "1000000000"), "/lines/0/unitCost", "amount_range", "9999999999999999.99");
        await AssertLimitAsync(await IssueTextAsync(warehouse, product, "100000000000000"), "/lines/0/quantity", "amount_range", "99999999999999.9999");

        Assert.Equal(HttpStatusCode.Created, (await ReceiveTextAsync(warehouse, product, "99999999999999.9999", "0")).StatusCode);

        // The line fits its column, but the balance it lands on would not.
        await AssertLimitAsync(await ReceiveTextAsync(warehouse, product, "1", "1"), "/lines", "amount_range", "99999999999999.9999");

        var other = await CreateProductAsync("P-2");
        Assert.Equal(HttpStatusCode.Created, (await ReceiveTextAsync(warehouse, other, "1", "99999999999999.9999")).StatusCode);
    }

    [Fact]
    public async Task A_posting_of_more_than_500_lines_is_refused_before_anything_is_locked_and_500_post()
    {
        var warehouse = await CreateWarehouseAsync("MAIN");
        var product = await CreateProductAsync("P-1");

        var refused = await PostAsync(
            "/api/inventory/receipts",
            new { warehouseId = warehouse, lines = Enumerable.Repeat(new { productId = product, quantity = "1", unitCost = "1" }, 501).ToArray() });

        await AssertLimitAsync(refused, "/lines", "line_count", "500");
        var movements = await _client.GetFromJsonAsync<JsonElement>($"/api/inventory/movements?productId={product}", Ct);
        Assert.Empty(movements.GetProperty("items").EnumerateArray());

        // The bound itself is allowed: exactly 500 lines post. The tracked session waits until their 500 StockMoved are handled, so
        // none reaches the shared host's next test.
        HttpResponseMessage? atLimit = null;
        var handled = await _harness.TrackedAsync(async () => atLimit = await PostAsync(
            "/api/inventory/receipts",
            new { warehouseId = warehouse, lines = Enumerable.Repeat(new { productId = product, quantity = "1", unitCost = "1" }, 500).ToArray() }));
        Assert.Equal(HttpStatusCode.Created, atLimit!.StatusCode);
        Assert.Equal(500, handled.Executed.MessagesOf<StockMoved>().Count());
    }

    [Fact]
    public async Task A_count_beyond_its_column_or_over_500_lines_is_refused()
    {
        var warehouse = await CreateWarehouseAsync("MAIN");
        var product = await CreateProductAsync("P-1");

        var huge = await PostAsync(
            "/api/inventory/counts",
            new { warehouseId = warehouse, lines = new[] { new { productId = product, countedQuantity = "100000000000000" } } });
        await AssertLimitAsync(huge, "/lines/0/countedQuantity", "amount_range", "99999999999999.9999");

        var many = await PostAsync(
            "/api/inventory/counts",
            new
            {
                warehouseId = warehouse,
                lines = Enumerable.Range(0, 501).Select(_ => new { productId = Guid.NewGuid(), countedQuantity = "1" }).ToArray(),
            });
        await AssertLimitAsync(many, "/lines", "line_count", "500");
    }

    private static async Task AssertLimitAsync(HttpResponseMessage response, string pointer, string rule, string max)
    {
        var body = await response.Content.ReadAsStringAsync(Ct);
        Assert.True(response.StatusCode == HttpStatusCode.BadRequest, $"{(int) response.StatusCode}: {body}");
        using var problem = JsonDocument.Parse(body);
        Assert.Equal("inventory.posting_invalid", problem.RootElement.GetProperty("code").GetString());
        Assert.True(problem.RootElement.GetProperty("errors").TryGetProperty(pointer, out _), body);
        var limit = problem.RootElement.GetProperty("limit");
        Assert.Equal(rule, limit.GetProperty("rule").GetString());
        Assert.Equal(max, limit.GetProperty("max").GetString());
    }

    private Task<HttpResponseMessage> KeyedReceiptAsync(Guid warehouse, Guid product, string sourceKey) =>
        PostAsync(
            "/api/inventory/receipts",
            new { warehouseId = warehouse, sourceKey, lines = new[] { new { productId = product, quantity = "1", unitCost = "1" } } });

    private Task<HttpResponseMessage> ReceiveTextAsync(Guid warehouse, Guid product, string quantity, string unitCost) =>
        PostAsync("/api/inventory/receipts", new { warehouseId = warehouse, lines = new[] { new { productId = product, quantity, unitCost } } });

    private Task<HttpResponseMessage> IssueTextAsync(Guid warehouse, Guid product, string quantity) =>
        PostAsync("/api/inventory/issues", new { warehouseId = warehouse, lines = new[] { new { productId = product, quantity } } });

    private Task<HttpResponseMessage> ReceiveAsync(Guid warehouse, Guid product, decimal quantity, decimal unitCost) =>
        PostAsync(
            "/api/inventory/receipts",
            new { warehouseId = warehouse, lines = new[] { new { productId = product, quantity = Text(quantity), unitCost = Text(unitCost) } } });

    private Task<HttpResponseMessage> IssueAsync(Guid warehouse, Guid product, decimal quantity) =>
        PostAsync(
            "/api/inventory/issues",
            new { warehouseId = warehouse, lines = new[] { new { productId = product, quantity = Text(quantity) } } });

    /// <summary>An amount on the wire is a decimal string, never a JSON number: reading it as anything else fails the test.</summary>
    internal static decimal Amount(JsonElement element)
    {
        Assert.Equal(JsonValueKind.String, element.ValueKind);
        return decimal.Parse(
            element.GetString()!,
            NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint,
            CultureInfo.InvariantCulture);
    }

    private static string Text(decimal value) => value.ToString(CultureInfo.InvariantCulture);

    private static void AssertMovement(JsonElement movement)
    {
        Assert.Equal(10m, Amount(movement.GetProperty("quantity")));
        Assert.Equal(10.50m, Amount(movement.GetProperty("unitCost")));
        Assert.Equal(105.00m, Amount(movement.GetProperty("totalCost").GetProperty("amount")));
        Assert.Equal("PLN", movement.GetProperty("totalCost").GetProperty("currency").GetString());
    }

    /// <summary>Balance rows that are committed for a product, in any warehouse, counted as the table owner.</summary>
    private async Task<long> CommittedBalancesAsync(Guid product)
    {
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        return await TestDatabase.CountAsync(owner, $"SELECT count(*) FROM inventory.stock_balances WHERE product_id = '{product}'", Ct);
    }

    /// <summary>Movement rows that are committed for a product, counted as the table owner so no tenant filter and no open transaction hides one.</summary>
    private async Task<long> CommittedMovementsAsync(Guid product)
    {
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        return await TestDatabase.CountAsync(owner, $"SELECT count(*) FROM inventory.stock_movements WHERE product_id = '{product}'", Ct);
    }

    private async Task<JsonElement> BalanceAsync(Guid warehouse, Guid product) =>
        await _client.GetFromJsonAsync<JsonElement>(
            $"/api/inventory/balances?warehouseId={warehouse}&productId={product}",
            Ct);

    private static StockPosting Receipt(Guid warehouse, Guid product, decimal quantity, decimal unitCost, string? sourceKey) =>
        new(StockMovementKinds.Receipt, warehouse, null, [new StockPostingLine(product, quantity, unitCost)], sourceKey);

    private static StockPosting CountAdjustment(Guid warehouse, Guid product, decimal quantity) =>
        new(StockMovementKinds.CountAdjustment, warehouse, null, [new StockPostingLine(product, quantity, null)], null);

    private static StockPosting Issue(Guid warehouse, params (Guid Product, decimal Quantity)[] lines) =>
        new(
            StockMovementKinds.Issue,
            warehouse,
            null,
            [.. lines.Select(line => new StockPostingLine(line.Product, line.Quantity, null))],
            null);

    /// <summary>
    /// Returns once some backend waits on a lock. A posting that ends first is awaited, so its own fault surfaces, and otherwise the
    /// bound names the broken premise.
    /// </summary>
    private async Task WaitUntilWaitingForALockAsync(Task posting, int waiters = 1)
    {
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        await Eventually.UntilAsync(
            async ct =>
            {
                if (posting.IsCompleted)
                {
                    await posting;
                    throw new TimeoutException("The second posting never waited for a lock the first one holds.");
                }

                return await TestDatabase.CountAsync(
                    owner,
                    "SELECT count(*) FROM pg_stat_activity WHERE datname = current_database() AND wait_event_type = 'Lock'",
                    ct);
            },
            waiting => waiting >= waiters,
            "a backend waiting on a lock another one holds",
            Ct,
            TestTimeouts.Scaled(TimeSpan.FromSeconds(10)),
            describe: waiting => $"waiting backends={waiting}");
    }

    /// <summary>
    /// Returns once some backend waits on a lock or the posting has ended. A posting that ends without waiting is left for the caller's
    /// assertions, so a missing wait shows up as the posting's own outcome rather than a timeout.
    /// </summary>
    private async Task WaitUntilWaitingOrDoneAsync(Task posting)
    {
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        await Eventually.UntilAsync(
            async ct => posting.IsCompleted
                ? 1L
                : await TestDatabase.CountAsync(
                    owner,
                    "SELECT count(*) FROM pg_stat_activity WHERE datname = current_database() AND wait_event_type = 'Lock'",
                    ct),
            waiting => waiting > 0,
            "a backend waiting on a lock held by the first posting, or the posting ended",
            Ct,
            TestTimeouts.Scaled(TimeSpan.FromSeconds(10)),
            describe: waiting => $"waiting backends={waiting}");
    }

    /// <summary>
    /// Returns once <paramref name="holder"/> blocks the posting's backend, via <c>pg_blocking_pids</c>. A posting that ends first is
    /// awaited, so its own fault surfaces instead of a bare timeout.
    /// </summary>
    private async Task WaitUntilBlockedByAsync(Task posting, NpgsqlConnection holder)
    {
        var holderPid = await BackendPidAsync(holder);
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        await Eventually.UntilAsync(
            async ct =>
            {
                if (posting.IsCompleted)
                {
                    await posting;
                    throw new TimeoutException("The posting finished without waiting for the holder's balance row.");
                }

                await using var command = new NpgsqlCommand(
                    """
                    SELECT a.pid
                    FROM pg_stat_activity a
                    WHERE a.datname = current_database()
                      AND a.pid <> @holder
                      AND @holder = ANY(pg_blocking_pids(a.pid))
                    LIMIT 1
                    """,
                    owner);
                command.Parameters.AddWithValue("holder", holderPid);
                return await command.ExecuteScalarAsync(ct);
            },
            pid => pid is not null,
            $"the posting blocked by backend {holderPid}",
            Ct,
            TestTimeouts.Scaled(TimeSpan.FromSeconds(10)));
    }

    private static async Task<int> BackendPidAsync(NpgsqlConnection connection)
    {
        await using var command = new NpgsqlCommand("SELECT pg_backend_pid()", connection);
        return await command.ExecuteScalarAsync(Ct) switch
        {
            int pid => pid,
            long pid => (int)pid,
            var other => throw new InvalidOperationException($"pg_backend_pid returned {other}"),
        };
    }

    /// <summary>The PostgreSQL sqlstate of <paramref name="exception"/> or one of its inner exceptions; otherwise null.</summary>
    private static string? PostgresState(Exception exception)
    {
        for (var current = exception; current is not null; current = current.InnerException)
        {
            if (current is PostgresException postgres)
            {
                return postgres.SqlState;
            }
        }

        return null;
    }

    /// <summary>
    /// Cancels <paramref name="source"/> once EF has finished a <c>SaveChanges</c>, so the next command (the savepoint release) is
    /// what sees the cancelled token.
    /// </summary>
    /// <summary>Cancels the token when the given context starts its first save, so that save fails with what it has tracked.</summary>
    internal sealed class SaveChangesCanceller : IDisposable, IObserver<DiagnosticListener>, IObserver<KeyValuePair<string, object?>>
    {
        private readonly object _context;

        private readonly CancellationTokenSource _source;

        private readonly IDisposable _listeners;

        private readonly List<IDisposable> _subscriptions = [];

        private bool _armed = true;

        public static SaveChangesCanceller Arm(object context, CancellationTokenSource source) => new(context, source);

        private SaveChangesCanceller(object context, CancellationTokenSource source)
        {
            _context = context;
            _source = source;
            _listeners = DiagnosticListener.AllListeners.Subscribe(this);
        }

        public void OnNext(DiagnosticListener listener)
        {
            if (listener.Name == "Microsoft.EntityFrameworkCore")
            {
                _subscriptions.Add(listener.Subscribe(this));
            }
        }

        public void OnNext(KeyValuePair<string, object?> ev)
        {
            if (_armed
                && ev.Key == "Microsoft.EntityFrameworkCore.Update.SaveChangesStarting"
                && ev.Value is DbContextEventData data
                && ReferenceEquals(data.Context, _context))
            {
                _armed = false;
                _source.Cancel();
            }
        }

        public void OnError(Exception error)
        {
        }

        public void OnCompleted()
        {
        }

        public void Dispose()
        {
            _armed = false;
            _listeners.Dispose();
            foreach (var subscription in _subscriptions)
            {
                subscription.Dispose();
            }
        }
    }

    /// <summary>
    /// Cancels as the posting savepoint is released and throws on the token that release was given. Left to the driver, the server can
    /// answer the RELEASE before the cancel reaches it. A release given no token goes through, and the test fails.
    /// </summary>
    private sealed class ReleaseSavepointCanceller : DbTransactionInterceptor, ISaveChangesInterceptor
    {
        private CancellationTokenSource? _source;

        private bool _insideSaveChanges;

        public void Arm(CancellationTokenSource source) => _source = source;

        public ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            _insideSaveChanges = true;
            return ValueTask.FromResult(result);
        }

        public ValueTask<int> SavedChangesAsync(
            SaveChangesCompletedEventData eventData, int result, CancellationToken cancellationToken = default)
        {
            _insideSaveChanges = false;
            return ValueTask.FromResult(result);
        }

        public override ValueTask<InterceptionResult> ReleasingSavepointAsync(
            DbTransaction transaction,
            TransactionEventData eventData,
            InterceptionResult result,
            CancellationToken cancellationToken = default)
        {
            // EF's auto-savepoints are released during SaveChanges; this is the posting savepoint after ExecuteAsync.
            if (!_insideSaveChanges && Interlocked.Exchange(ref _source, null) is { } source)
            {
                source.Cancel();
                cancellationToken.ThrowIfCancellationRequested();
            }

            return ValueTask.FromResult(result);
        }
    }

    private async Task<Caller> OpenCallerAsync(Guid? userId = null, BffHarness? app = null)
    {
        // A posting names its user now, so a caller scope without one is a fault: default to a fresh user.
        var user = userId ?? Guid.CreateVersion7();
        var scope = (app ?? _harness).Factory.Services.CreateAsyncScope();
        var tenantContext = scope.ServiceProvider.GetRequiredService<TenantContext>();
        tenantContext.Current = _tenant;
        tenantContext.UserId = user;
        var connection = await TestDatabase.OpenAppConnectionAsync(postgres.AppConnectionString, _tenant, Ct, user);
        return new Caller(scope, connection, await connection.BeginTransactionAsync(Ct));
    }

    private sealed class Caller(AsyncServiceScope scope, NpgsqlConnection connection, NpgsqlTransaction transaction) : IAsyncDisposable
    {
        public NpgsqlConnection Connection => connection;

        public NpgsqlTransaction Transaction => transaction;

        public Task<Result<StockPostingResult>> PostAsync(StockPosting posting) =>
            PostAsync(posting, Ct);

        public Task<Result<StockPostingResult>> PostAsync(StockPosting posting, CancellationToken cancellationToken) =>
            scope.ServiceProvider.GetRequiredService<IStockService>().PostAsync(posting, transaction, cancellationToken);

        public async Task<string?> SettingAsync(string name)
        {
            await using var command = new NpgsqlCommand("SELECT current_setting(@name, true)", connection, transaction);
            command.Parameters.AddWithValue("name", name);
            var value = await command.ExecuteScalarAsync(Ct);
            return value is DBNull or null ? null : (string)value;
        }

        /// <summary>A statement on this caller's connection and in its transaction.</summary>
        public async Task ExecuteAsync(string sql)
        {
            await using var command = new NpgsqlCommand(sql, connection, transaction);
            await command.ExecuteNonQueryAsync(Ct);
        }

        /// <summary>The movements this caller's own transaction can see for a product.</summary>
        public async Task<long> CountMovementsAsync(Guid product)
        {
            await using var command = new NpgsqlCommand(
                "SELECT count(*) FROM inventory.stock_movements WHERE product_id = @product",
                connection,
                transaction);
            command.Parameters.AddWithValue("product", product);
            return (long)(await command.ExecuteScalarAsync(Ct))!;
        }

        public async ValueTask DisposeAsync()
        {
            await scope.DisposeAsync();
            await transaction.DisposeAsync();
            await connection.DisposeAsync();
        }
    }
}
