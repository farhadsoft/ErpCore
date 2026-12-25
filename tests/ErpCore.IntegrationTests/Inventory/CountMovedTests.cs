using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ErpCore.IntegrationTests.Auth;
using ErpCore.IntegrationTests.Sales;
using Npgsql;

namespace ErpCore.IntegrationTests.Inventory;

/// <summary>
/// A count never posts a difference the counter did not see (decision 121, audit A6 findings 1 and 3). A line keeps the book
/// quantity from when it was first typed; when the balance is no longer that, the post is refused and names the products. A save of
/// the lines and a post take the count's row lock and check its version.
/// </summary>
public sealed class CountMovedTests(PostgresFixture postgres, SharedHost host)
    : IAsyncLifetime, IClassFixture<SharedHost>, IClassFixture<PostgresFixture>
{
    private SalesHarness _sales = null!;

    private Guid _customer;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _sales = SalesHarness.OnHost(await host.EnsureStartedAsync(postgres), "count-moved");
        await _sales.InitializeAsync();
        _customer = await _sales.CreateCustomerAsync();
    }

    public async ValueTask DisposeAsync() => await _sales.DisposeAsync();

    [Fact]
    public async Task A_count_written_down_before_a_sale_does_not_put_the_sold_goods_back_on_the_books()
    {
        var (warehouse, product) = await TenInStockAsync("A1");
        var count = await DraftCountAsync(warehouse, (product, "10"));
        await SellAsync(warehouse, product, 3m);

        await RefusedAsMovedAsync(count, "A6-A1");

        Assert.Equal(7m, await _sales.StockAsync(warehouse, product));
        Assert.Empty(await AdjustmentsAsync(product));
        Assert.Equal("draft, version 1: counted 10.0000 book 10.0000", await CountTextAsync(count));
    }

    [Fact]
    public async Task The_screens_save_before_a_post_does_not_forget_the_sale()
    {
        var (warehouse, product) = await TenInStockAsync("B1");
        var count = await DraftCountAsync(warehouse, (product, "10"));
        await SellAsync(warehouse, product, 3m);
        await SaveAsync(count, Line(product, "10"));

        await RefusedAsMovedAsync(count, "A6-B1");

        Assert.Equal(7m, await _sales.StockAsync(warehouse, product));
    }

    [Fact]
    public async Task A_corrected_typing_mistake_does_not_take_a_new_book_quantity()
    {
        var (warehouse, product) = await TenInStockAsync("C1");
        var count = await DraftCountAsync(warehouse, (product, "1"));
        await SellAsync(warehouse, product, 3m);
        await SaveAsync(count, Line(product, "10"));

        await RefusedAsMovedAsync(count, "A6-C1");

        Assert.Equal(7m, await _sales.StockAsync(warehouse, product));
    }

    [Fact]
    public async Task A_line_counted_again_takes_the_new_book_quantity_even_with_the_same_number()
    {
        var (warehouse, product) = await TenInStockAsync("D1");
        var count = await DraftCountAsync(warehouse, (product, "10"));
        await SellAsync(warehouse, product, 3m);
        await SaveAsync(count, Line(product, "10", recounted: true));

        await PostedAsync(count);

        // Ten are on the shelf against a book of seven: three are added.
        Assert.Equal(10m, await _sales.StockAsync(warehouse, product));
    }

    [Fact]
    public async Task A_sale_entered_after_the_count_is_not_taken_off_twice()
    {
        // Seven are on the shelf because a sale of three was not entered yet; it is entered after the count was saved.
        var (warehouse, product) = await TenInStockAsync("E1");
        var count = await DraftCountAsync(warehouse, (product, "7"));
        await SellAsync(warehouse, product, 3m);
        await SaveAsync(count, Line(product, "7"));
        await RefusedAsMovedAsync(count, "A6-E1");

        // Counted again the long way: the line is removed, saved, added back and saved.
        await SaveAsync(count);
        await SaveAsync(count, Line(product, "7"));
        await PostedAsync(count);

        Assert.Equal(7m, await _sales.StockAsync(warehouse, product));
        Assert.Empty(await AdjustmentsAsync(product));
    }

    [Fact]
    public async Task Every_product_that_moved_is_named_and_nothing_is_posted()
    {
        var (warehouse, first) = await TenInStockAsync("F1");
        var second = await _sales.CreateProductAsync("A6-F2");
        await _sales.ReceiveAsync(warehouse, second, 10m, 10m);
        var still = await _sales.CreateProductAsync("A6-F3");
        await _sales.ReceiveAsync(warehouse, still, 10m, 10m);
        var count = await DraftCountAsync(warehouse, (first, "10"), (second, "10"), (still, "8"));
        await SellAsync(warehouse, first, 1m);
        await _sales.ReceiveAsync(warehouse, second, 2m, 10m);

        var problem = await RefusedAsMovedAsync(count, "A6-F1", "A6-F2");

        var named = problem.GetProperty("products").EnumerateArray().Select(item => item.GetProperty("productId").GetGuid()).ToList();
        Assert.Equal([first, second], named);
        Assert.Equal(10m, await _sales.StockAsync(warehouse, still));
        Assert.Empty(await AdjustmentsAsync(still));
    }

    [Fact]
    public async Task A_draft_that_kept_no_book_quantity_is_refused_until_counted_again()
    {
        var (warehouse, product) = await TenInStockAsync("G1");
        var count = await DraftCountAsync(warehouse, (product, "8"));

        // A draft written by an earlier version: its lines have no book quantity.
        await using (var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct))
        {
            await using var command = new NpgsqlCommand(
                $"UPDATE inventory.stock_count_lines SET expected_quantity = NULL WHERE stock_count_id = '{count}'",
                owner);
            Assert.Equal(1, await command.ExecuteNonQueryAsync(Ct));
        }

        await RefusedAsMovedAsync(count, "A6-G1");

        // A later save of the same line keeps it without one.
        await SaveAsync(count, Line(product, "8"));
        await RefusedAsMovedAsync(count, "A6-G1");

        await SaveAsync(count, Line(product, "8", recounted: true));
        await PostedAsync(count);
        Assert.Equal(8m, await _sales.StockAsync(warehouse, product));
    }

    [Fact]
    public async Task A_new_line_on_a_saved_draft_reads_the_book_as_it_is_then()
    {
        var (warehouse, first) = await TenInStockAsync("H1");
        var second = await _sales.CreateProductAsync("A6-H2");
        await _sales.ReceiveAsync(warehouse, second, 10m, 10m);
        var count = await DraftCountAsync(warehouse, (first, "10"));
        await SellAsync(warehouse, second, 4m);
        await SaveAsync(count, Line(first, "10"), Line(second, "6"));

        await PostedAsync(count);

        Assert.Equal(6m, await _sales.StockAsync(warehouse, second));
        Assert.Empty(await AdjustmentsAsync(second));
    }

    [Fact]
    public async Task A_draft_does_not_say_what_the_books_hold()
    {
        var (warehouse, product) = await TenInStockAsync("I1");
        var created = await CreateAsync(warehouse, (product, "8"));
        var count = created.GetProperty("id").GetGuid();
        var saved = await SaveAsync(count, Line(product, "8"));
        var read = await _sales.Client.GetFromJsonAsync<JsonElement>($"/api/inventory/counts/{count}", Ct);

        foreach (var view in new[] { created, saved, read })
        {
            Assert.Equal(JsonValueKind.Null, view.GetProperty("lines")[0].GetProperty("expectedQuantity").ValueKind);
            Assert.Equal(JsonValueKind.Null, view.GetProperty("lines")[0].GetProperty("difference").ValueKind);
        }

        var posted = await PostedAsync(count);
        Assert.Equal(10m, StockPostingTests.Amount(posted.GetProperty("lines")[0].GetProperty("expectedQuantity")));
        Assert.Equal(-2m, StockPostingTests.Amount(posted.GetProperty("lines")[0].GetProperty("difference")));
    }

    [Fact]
    public async Task A_screen_that_holds_an_older_version_cannot_put_its_number_over_a_recount()
    {
        var (warehouse, product) = await TenInStockAsync("J1");
        var created = await CreateAsync(warehouse, (product, "10"));
        var count = created.GetProperty("id").GetGuid();
        Assert.Equal(1, created.GetProperty("version").GetInt32());
        await SellAsync(warehouse, product, 3m);

        // Screen B counts again: seven.
        var recounted = await SaveAsync(count, Line(product, "7", recounted: true));
        Assert.Equal(2, recounted.GetProperty("version").GetInt32());

        // Screen A still holds version 1 and its ten.
        var old = await _sales.PutJsonAsync($"/api/inventory/counts/{count}/lines?version=1", new[] { Line(product, "10") });
        Assert.Equal(HttpStatusCode.Conflict, old.StatusCode);
        Assert.Equal("inventory.count_stale", await SalesHarness.CodeOf(old));

        var oldPost = await _sales.PostJsonAsync($"/api/inventory/counts/{count}/post", new { version = 1 });
        Assert.Equal(HttpStatusCode.Conflict, oldPost.StatusCode);
        Assert.Equal("inventory.count_stale", await SalesHarness.CodeOf(oldPost));
        Assert.Equal("draft, version 2: counted 7.0000 book 7.0000", await CountTextAsync(count));

        var current = await _sales.PostJsonAsync($"/api/inventory/counts/{count}/post", new { version = 2 });
        Assert.True(current.StatusCode == HttpStatusCode.OK, await current.Content.ReadAsStringAsync(Ct));
        Assert.Equal(3, (await current.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("version").GetInt32());
        Assert.Equal(7m, await _sales.StockAsync(warehouse, product));
    }

    [Fact]
    public async Task A_line_save_that_arrives_while_the_count_is_being_posted_is_refused()
    {
        var (warehouse, product) = await TenInStockAsync("K1");
        var count = await DraftCountAsync(warehouse, (product, "7"));

        // The post holds the count's row and waits for the balance row held here.
        await using var holder = await HoldAsync(
            $"SELECT id FROM inventory.stock_balances WHERE warehouse_id = '{warehouse}' AND product_id = '{product}' FOR UPDATE");
        var post = Task.Run(() => _sales.PostJsonAsync($"/api/inventory/counts/{count}/post", new { }), Ct);
        var poster = await WaiterOnAsync(holder.Pid, post);

        var save = Task.Run(
            () => _sales.PutJsonAsync($"/api/inventory/counts/{count}/lines", new[] { Line(product, "3") }),
            Ct);
        await WaiterOnAsync(poster, save);
        await holder.ReleaseAsync();

        var posted = await post;
        Assert.True(posted.StatusCode == HttpStatusCode.OK, await posted.Content.ReadAsStringAsync(Ct));
        var saved = await save;
        Assert.Equal(HttpStatusCode.Conflict, saved.StatusCode);
        Assert.Equal("inventory.count_posted", await SalesHarness.CodeOf(saved));
        Assert.Equal("posted, version 2: counted 7.0000 book 10.0000", await CountTextAsync(count));
    }

    [Fact]
    public async Task A_post_that_arrives_while_the_lines_are_being_saved_sees_the_new_version()
    {
        var (warehouse, product) = await TenInStockAsync("L1");
        var count = await DraftCountAsync(warehouse, (product, "7"));

        // The save holds the count's row and waits to delete the line held here.
        await using var holder = await HoldAsync(
            $"SELECT id FROM inventory.stock_count_lines WHERE stock_count_id = '{count}' FOR KEY SHARE");
        var save = Task.Run(
            () => _sales.PutJsonAsync($"/api/inventory/counts/{count}/lines?version=1", new[] { Line(product, "3") }),
            Ct);
        var saver = await WaiterOnAsync(holder.Pid, save);

        var post = Task.Run(() => _sales.PostJsonAsync($"/api/inventory/counts/{count}/post", new { version = 1 }), Ct);
        await WaiterOnAsync(saver, post);
        await holder.ReleaseAsync();

        var saved = await save;
        Assert.True(saved.StatusCode == HttpStatusCode.OK, await saved.Content.ReadAsStringAsync(Ct));
        var posted = await post;
        Assert.Equal(HttpStatusCode.Conflict, posted.StatusCode);
        Assert.Equal("inventory.count_stale", await SalesHarness.CodeOf(posted));
        Assert.Equal(10m, await _sales.StockAsync(warehouse, product));
        Assert.Equal("draft, version 2: counted 3.0000 book 10.0000", await CountTextAsync(count));
    }

    [Fact]
    public async Task A_null_line_is_a_400_and_changes_nothing()
    {
        var (warehouse, product) = await TenInStockAsync("M1");
        var count = await DraftCountAsync(warehouse, (product, "7"));
        object?[] nothing = [null];

        HttpResponseMessage[] answers =
        [
            await _sales.PostJsonAsync("/api/inventory/counts", new { warehouseId = warehouse, lines = nothing }),
            await _sales.PutJsonAsync($"/api/inventory/counts/{count}/lines", nothing),
            await _sales.PostJsonAsync("/api/inventory/receipts", new { warehouseId = warehouse, lines = nothing }),
            await _sales.PostJsonAsync("/api/inventory/issues", new { warehouseId = warehouse, lines = nothing }),
            await _sales.PostJsonAsync("/api/inventory/transfers", new { warehouseId = warehouse, targetWarehouseId = warehouse, lines = nothing }),
            await _sales.PostJsonAsync("/api/inventory/opening-stock", new { warehouseId = warehouse, lines = nothing }),
        ];

        foreach (var answer in answers)
        {
            Assert.True(
                answer.StatusCode == HttpStatusCode.BadRequest,
                $"{answer.RequestMessage!.Method} {answer.RequestMessage.RequestUri!.AbsolutePath}: {(int)answer.StatusCode}");
            Assert.Equal("inventory.request_invalid", await SalesHarness.CodeOf(answer));
        }

        Assert.Equal("draft, version 1: counted 7.0000 book 10.0000", await CountTextAsync(count));
    }

    private static object Line(Guid product, string counted, bool recounted = false) =>
        new { productId = product, countedQuantity = counted, recounted };

    private async Task<(Guid Warehouse, Guid Product)> TenInStockAsync(string code)
    {
        var warehouse = await _sales.CreateWarehouseAsync("A6" + code);
        var product = await _sales.CreateProductAsync("A6-" + code);
        await _sales.ReceiveAsync(warehouse, product, 10m, 10m);
        return (warehouse, product);
    }

    private async Task SellAsync(Guid warehouse, Guid product, decimal quantity)
    {
        var invoice = await _sales.DraftAsync(_customer, warehouse, product, quantity, 100m, issueDate: _sales.Today);
        var sold = await _sales.PostAsync(invoice);
        Assert.True(sold.StatusCode == HttpStatusCode.OK, await sold.Content.ReadAsStringAsync(Ct));
    }

    private async Task<JsonElement> CreateAsync(Guid warehouse, params (Guid Product, string Counted)[] lines)
    {
        var created = await _sales.PostJsonAsync(
            "/api/inventory/counts",
            new { warehouseId = warehouse, lines = lines.Select(line => Line(line.Product, line.Counted)).ToArray() });
        Assert.True(created.StatusCode == HttpStatusCode.Created, await created.Content.ReadAsStringAsync(Ct));
        return await created.Content.ReadFromJsonAsync<JsonElement>(Ct);
    }

    private async Task<Guid> DraftCountAsync(Guid warehouse, params (Guid Product, string Counted)[] lines) =>
        (await CreateAsync(warehouse, lines)).GetProperty("id").GetGuid();

    private async Task<JsonElement> SaveAsync(Guid count, params object[] lines)
    {
        var saved = await _sales.PutJsonAsync($"/api/inventory/counts/{count}/lines", lines);
        Assert.True(saved.StatusCode == HttpStatusCode.OK, await saved.Content.ReadAsStringAsync(Ct));
        return await saved.Content.ReadFromJsonAsync<JsonElement>(Ct);
    }

    private async Task<JsonElement> PostedAsync(Guid count)
    {
        var posted = await _sales.PostJsonAsync($"/api/inventory/counts/{count}/post", new { });
        Assert.True(posted.StatusCode == HttpStatusCode.OK, await posted.Content.ReadAsStringAsync(Ct));
        return await posted.Content.ReadFromJsonAsync<JsonElement>(Ct);
    }

    /// <summary>The post is refused as moved and its message names each of <paramref name="codes"/>.</summary>
    private async Task<JsonElement> RefusedAsMovedAsync(Guid count, params string[] codes)
    {
        var posted = await _sales.PostJsonAsync($"/api/inventory/counts/{count}/post", new { });
        var body = await posted.Content.ReadAsStringAsync(Ct);
        Assert.True(posted.StatusCode == HttpStatusCode.Conflict, $"{(int)posted.StatusCode}: {body}");
        var problem = JsonSerializer.Deserialize<JsonElement>(body);
        Assert.Equal("inventory.count_moved", problem.GetProperty("code").GetString());
        Assert.All(codes, code => Assert.Contains(code, problem.GetProperty("title").GetString(), StringComparison.Ordinal));
        Assert.Equal(codes.Length, problem.GetProperty("products").GetArrayLength());
        return problem;
    }

    private async Task<Holder> HoldAsync(string lockingQuery)
    {
        var connection = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        var transaction = await connection.BeginTransactionAsync(Ct);
        await using (var hold = new NpgsqlCommand(lockingQuery, connection, transaction))
        {
            Assert.NotNull(await hold.ExecuteScalarAsync(Ct));
        }

        await using var pid = new NpgsqlCommand("SELECT pg_backend_pid()", connection, transaction);
        return new Holder(connection, transaction, (int)(await pid.ExecuteScalarAsync(Ct))!);
    }

    /// <summary>Waits until a backend waits on <paramref name="blocker"/> and gives its pid; a request that answers without waiting fails.</summary>
    private async Task<int> WaiterOnAsync(int blocker, Task<HttpResponseMessage> request)
    {
        await using var watcher = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        return await Eventually.UntilAsync(
            async ct =>
            {
                if (request.IsCompleted)
                {
                    Assert.Fail($"The request answered {(int)(await request).StatusCode} without waiting.");
                }

                await using var command = new NpgsqlCommand(
                    "SELECT coalesce(min(pid), 0) FROM pg_stat_activity WHERE datname = current_database() AND @blocker = ANY(pg_blocking_pids(pid))",
                    watcher);
                command.Parameters.AddWithValue("blocker", blocker);
                return (int)(await command.ExecuteScalarAsync(ct))!;
            },
            pid => pid != 0,
            "a request waiting on the held row",
            Ct,
            TestTimeouts.Scaled(TimeSpan.FromSeconds(15)));
    }

    private async Task<string> CountTextAsync(Guid count)
    {
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        var rows = await TestDatabase.StringsAsync(
            owner,
            $"""
             SELECT c.status || ', version ' || c.version || ': counted ' || l.counted_quantity::text
                    || ' book ' || coalesce(l.expected_quantity::text, 'null')
               FROM inventory.stock_counts c JOIN inventory.stock_count_lines l ON l.stock_count_id = c.id
              WHERE c.id = '{count}'
             """,
            Ct);
        return string.Join("; ", rows);
    }

    private async Task<List<string>> AdjustmentsAsync(Guid product)
    {
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        return await TestDatabase.StringsAsync(
            owner,
            $"""
             SELECT quantity::text || '/' || total_cost::text
               FROM inventory.stock_movements
              WHERE tenant_id = '{_sales.Tenant.Value}' AND product_id = '{product}' AND kind = 'count_adjustment'
             """,
            Ct);
    }

    private sealed class Holder(NpgsqlConnection connection, NpgsqlTransaction transaction, int pid) : IAsyncDisposable
    {
        public int Pid => pid;

        public async Task ReleaseAsync() => await transaction.CommitAsync(TestContext.Current.CancellationToken);

        public async ValueTask DisposeAsync()
        {
            await transaction.DisposeAsync();
            await connection.DisposeAsync();
        }
    }
}
