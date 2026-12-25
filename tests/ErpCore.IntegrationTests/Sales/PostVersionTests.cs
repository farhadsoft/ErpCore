using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ErpCore.IntegrationTests.Auth;
using Npgsql;

namespace ErpCore.IntegrationTests.Sales;

/// <summary>
/// A document changed elsewhere while it is open in a window is not posted from that window (decision 122): posting an invoice and
/// invoicing an order take the version the caller saw and compare it under the row lock. A call without a version works as before.
/// The price document's cases are in <c>PriceSettingPostTests</c>.
/// </summary>
public sealed class PostVersionTests(PostgresFixture postgres, SharedHost host)
    : IAsyncLifetime, IClassFixture<SharedHost>, IClassFixture<PostgresFixture>
{
    private SalesHarness _sales = null!;

    private Guid _customer;

    private Guid _warehouse;

    private Guid _product;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _sales = SalesHarness.OnHost(await host.EnsureStartedAsync(postgres), "post-version");
        await _sales.InitializeAsync();
        _customer = await _sales.CreateCustomerAsync();
        _warehouse = await _sales.CreateWarehouseAsync();
        _product = await _sales.CreateProductAsync();
        await _sales.ReceiveAsync(_warehouse, _product, 10m, 10m);
    }

    public async ValueTask DisposeAsync() => await _sales.DisposeAsync();

    [Fact]
    public async Task An_invoice_posted_from_a_tab_that_holds_an_older_version_is_refused()
    {
        // Tab A opens the draft with one piece; tab B saves five.
        var invoice = await DraftInvoiceAsync();
        var path = $"/api/sales/invoices/{invoice}";
        var seen = await VersionAsync(path);
        var changed = await _sales.PutJsonAsync(path, new
        {
            customerId = _customer,
            issueDate = _sales.Today,
            warehouseId = _warehouse,
            version = seen,
            lines = Lines("5"),
        });
        Assert.True(changed.StatusCode == HttpStatusCode.OK, await changed.Content.ReadAsStringAsync(Ct));

        await AssertStaleAsync(await _sales.PostJsonAsync($"{path}/post", new { version = seen }));

        var after = await ReadAsync(path);
        Assert.Equal("draft", after.GetProperty("status").GetString());
        Assert.Equal(10m, await _sales.StockAsync(_warehouse, _product));

        // After a refresh the same tab posts what it now sees.
        var posted = await _sales.PostJsonAsync($"{path}/post", new { version = after.GetProperty("version").GetInt32() });
        Assert.True(posted.StatusCode == HttpStatusCode.OK, await posted.Content.ReadAsStringAsync(Ct));
        Assert.Equal(5m, await _sales.StockAsync(_warehouse, _product));
    }

    [Fact]
    public async Task An_invoice_changed_while_the_post_waits_for_its_row_is_refused()
    {
        var invoice = await DraftInvoiceAsync();
        var path = $"/api/sales/invoices/{invoice}";
        var seen = await VersionAsync(path);

        var answer = await PostWhileChangedAsync("sales.invoices", invoice, () => _sales.PostJsonAsync($"{path}/post", new { version = seen }));

        await AssertStaleAsync(answer);
        Assert.Equal("draft", (await ReadAsync(path)).GetProperty("status").GetString());
        Assert.Equal(10m, await _sales.StockAsync(_warehouse, _product));
    }

    [Fact]
    public async Task An_order_invoiced_from_a_tab_that_holds_an_older_version_is_refused()
    {
        var order = await DraftOrderAsync();
        var path = $"/api/sales/orders/{order}";
        var seen = await VersionAsync(path);
        var changed = await _sales.PutJsonAsync(path, OrderBody("5", seen));
        Assert.True(changed.StatusCode == HttpStatusCode.OK, await changed.Content.ReadAsStringAsync(Ct));

        await AssertStaleAsync(await _sales.PostJsonAsync($"{path}/invoice", InvoiceOrderBody(seen)));

        var after = await ReadAsync(path);
        Assert.Equal("draft", after.GetProperty("status").GetString());
        Assert.Equal(0, await InvoicesOfAsync(order));

        var invoiced = await _sales.PostJsonAsync($"{path}/invoice", InvoiceOrderBody(after.GetProperty("version").GetInt32()));
        Assert.True(invoiced.StatusCode == HttpStatusCode.Created, await invoiced.Content.ReadAsStringAsync(Ct));
        Assert.Equal(1, await InvoicesOfAsync(order));
    }

    [Fact]
    public async Task An_order_changed_while_its_invoicing_waits_for_its_row_is_refused()
    {
        var order = await DraftOrderAsync();
        var path = $"/api/sales/orders/{order}";
        var seen = await VersionAsync(path);

        var answer = await PostWhileChangedAsync("sales.orders", order, () => _sales.PostJsonAsync($"{path}/invoice", InvoiceOrderBody(seen)));

        await AssertStaleAsync(answer);
        Assert.Equal(0, await InvoicesOfAsync(order));
    }

    [Fact]
    public async Task A_call_without_a_version_invoices_and_posts_as_before()
    {
        var order = await DraftOrderAsync();
        var invoiced = await _sales.PostJsonAsync($"/api/sales/orders/{order}/invoice", new { issueDate = _sales.Today, warehouseId = _warehouse });
        Assert.True(invoiced.StatusCode == HttpStatusCode.Created, await invoiced.Content.ReadAsStringAsync(Ct));

        var invoice = (await invoiced.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();
        var posted = await _sales.PostJsonAsync($"/api/sales/invoices/{invoice}/post", new { });
        Assert.True(posted.StatusCode == HttpStatusCode.OK, await posted.Content.ReadAsStringAsync(Ct));
    }

    [Fact]
    public async Task An_invoice_post_with_no_body_at_all_posts_as_the_journal_does_for_a_user_without_an_employee()
    {
        var invoice = await DraftInvoiceAsync();

        using var request = new HttpRequestMessage(HttpMethod.Post, $"/api/sales/invoices/{invoice}/post");
        request.Headers.Add("X-XSRF-TOKEN", await BffHarness.XsrfTokenAsync(_sales.Client));
        request.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());
        var posted = await _sales.Client.SendAsync(request, Ct);

        Assert.True(posted.StatusCode == HttpStatusCode.OK, await posted.Content.ReadAsStringAsync(Ct));
        Assert.Equal("posted", (await ReadAsync($"/api/sales/invoices/{invoice}")).GetProperty("status").GetString());
    }

    [Theory]
    [InlineData("/api/sales/invoices/{0}/post")]
    [InlineData("/api/catalog/price-setting/documents/{0}/post")]
    [InlineData("/api/inventory/counts/{0}/post")]
    [InlineData("/api/inventory/opening-stock/{0}/cancel")]
    public async Task A_call_with_no_body_reaches_every_route_whose_body_is_optional(string route)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, route.Replace("{0}", Guid.NewGuid().ToString(), StringComparison.Ordinal));
        request.Headers.Add("X-XSRF-TOKEN", await BffHarness.XsrfTokenAsync(_sales.Client));
        request.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());
        var answer = await _sales.Client.SendAsync(request, Ct);

        // The route itself names the unknown document with a code; the /api fallback answers a bare 404.
        var body = await answer.Content.ReadAsStringAsync(Ct);
        Assert.True(body.Contains("\"code\"", StringComparison.Ordinal), $"{(int)answer.StatusCode} {body}");
    }

    private object[] Lines(string quantity) => [new { productId = _product, quantity, unitPrice = "100", discountPercent = "0" }];

    private object OrderBody(string quantity, int? version) =>
        new { customerId = _customer, orderDate = _sales.Today, warehouseId = _warehouse, version, lines = Lines(quantity) };

    private object InvoiceOrderBody(int version) => new { issueDate = _sales.Today, warehouseId = _warehouse, version };

    private Task<Guid> DraftInvoiceAsync() => _sales.DraftAsync(_customer, _warehouse, _product, 1m, 100m, issueDate: _sales.Today);

    private async Task<Guid> DraftOrderAsync()
    {
        var created = await _sales.PostJsonAsync("/api/sales/orders", OrderBody("1", null));
        Assert.True(created.StatusCode == HttpStatusCode.Created, await created.Content.ReadAsStringAsync(Ct));
        return (await created.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();
    }

    private Task<JsonElement> ReadAsync(string path) => _sales.Client.GetFromJsonAsync<JsonElement>(path, Ct);

    private async Task<int> VersionAsync(string path) => (await ReadAsync(path)).GetProperty("version").GetInt32();

    private static async Task AssertStaleAsync(HttpResponseMessage response)
    {
        Assert.True(response.StatusCode == HttpStatusCode.Conflict, $"{(int)response.StatusCode}: {await response.Content.ReadAsStringAsync(Ct)}");
        Assert.Equal("sales.stale_version", await SalesHarness.CodeOf(response));
    }

    private async Task<long> InvoicesOfAsync(Guid order)
    {
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        return await TestDatabase.CountAsync(owner, $"SELECT count(*) FROM sales.invoices WHERE order_id = '{order}'", Ct);
    }

    /// <summary>
    /// Another writer holds the row with a newer version, not yet committed, when the request arrives; it commits once the request
    /// waits for the row. A version compared before the lock would still match.
    /// </summary>
    private async Task<HttpResponseMessage> PostWhileChangedAsync(string table, Guid id, Func<Task<HttpResponseMessage>> send)
    {
        await using var holder = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        await using var held = await holder.BeginTransactionAsync(Ct);
        await using (var change = new NpgsqlCommand($"UPDATE {table} SET version = version + 1 WHERE id = '{id}'", holder, held))
        {
            Assert.Equal(1, await change.ExecuteNonQueryAsync(Ct));
        }

        var request = Task.Run(send, Ct);
        await using var watcher = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        await Eventually.UntilAsync(
            async ct =>
            {
                Assert.False(request.IsCompleted, "The request finished without waiting for the row.");
                return await TestDatabase.CountAsync(
                    watcher,
                    $"SELECT count(*) FROM pg_stat_activity WHERE datname = current_database() AND {holder.ProcessID} = ANY(pg_blocking_pids(pid))",
                    ct);
            },
            waiting => waiting >= 1,
            $"the request waiting on the row in {table}",
            Ct,
            TestTimeouts.Scaled(TimeSpan.FromSeconds(15)));
        await held.CommitAsync(Ct);
        return await request;
    }
}
