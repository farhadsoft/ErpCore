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
using static ErpCore.IntegrationTests.Auth.LocationScopeSetup;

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
    public async Task A_saved_draft_is_not_posted_for_a_customer_switched_off_since_and_its_credit_note_still_is()
    {
        var warehouse = await _sales.CreateWarehouseAsync();
        var customer = await _sales.CreateCustomerAsync();
        var product = await _sales.CreateProductAsync();
        await _sales.ReceiveAsync(warehouse, product, 10m, 10.00m);
        var sold = await _sales.DraftAsync(customer, warehouse, product, 1m, 20.00m, issueDate: _sales.Today);
        var line = (await _sales.PostAndReadAsync(sold)).GetProperty("lines")[0].GetProperty("id").GetGuid();
        var draft = await _sales.DraftAsync(customer, warehouse, product, 1m, 20.00m, issueDate: _sales.Today);
        await SwitchCustomerAsync(customer, false);

        var refused = await _sales.PostAsync(draft);

        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        using var problem = JsonDocument.Parse(await refused.Content.ReadAsStringAsync(Ct));
        Assert.Equal("sales.invoice_customer_off", problem.RootElement.GetProperty("code").GetString());
        Assert.Equal("Acme Sp. z o.o.", problem.RootElement.GetProperty("customerName").GetString());
        Assert.False(problem.RootElement.GetProperty("fromOrder").GetBoolean());
        Assert.Equal(
            "Acme Sp. z o.o. is switched off. Choose another customer and save the draft, or turn Acme Sp. z o.o. on again and post it.",
            problem.RootElement.GetProperty("title").GetString());
        var kept = await _sales.Client.GetFromJsonAsync<JsonElement>($"/api/sales/invoices/{draft}", Ct);
        Assert.Equal("draft", kept.GetProperty("status").GetString());
        Assert.Equal(JsonValueKind.Null, kept.GetProperty("number").ValueKind);
        Assert.Equal(9m, await _sales.StockAsync(warehouse, product));

        // A return is owed to a customer switched off all the same.
        var note = await _sales.PostJsonAsync(
            $"/api/sales/invoices/{sold}/credit-notes",
            new { issueDate = _sales.Today, lines = new[] { new { invoiceLineId = line, quantity = "1" } } });
        Assert.True(note.StatusCode == HttpStatusCode.Created, await note.Content.ReadAsStringAsync(Ct));
        await _sales.PostAndReadAsync((await note.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid());

        await SwitchCustomerAsync(customer, true);
        Assert.Equal($"FV/{_sales.Today[..4]}/0002", (await _sales.PostAndReadAsync(draft)).GetProperty("number").GetString());
    }

    private async Task SwitchCustomerAsync(Guid customer, bool on)
    {
        var record = await _sales.Client.GetFromJsonAsync<JsonElement>($"/api/metadata/records/customer/{customer}", Ct);
        var saved = await _sales.PutJsonAsync(
            $"/api/metadata/records/customer/{customer}",
            new
            {
                version = record.GetProperty("version").GetInt32(),
                data = new { name = "Acme Sp. z o.o.", kind = "legal", country = "PL", taxId = "1111111111", isActive = on },
            });
        Assert.True(saved.IsSuccessStatusCode, await saved.Content.ReadAsStringAsync(Ct));
    }

    [Fact]
    public async Task A_refused_posting_leaves_the_number_the_stock_and_the_event_untouched()
    {
        var warehouse = await _sales.CreateWarehouseAsync();
        var customer = await _sales.CreateCustomerAsync();
        var product = await _sales.CreateProductAsync();
        await _sales.ReceiveAsync(warehouse, product, 2m, 10.00m);

        // Dated today: the refusal of what is short now. A sale dated earlier is BackDatedStockTests'.
        var tooLarge = await _sales.DraftAsync(customer, warehouse, product, 3m, 20.00m, issueDate: _sales.Today);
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
        var accepted = await _sales.DraftAsync(customer, warehouse, product, 1m, 20.00m, issueDate: _sales.Today);
        JsonElement acceptedPosting = default;
        var posting = await _sales.TrackedAsync(async () =>
        {
            acceptedPosting = await _sales.PostAndReadAsync(accepted);
        });
        Assert.Equal($"FV/{_sales.Today[..4]}/0001", acceptedPosting.GetProperty("number").GetString());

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
                issueDate = _sales.Today,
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
    public async Task The_stock_check_refuses_what_posting_refuses_and_writes_nothing()
    {
        var warehouse = await _sales.CreateWarehouseAsync();
        var customer = await _sales.CreateCustomerAsync();
        var service = await _sales.CreateProductAsync("S-1", "service");
        var first = await _sales.CreateProductAsync();
        var second = await _sales.CreateProductAsync("P-2");
        await _sales.ReceiveAsync(warehouse, first, 2m, 10.00m);
        // Two lines of the same goods: the second finds what the first left.
        object Sale(params (Guid Product, string Quantity)[] lines) => new
        {
            customerId = customer,
            warehouseId = warehouse,
            issueDate = _sales.Today,
            lines = lines.Select(line => new { productId = line.Product, quantity = line.Quantity, unitPrice = "20", discountPercent = "0" }),
        };
        var tooMuch = Sale((service, "1"), (first, "1"), (first, "2"), (second, "1"));

        var unsaved = await _sales.PostJsonAsync("/api/sales/invoices/stock-check", tooMuch);

        Assert.Equal(HttpStatusCode.Conflict, unsaved.StatusCode);
        var check = await unsaved.Content.ReadFromJsonAsync<JsonElement>(Ct);
        Assert.Equal("inventory.insufficient_stock", check.GetProperty("code").GetString());
        Assert.Equal(
            ["/lines/2/quantity", "/lines/3/quantity"],
            check.GetProperty("errors").EnumerateObject().Select(field => field.Name));
        // No draft, and no empty balance for goods the warehouse never had.
        Assert.Equal(0L, await CountAsync("SELECT count(*) FROM sales.invoices WHERE tenant_id = @tenant", second));
        Assert.Equal(0L, await CountAsync("SELECT count(*) FROM inventory.stock_balances WHERE tenant_id = @tenant AND product_id = @product", second));

        var created = await _sales.PostJsonAsync("/api/sales/invoices", tooMuch);
        var id = (await created.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();
        var stored = await _sales.PostJsonAsync($"/api/sales/invoices/{id}/stock-check", new { });
        var refused = await _sales.PostAsync(id);

        var posting = await refused.Content.ReadFromJsonAsync<JsonElement>(Ct);
        var draft = await stored.Content.ReadFromJsonAsync<JsonElement>(Ct);
        Assert.Equal(HttpStatusCode.Conflict, stored.StatusCode);
        Assert.Equal(posting.GetProperty("title").GetString(), draft.GetProperty("title").GetString());
        Assert.Equal(posting.GetProperty("errors").GetRawText(), check.GetProperty("errors").GetRawText());
        Assert.Equal(posting.GetProperty("shortages").GetRawText(), check.GetProperty("shortages").GetRawText());
        Assert.Equal(posting.GetProperty("shortages").GetRawText(), draft.GetProperty("shortages").GetRawText());

        var enough = Sale((service, "1"), (first, "2"));
        Assert.Equal(HttpStatusCode.NoContent, (await _sales.PostJsonAsync("/api/sales/invoices/stock-check", enough)).StatusCode);
        Assert.Equal(2m, await _sales.StockAsync(warehouse, first));
    }

    [Fact]
    public async Task The_stock_check_judges_an_earlier_date_as_posting_does()
    {
        var warehouse = await _sales.CreateWarehouseAsync();
        var customer = await _sales.CreateCustomerAsync();
        var service = await _sales.CreateProductAsync("S-1", "service");
        var first = await _sales.CreateProductAsync();
        var second = await _sales.CreateProductAsync("P-2");
        // Enough is here today, and none of it was here on the sale's date.
        await _sales.ReceiveAsync(warehouse, first, 5m, 10.00m, _sales.Today);
        await _sales.ReceiveAsync(warehouse, second, 5m, 10.00m, _sales.Today);
        var sale = new
        {
            customerId = customer,
            warehouseId = warehouse,
            issueDate = "2026-11-28",
            lines = new[] { service, first, second }
                .Select(product => new { productId = product, quantity = "1", unitPrice = "20", discountPercent = "0" }),
        };

        var unsaved = await _sales.PostJsonAsync("/api/sales/invoices/stock-check", sale);
        var created = await _sales.PostJsonAsync("/api/sales/invoices", sale);
        var id = (await created.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();
        var stored = await _sales.PostJsonAsync($"/api/sales/invoices/{id}/stock-check", new { });
        var refused = await _sales.PostAsync(id);

        Assert.Equal(HttpStatusCode.Conflict, unsaved.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, stored.StatusCode);
        var check = await unsaved.Content.ReadFromJsonAsync<JsonElement>(Ct);
        var draft = await stored.Content.ReadFromJsonAsync<JsonElement>(Ct);
        var posting = await refused.Content.ReadFromJsonAsync<JsonElement>(Ct);
        Assert.Equal("inventory.short_on_date", posting.GetProperty("code").GetString());
        Assert.Equal("inventory.short_on_date", check.GetProperty("code").GetString());
        Assert.Equal(posting.GetProperty("title").GetString(), draft.GetProperty("title").GetString());
        Assert.Equal(posting.GetProperty("errors").GetRawText(), check.GetProperty("errors").GetRawText());
        // Each fault at its own line of the sale, the service line counted.
        Assert.Equal([1, 2], check.GetProperty("dateFaults").EnumerateArray().Select(fault => fault.GetProperty("line").GetInt32()));
        Assert.Equal(posting.GetProperty("dateFaults").GetRawText(), check.GetProperty("dateFaults").GetRawText());
        Assert.Equal(posting.GetProperty("dateFaults").GetRawText(), draft.GetProperty("dateFaults").GetRawText());
    }

    [Fact]
    public async Task The_stock_check_of_a_short_draft_in_a_closed_period_refuses_the_date_as_posting_does()
    {
        var warehouse = await _sales.CreateWarehouseAsync();
        var customer = await _sales.CreateCustomerAsync();
        var product = await _sales.CreateProductAsync();
        var yesterday = _sales.TodayPlus(-1);
        var sale = new
        {
            customerId = customer,
            warehouseId = warehouse,
            issueDate = yesterday,
            lines = new[] { new { productId = product, quantity = "1", unitPrice = "20", discountPercent = "0" } },
        };
        var created = await _sales.PostJsonAsync("/api/sales/invoices", sale);
        var id = (await created.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();
        var closed = await _sales.PutJsonAsync("/api/identity/company/closed-until", new { closedUntil = yesterday });
        Assert.Equal(HttpStatusCode.NoContent, closed.StatusCode);

        var checkedDraft = await _sales.PostJsonAsync($"/api/sales/invoices/{id}/stock-check", new { });
        var refused = await _sales.PostAsync(id);
        // The screen asks this way about a sale that is new or changed.
        var unsaved = await _sales.PostJsonAsync("/api/sales/invoices/stock-check", sale);

        var posting = await refused.Content.ReadFromJsonAsync<JsonElement>(Ct);
        var draft = await checkedDraft.Content.ReadFromJsonAsync<JsonElement>(Ct);
        var check = await unsaved.Content.ReadFromJsonAsync<JsonElement>(Ct);
        Assert.Equal("identity.period_closed", posting.GetProperty("code").GetString());
        Assert.Equal("identity.period_closed", draft.GetProperty("code").GetString());
        Assert.Equal(refused.StatusCode, checkedDraft.StatusCode);
        Assert.Equal("identity.period_closed", check.GetProperty("code").GetString());
        Assert.Equal(["/issueDate"], check.GetProperty("errors").EnumerateObject().Select(field => field.Name));
    }

    [Fact]
    public async Task The_stock_check_of_a_short_sale_dated_after_today_refuses_the_date_as_posting_does()
    {
        var warehouse = await _sales.CreateWarehouseAsync();
        var customer = await _sales.CreateCustomerAsync();
        var product = await _sales.CreateProductAsync();
        var sale = new
        {
            customerId = customer,
            warehouseId = warehouse,
            issueDate = _sales.TodayPlus(1),
            lines = new[] { new { productId = product, quantity = "1", unitPrice = "20", discountPercent = "0" } },
        };

        var unsaved = await _sales.PostJsonAsync("/api/sales/invoices/stock-check", sale);
        var created = await _sales.PostJsonAsync("/api/sales/invoices", sale);
        var id = (await created.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();
        var stored = await _sales.PostJsonAsync($"/api/sales/invoices/{id}/stock-check", new { });
        var refused = await _sales.PostAsync(id);

        var posting = await refused.Content.ReadFromJsonAsync<JsonElement>(Ct);
        var check = await unsaved.Content.ReadFromJsonAsync<JsonElement>(Ct);
        var draft = await stored.Content.ReadFromJsonAsync<JsonElement>(Ct);
        Assert.Equal("sales.issue_date_out_of_order", posting.GetProperty("code").GetString());
        Assert.Equal("sales.issue_date_out_of_order", check.GetProperty("code").GetString());
        Assert.Equal("sales.issue_date_out_of_order", draft.GetProperty("code").GetString());
        Assert.Equal(refused.StatusCode, unsaved.StatusCode);
        Assert.Equal(refused.StatusCode, stored.StatusCode);
    }

    [Fact]
    public async Task The_stock_check_tells_nothing_of_a_warehouse_the_member_does_not_see()
    {
        var mine = await WarehouseAsync(_sales.Client);
        var other = await WarehouseAsync(_sales.Client);
        var customer = await _sales.CreateCustomerAsync();
        var product = await _sales.CreateProductAsync();
        var draft = await _sales.DraftAsync(customer, other, product, 1m, 20.00m);
        var seller = await MemberAsync(_sales.Handler, _sales.Client, "Sales");
        await RestrictAsync(_sales.Handler, seller.Email, mine);

        var onScreen = await BffHarness.PostJsonAsync(seller.Browser, "/api/sales/invoices/stock-check", new
        {
            customerId = customer,
            warehouseId = other,
            issueDate = "2026-11-28",
            lines = new[] { new { productId = product, quantity = "1", unitPrice = "20", discountPercent = "0" } },
        });
        var stored = await BffHarness.PostJsonAsync(seller.Browser, $"/api/sales/invoices/{draft}/stock-check", new { });

        await AssertProblemAsync(HttpStatusCode.Forbidden, "access.out_of_scope", onScreen);
        await AssertProblemAsync(HttpStatusCode.NotFound, "sales.invoice_not_found", stored);
    }

    private async Task<long> CountAsync(string sql, Guid product)
    {
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(_sales.Handler.OwnerConnectionString, Ct);
        await using var command = new NpgsqlCommand(sql, owner);
        command.Parameters.AddWithValue("tenant", _sales.Tenant.Value);
        command.Parameters.AddWithValue("product", product);
        return (long)(await command.ExecuteScalarAsync(Ct))!;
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
