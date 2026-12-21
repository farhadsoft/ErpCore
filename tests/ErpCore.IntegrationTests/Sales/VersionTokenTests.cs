using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace ErpCore.IntegrationTests.Sales;

/// <summary>
/// A draft document carries the <c>version</c> it was read at: a change that names an older one is refused with 409
/// <c>sales.stale_version</c> instead of overwriting the other writer, and a change that loses to a posting answers a conflict
/// rather than 500.
/// </summary>
public sealed class VersionTokenTests(PostgresFixture postgres) : IAsyncLifetime, IClassFixture<PostgresFixture>
{
    private SalesHarness _sales = null!;

    private Guid _warehouse;

    private Guid _customer;

    private Guid _product;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _sales = new SalesHarness(postgres, "sales-version");
        await _sales.InitializeAsync();
        _warehouse = await _sales.CreateWarehouseAsync();
        _customer = await _sales.CreateCustomerAsync();
        _product = await _sales.CreateProductAsync();
        await _sales.ReceiveAsync(_warehouse, _product, 10m, 10.00m);
    }

    public async ValueTask DisposeAsync() => await _sales.DisposeAsync();

    [Fact]
    public async Task A_stale_invoice_put_is_refused_and_changes_nothing()
    {
        var (invoice, _) = await DraftAsync();

        var stale = await PutInvoiceAsync(invoice, version: 99, issueDate: "2026-11-29");

        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
        using var problem = JsonDocument.Parse(await stale.Content.ReadAsStringAsync(Ct));
        Assert.Equal("sales.stale_version", problem.RootElement.GetProperty("code").GetString());
        Assert.Equal("2026-11-28", (await ReadAsync(invoice)).GetProperty("issueDate").GetString());
    }

    [Fact]
    public async Task A_stale_order_put_is_refused_with_the_same_code()
    {
        var created = await _sales.PostJsonAsync(
            "/api/sales/orders",
            new
            {
                customerId = _customer,
                orderDate = "2026-11-28",
                lines = new[] { new Dictionary<string, object?> { ["productId"] = _product, ["quantity"] = "1", ["unitPrice"] = "10.00", ["discountPercent"] = "0" } },
            });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var order = (await created.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();

        var stale = await _sales.PutJsonAsync(
            $"/api/sales/orders/{order}",
            new
            {
                customerId = _customer,
                orderDate = "2026-11-29",
                version = 99,
                lines = new[] { new Dictionary<string, object?> { ["productId"] = _product, ["quantity"] = "1", ["unitPrice"] = "10.00", ["discountPercent"] = "0" } },
            });

        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
        using var problem = JsonDocument.Parse(await stale.Content.ReadAsStringAsync(Ct));
        Assert.Equal("sales.stale_version", problem.RootElement.GetProperty("code").GetString());
    }

    [Fact]
    public async Task Two_puts_of_one_draft_from_the_same_version_leave_one_winner()
    {
        var (invoice, version) = await DraftAsync();

        var puts = await Task.WhenAll(
            PutInvoiceAsync(invoice, version, issueDate: "2026-11-29"),
            PutInvoiceAsync(invoice, version, issueDate: "2026-11-30"));

        Assert.Single(puts, response => response.StatusCode == HttpStatusCode.OK);
        var refused = puts.Single(response => response.StatusCode == HttpStatusCode.Conflict);
        using var problem = JsonDocument.Parse(await refused.Content.ReadAsStringAsync(Ct));
        Assert.Equal("sales.stale_version", problem.RootElement.GetProperty("code").GetString());
    }

    [Fact]
    public async Task A_put_racing_the_post_never_answers_500()
    {
        for (var attempt = 0; attempt < 4; attempt++)
        {
            var (invoice, version) = await DraftAsync();
            var changed = $"2026-11-2{9 - attempt}";

            var results = await Task.WhenAll(
                PutInvoiceAsync(invoice, version, issueDate: changed),
                _sales.PostAsync(invoice));

            // Whoever wins, the loser is a stated conflict: a draft edit and a posting never meet as an unhandled database error.
            var failed = new List<string>();
            foreach (var response in results.Where(response => response.StatusCode == HttpStatusCode.InternalServerError))
            {
                failed.Add(await response.Content.ReadAsStringAsync(Ct));
            }

            Assert.True(failed.Count == 0, string.Join("\n---\n", failed));
        }
    }

    [Fact]
    public async Task An_order_edit_racing_its_conversion_never_answers_500()
    {
        for (var attempt = 0; attempt < 3; attempt++)
        {
            var created = await _sales.PostJsonAsync(
                "/api/sales/orders",
                new
                {
                    customerId = _customer,
                    orderDate = "2026-11-28",
                    lines = new[] { new Dictionary<string, object?> { ["productId"] = _product, ["quantity"] = "1", ["unitPrice"] = "10.00", ["discountPercent"] = "0" } },
                });
            Assert.Equal(HttpStatusCode.Created, created.StatusCode);
            var body = await created.Content.ReadFromJsonAsync<JsonElement>(Ct);
            var order = body.GetProperty("id").GetGuid();
            var version = body.GetProperty("version").GetInt32();

            var results = await Task.WhenAll(
                _sales.PutJsonAsync(
                    $"/api/sales/orders/{order}",
                    new
                    {
                        customerId = _customer,
                        orderDate = "2026-11-29",
                        version,
                        lines = new[] { new Dictionary<string, object?> { ["productId"] = _product, ["quantity"] = "2", ["unitPrice"] = "10.00", ["discountPercent"] = "0" } },
                    }),
                _sales.PostJsonAsync($"/api/sales/orders/{order}/invoice", new { issueDate = "2026-11-28", warehouseId = _warehouse }));

            var failed = new List<string>();
            foreach (var response in results.Where(response => response.StatusCode == HttpStatusCode.InternalServerError))
            {
                failed.Add(await response.Content.ReadAsStringAsync(Ct));
            }

            Assert.True(failed.Count == 0, string.Join("\n---\n", failed));
        }
    }

    private Task<HttpResponseMessage> PutInvoiceAsync(Guid invoice, int version, string issueDate) =>
        _sales.PutJsonAsync(
            $"/api/sales/invoices/{invoice}",
            new
            {
                customerId = _customer,
                issueDate,
                saleDate = (string?) null,
                warehouseId = _warehouse,
                version,
                lines = new[] { new { productId = _product, quantity = "1", unitPrice = "10.00", discountPercent = "0" } },
            });

    /// <summary>A draft and the version the wire reported for it, which is what a client sends back on the next change.</summary>
    private async Task<(Guid Invoice, int Version)> DraftAsync()
    {
        var response = await _sales.DraftInvoiceAsync(_customer, _warehouse, _product, 1m, 10.00m);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
        return (body.GetProperty("id").GetGuid(), body.GetProperty("version").GetInt32());
    }

    private async Task<JsonElement> ReadAsync(Guid invoice) =>
        await _sales.Client.GetFromJsonAsync<JsonElement>($"/api/sales/invoices/{invoice}", Ct);
}
