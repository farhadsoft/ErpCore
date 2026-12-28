using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ErpCore.Infrastructure.Tenancy;
using ErpCore.IntegrationTests.Auth;
using ErpCore.Modules.Sales.Contracts;
using ErpCore.Modules.Sales.Application;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Wolverine.Tracking;

namespace ErpCore.IntegrationTests.Sales;

/// <summary>
/// The posting flow: a draft invoice gets its number from <c>Numbering</c>, its goods leave the stock at the moving average cost, and
/// the event the ledger posts from is published once -- while a refused posting leaves no number, no movement and no event behind.
/// </summary>
public sealed class InvoicePostingTests(PostgresFixture postgres) : IAsyncLifetime, IClassFixture<PostgresFixture>
{
    private SalesHarness _sales = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _sales = new SalesHarness(postgres, "sales-post");
        await _sales.InitializeAsync();
    }

    public async ValueTask DisposeAsync() => await _sales.DisposeAsync();

    [Fact]
    public async Task Posting_an_invoice_numbers_it_moves_the_stock_and_records_the_cost()
    {
        var warehouse = await _sales.CreateWarehouseAsync();
        var customer = await _sales.CreateCustomerAsync();
        var product = await _sales.CreateProductAsync();
        await _sales.ReceiveAsync(warehouse, product, 10m, 10.00m);

        // The seller block is the company profile as it stood at posting, not the live row a later edit would change.
        var profile = await _sales.Handler.PutJsonAsync(
            "/api/identity/company",
            new
            {
                name = "Seller Sp. z o.o.",
                taxId = "1111111111",
                addressLine1 = "ul. Prosta 1",
                city = "Warszawa",
                postalCode = "00-001",
            });
        Assert.Equal(HttpStatusCode.NoContent, profile.StatusCode);

        var invoice = await _sales.DraftAsync(customer, warehouse, product, 3m, 20.00m);
        var posted = await _sales.PostAndReadAsync(invoice);

        Assert.Equal("FV/2026/0001", posted.GetProperty("number").GetString());
        Assert.Equal("posted", posted.GetProperty("status").GetString());
        Assert.Equal("73.80", posted.GetProperty("gross").GetString());
        Assert.Equal(73.80m, SalesHarness.Amount(posted.GetProperty("gross")));
        Assert.Equal(7m, await _sales.StockAsync(warehouse, product));

        var line = posted.GetProperty("lines").EnumerateArray().Single();
        Assert.Equal(10.0000m, SalesHarness.Amount(line.GetProperty("unitCost")));
        Assert.Equal(30.00m, SalesHarness.Amount(posted.GetProperty("cost")));

        // The buyer is snapshotted at posting, so the document reproduces itself.
        Assert.Equal("Acme Sp. z o.o.", posted.GetProperty("buyerName").GetString());
        Assert.Equal("1111111111", posted.GetProperty("buyerTaxId").GetString());

        // The seller block comes from the company profile, and the address is JSON text the domain never parses.
        Assert.Equal("Seller Sp. z o.o.", posted.GetProperty("sellerName").GetString());
        Assert.Equal("1111111111", posted.GetProperty("sellerTaxId").GetString());
        using var sellerAddress = JsonDocument.Parse(posted.GetProperty("sellerAddress").GetString()!);
        Assert.Equal("ul. Prosta 1", sellerAddress.RootElement.GetProperty("Line1").GetString());
        Assert.Equal("Warszawa", sellerAddress.RootElement.GetProperty("City").GetString());
        Assert.Equal("00-001", sellerAddress.RootElement.GetProperty("PostalCode").GetString());

        var second = await _sales.DraftAsync(customer, warehouse, product, 1m, 20.00m);
        Assert.Equal("FV/2026/0002", (await _sales.PostAndReadAsync(second)).GetProperty("number").GetString());
    }

    [Fact]
    public async Task A_refused_posting_leaves_the_number_the_stock_and_the_event_untouched()
    {
        var warehouse = await _sales.CreateWarehouseAsync();
        var customer = await _sales.CreateCustomerAsync();
        var product = await _sales.CreateProductAsync();
        await _sales.ReceiveAsync(warehouse, product, 2m, 10.00m);

        var tooLarge = await _sales.DraftAsync(customer, warehouse, product, 3m, 20.00m);
        HttpResponseMessage? refused = null;
        var tracked = await _sales.TrackedAsync(async () =>
        {
            refused = await _sales.PostAsync(tooLarge);
        });

        Assert.Equal(HttpStatusCode.Conflict, refused!.StatusCode);
        Assert.Equal("inventory.insufficient_stock", await SalesHarness.CodeOf(refused));
        using var problem = JsonDocument.Parse(await refused.Content.ReadAsStringAsync(Ct));
        var refusal = problem.RootElement.GetProperty("title").GetString()!;
        Assert.Contains("Only 2 of P-1 Widget in stock", refusal, StringComparison.Ordinal);
        Assert.DoesNotContain(product.ToString(), refusal, StringComparison.OrdinalIgnoreCase);
        // The refusal names the sale it stopped (decision 174): a draft has no number, so its date, customer and warehouse.
        Assert.Equal("Warehouse MAIN", problem.RootElement.GetProperty("warehouseName").GetString());
        Assert.Equal("Acme Sp. z o.o.", problem.RootElement.GetProperty("customerName").GetString());
        var issueDate = (await _sales.Client.GetFromJsonAsync<JsonElement>($"/api/sales/invoices/{tooLarge}", Ct)).GetProperty("issueDate").GetString();
        Assert.Equal(issueDate, problem.RootElement.GetProperty("issueDate").GetString());
        Assert.StartsWith($"Draft invoice of {issueDate} for Acme Sp. z o.o., warehouse Warehouse MAIN: ", refusal, StringComparison.Ordinal);
        Assert.Empty(tracked.Sent.MessagesOf<SalesInvoicePosted>());
        Assert.Empty(tracked.Executed.MessagesOf<SalesInvoicePosted>());
        Assert.Empty(tracked.NoRoutes.MessagesOf<SalesInvoicePosted>());

        // What production routing makes of it: no event means no handler run, so the ledger has nothing for this invoice.
        Assert.Equal(0L, await LedgerEntriesAsync(tooLarge));

        // The refused document keeps no number, and the stock is where it was.
        var draft = await _sales.Client.GetFromJsonAsync<JsonElement>($"/api/sales/invoices/{tooLarge}", Ct);
        Assert.Equal(JsonValueKind.Null, draft.GetProperty("number").ValueKind);
        Assert.Equal("draft", draft.GetProperty("status").GetString());
        Assert.Equal(2m, await _sales.StockAsync(warehouse, product));

        // The next posting takes the first number: the refused one released it, so the series has no gap.
        var accepted = await _sales.DraftAsync(customer, warehouse, product, 1m, 20.00m);
        JsonElement acceptedPosting = default;
        var posting = await _sales.TrackedAsync(async () =>
        {
            acceptedPosting = await _sales.PostAndReadAsync(accepted);
        });
        Assert.Equal("FV/2026/0001", acceptedPosting.GetProperty("number").GetString());

        // And the accepted one reaches the ledger through the production route; without this, "no entry" above would prove nothing.
        Assert.Single(posting.Executed.MessagesOf<SalesInvoicePosted>());
        Assert.Equal(1L, await LedgerEntriesAsync(accepted));
    }

    [Fact]
    public async Task A_posting_without_a_user_is_refused_before_anything_is_written()
    {
        var warehouse = await _sales.CreateWarehouseAsync();
        var customer = await _sales.CreateCustomerAsync();
        var product = await _sales.CreateProductAsync();
        await _sales.ReceiveAsync(warehouse, product, 5m, 10.00m);
        var draft = await _sales.DraftAsync(customer, warehouse, product, 1m, 20.00m);

        // A company and no user: the posting is a fault, not a document the trail cannot attribute (Q21 as amended).
        await using var scope = _sales.Handler.Factory.Services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<TenantContext>();
        context.Current = _sales.Tenant;
        context.UserId = null;
        var service = scope.ServiceProvider.GetRequiredService<ISalesService>();

        var result = await service.PostAsync(draft, null, version: null, payment: null, Ct);

        Assert.Equal("sales.actor_required", result.Error?.Code);
        Assert.Equal(0L, await LedgerEntriesAsync(draft));
    }

    /// <summary>Journal rows the ledger handler wrote for one invoice; the tracked session ended once it had written them.</summary>
    private async Task<long> LedgerEntriesAsync(Guid invoiceId)
    {
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(_sales.Handler.OwnerConnectionString, Ct);
        await using var command = new NpgsqlCommand(
            "SELECT count(*) FROM ledger.journal_entries WHERE tenant_id = @tenant AND source_event_id = @event",
            owner);
        command.Parameters.AddWithValue("tenant", _sales.Tenant.Value);
        command.Parameters.AddWithValue("event", invoiceId);
        return (long)(await command.ExecuteScalarAsync(Ct))!;
    }

    [Fact]
    public async Task A_refused_sale_points_at_each_short_line_of_the_invoice_past_a_service_line()
    {
        var warehouse = await _sales.CreateWarehouseAsync();
        var customer = await _sales.CreateCustomerAsync();
        var service = await _sales.CreateProductAsync("S-1", "service");
        var first = await _sales.CreateProductAsync();
        var second = await _sales.CreateProductAsync("P-2");
        var created = await _sales.PostJsonAsync(
            "/api/sales/invoices",
            new
            {
                customerId = customer,
                warehouseId = warehouse,
                issueDate = "2026-11-28",
                lines = new[] { service, first, second }
                    .Select(product => new { productId = product, quantity = "1", unitPrice = "20", discountPercent = "0" }),
            });
        var id = (await created.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();

        var refused = await _sales.PostAsync(id);

        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        var body = await refused.Content.ReadFromJsonAsync<JsonElement>(Ct);
        Assert.Equal(
            ["/lines/1/quantity", "/lines/2/quantity"],
            body.GetProperty("errors").EnumerateObject().Select(field => field.Name));
        Assert.Equal([1, 2], body.GetProperty("shortages").EnumerateArray().Select(short_ => short_.GetProperty("line").GetInt32()));
    }

    [Fact]
    public async Task A_service_line_posts_without_moving_stock()
    {
        var warehouse = await _sales.CreateWarehouseAsync();
        var customer = await _sales.CreateCustomerAsync();
        var service = await _sales.CreateProductAsync("S-1", "service");

        var invoice = await _sales.DraftAsync(customer, warehouse, service, 1m, 100.00m);
        var posted = await _sales.PostAndReadAsync(invoice);

        Assert.Equal(123.00m, SalesHarness.Amount(posted.GetProperty("gross")));
        Assert.Equal(0m, SalesHarness.Amount(posted.GetProperty("cost")));
    }
}
