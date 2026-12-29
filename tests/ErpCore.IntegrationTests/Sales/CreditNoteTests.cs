using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ErpCore.IntegrationTests.Auth;
using ErpCore.Modules.Sales.Contracts;

namespace ErpCore.IntegrationTests.Sales;

/// <summary>
/// The credit note: a KOR document that returns the goods at the cost the invoice issued them at -- not the average that a later
/// receipt may have changed -- refuses to credit more than was invoiced, and never exceeds the invoice line by line.
/// </summary>
public sealed class CreditNoteTests(PostgresFixture postgres) : IAsyncLifetime, IClassFixture<PostgresFixture>
{
    private SalesHarness _sales = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _sales = new SalesHarness(postgres, "sales-credit");
        await _sales.InitializeAsync();
    }

    public async ValueTask DisposeAsync() => await _sales.DisposeAsync();

    [Fact]
    public async Task A_credit_note_returns_the_goods_at_the_invoice_cost()
    {
        var warehouse = await _sales.CreateWarehouseAsync();
        var customer = await _sales.CreateCustomerAsync();
        var product = await _sales.CreateProductAsync();
        await _sales.ReceiveAsync(warehouse, product, 10m, 10.00m);

        var invoice = await _sales.DraftAsync(customer, warehouse, product, 3m, 20.00m);
        var postedInvoice = await _sales.PostAndReadAsync(invoice);
        var invoiceLine = postedInvoice.GetProperty("lines").EnumerateArray().Single().GetProperty("id").GetGuid();

        // A second receipt moves the average to 10.75; the credit note still returns the goods at the invoice's own 10.00.
        await _sales.ReceiveAsync(warehouse, product, 10m, 11.50m);

        var created = await _sales.Handler.PostJsonAsync(
            $"/api/sales/invoices/{invoice}/credit-notes",
            new { issueDate = "2026-11-28", lines = new[] { new { invoiceLineId = invoiceLine, quantity = "1" } } });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var note = await created.Content.ReadFromJsonAsync<JsonElement>(Ct);
        Assert.Equal("credit_note", note.GetProperty("kind").GetString());

        var posted = await _sales.PostAndReadAsync(note.GetProperty("id").GetGuid());
        Assert.Equal("KOR/2026/0001", posted.GetProperty("number").GetString());
        Assert.Equal(8m + 10m, await _sales.StockAsync(warehouse, product));

        var creditedLine = posted.GetProperty("lines").EnumerateArray().Single();
        Assert.Equal(10.0000m, SalesHarness.Amount(creditedLine.GetProperty("unitCost")));
    }

    [Fact]
    public async Task A_credit_preview_shows_the_drafts_own_amounts_and_writes_nothing()
    {
        var warehouse = await _sales.CreateWarehouseAsync();
        var customer = await _sales.CreateCustomerAsync();
        var product = await _sales.CreateProductAsync();
        await _sales.ReceiveAsync(warehouse, product, 7m, 0.50m);

        // 7 × 1.99 at 23 %: one unit alone rounds to 0.46 VAT, but the difference of the two invoice states is what is credited.
        var invoice = await _sales.DraftAsync(customer, warehouse, product, 7m, 1.99m);
        var posted = await _sales.PostAndReadAsync(invoice);
        var line = posted.GetProperty("lines").EnumerateArray().Single().GetProperty("id").GetGuid();
        var body = new { issueDate = "2026-11-28", kind = "return", lines = new[] { new { invoiceLineId = line, quantity = "3" } } };

        var previewed = await _sales.Handler.PostJsonAsync($"/api/sales/invoices/{invoice}/credit-notes/preview", body);
        Assert.Equal(HttpStatusCode.OK, previewed.StatusCode);
        var preview = await previewed.Content.ReadFromJsonAsync<JsonElement>(Ct);

        var listed = await _sales.Handler.Client.GetAsync($"/api/sales/invoices?correctsInvoiceId={invoice}", Ct);
        Assert.Equal(0, (await listed.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetArrayLength());

        var created = await _sales.Handler.PostJsonAsync($"/api/sales/invoices/{invoice}/credit-notes", body);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var note = await created.Content.ReadFromJsonAsync<JsonElement>(Ct);
        foreach (var amount in new[] { "net", "vat", "gross", "currency" })
        {
            Assert.Equal(note.GetProperty(amount).GetString(), preview.GetProperty(amount).GetString());
        }

        var tooMany = await _sales.Handler.PostJsonAsync(
            $"/api/sales/invoices/{invoice}/credit-notes/preview",
            new { issueDate = "2026-11-28", lines = new[] { new { invoiceLineId = line, quantity = "8" } } });
        Assert.Equal(HttpStatusCode.BadRequest, tooMany.StatusCode);
        Assert.Equal("sales.credit_exceeds_invoiced", await SalesHarness.CodeOf(tooMany));
    }

    [Fact]
    public async Task Seven_one_unit_credits_sum_to_the_invoices_vat_by_the_difference_method()
    {
        var warehouse = await _sales.CreateWarehouseAsync();
        var customer = await _sales.CreateCustomerAsync();
        var product = await _sales.CreateProductAsync();
        await _sales.ReceiveAsync(warehouse, product, 7m, 0.50m);

        // The plan's example: 7 × 1.99 at 23 %, VAT 3.20. Per-credit rounding would add up to 3.22.
        var invoice = await _sales.DraftAsync(customer, warehouse, product, 7m, 1.99m);
        var posted = await _sales.PostAndReadAsync(invoice);
        Assert.Equal("3.20", posted.GetProperty("vat").GetString());
        var line = posted.GetProperty("lines").EnumerateArray().Single().GetProperty("id").GetGuid();

        var vat = 0m;
        for (var credit = 1; credit <= 7; credit++)
        {
            var created = await _sales.Handler.PostJsonAsync(
                $"/api/sales/invoices/{invoice}/credit-notes",
                new { issueDate = "2026-11-28", lines = new[] { new { invoiceLineId = line, quantity = "1" } } });
            Assert.Equal(HttpStatusCode.Created, created.StatusCode);
            var noteId = (await created.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();
            var note = await _sales.PostAndReadAsync(noteId);
            vat += SalesHarness.Amount(note.GetProperty("vat"));
        }

        Assert.Equal(3.20m, vat);
    }

    [Fact]
    public async Task Two_drafts_over_the_same_remaining_units_produce_one_credit_note()
    {
        var warehouse = await _sales.CreateWarehouseAsync();
        var customer = await _sales.CreateCustomerAsync();
        var product = await _sales.CreateProductAsync();
        await _sales.ReceiveAsync(warehouse, product, 3m, 10.00m);

        var invoice = await _sales.DraftAsync(customer, warehouse, product, 3m, 20.00m);
        var posted = await _sales.PostAndReadAsync(invoice);
        var line = posted.GetProperty("lines").EnumerateArray().Single().GetProperty("id").GetGuid();

        var first = await CreditDraftAsync(invoice, line, "2");
        var second = await CreditDraftAsync(invoice, line, "2");

        // Each draft looked fine alone; the advisory lock on the corrected invoice makes the second posting see the first.
        var responses = await Task.WhenAll(_sales.PostAsync(first), _sales.PostAsync(second));

        Assert.Single(responses, response => response.StatusCode == HttpStatusCode.OK);
        var refused = Assert.Single(responses, response => response.StatusCode == HttpStatusCode.BadRequest);
        Assert.Equal("sales.credit_exceeds_invoiced", await SalesHarness.CodeOf(refused));
        Assert.Equal(2m, await _sales.StockAsync(warehouse, product));

        // The refused posting rolled its number back with its transaction: the next note takes 0002, not 0003.
        var next = await CreditDraftAsync(invoice, line, "1");
        Assert.Equal("KOR/2026/0002", (await _sales.PostAndReadAsync(next)).GetProperty("number").GetString());
    }

    [Fact]
    public async Task A_credit_note_dated_before_its_invoice_is_refused_at_create_and_at_post()
    {
        var warehouse = await _sales.CreateWarehouseAsync();
        var customer = await _sales.CreateCustomerAsync();
        var product = await _sales.CreateProductAsync();
        await _sales.ReceiveAsync(warehouse, product, 3m, 10.00m);

        var invoice = await _sales.DraftAsync(customer, warehouse, product, 3m, 20.00m);
        var posted = await _sales.PostAndReadAsync(invoice);
        var line = posted.GetProperty("lines").EnumerateArray().Single().GetProperty("id").GetGuid();

        var refused = await _sales.Handler.PostJsonAsync(
            $"/api/sales/invoices/{invoice}/credit-notes",
            new { issueDate = "2026-11-27", lines = new[] { new { invoiceLineId = line, quantity = "1" } } });
        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        Assert.Equal("sales.credit_note_before_invoice", await SalesHarness.CodeOf(refused));

        // A draft written before the rule: the same day is accepted at create, then its date is moved behind the service's back.
        var note = await CreditDraftAsync(invoice, line, "1");
        await using (var owner = await TestDatabase.OpenOwnerConnectionAsync(_sales.Handler.OwnerConnectionString, Ct))
        {
            await TestDatabase.ExecuteAsync(owner, $"SELECT set_config('app.tenant_id', '{_sales.Tenant.Value}', false)", Ct);
            await TestDatabase.ExecuteAsync(owner, $"UPDATE sales.invoices SET issue_date = DATE '2026-11-27' WHERE id = '{note}'", Ct);
        }

        var late = await _sales.PostAsync(note);
        Assert.Equal(HttpStatusCode.BadRequest, late.StatusCode);
        Assert.Equal("sales.credit_note_before_invoice", await SalesHarness.CodeOf(late));
        var after = await _sales.Handler.Client.GetFromJsonAsync<JsonElement>($"/api/sales/invoices/{note}", Ct);
        Assert.Equal("draft", after.GetProperty("status").GetString());
        Assert.Equal(0m, await _sales.StockAsync(warehouse, product));
    }

    private async Task<Guid> CreditDraftAsync(Guid invoice, Guid line, string quantity)
    {
        var created = await _sales.Handler.PostJsonAsync(
            $"/api/sales/invoices/{invoice}/credit-notes",
            new { issueDate = "2026-11-28", lines = new[] { new { invoiceLineId = line, quantity } } });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        return (await created.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();
    }

    [Fact]
    public async Task Crediting_more_than_was_invoiced_is_refused()
    {
        var warehouse = await _sales.CreateWarehouseAsync();
        var customer = await _sales.CreateCustomerAsync();
        var product = await _sales.CreateProductAsync();
        await _sales.ReceiveAsync(warehouse, product, 10m, 10.00m);

        var invoice = await _sales.DraftAsync(customer, warehouse, product, 3m, 20.00m);
        var postedInvoice = await _sales.PostAndReadAsync(invoice);
        var invoiceLine = postedInvoice.GetProperty("lines").EnumerateArray().Single().GetProperty("id").GetGuid();

        var created = await _sales.Handler.PostJsonAsync(
            $"/api/sales/invoices/{invoice}/credit-notes",
            new { issueDate = "2026-11-28", lines = new[] { new { invoiceLineId = invoiceLine, quantity = "1" } } });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var noteId = (await created.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();
        await _sales.PostAndReadAsync(noteId);

        var tooMany = await _sales.Handler.PostJsonAsync(
            $"/api/sales/invoices/{invoice}/credit-notes",
            new { issueDate = "2026-11-28", lines = new[] { new { invoiceLineId = invoiceLine, quantity = "3" } } });

        Assert.Equal(HttpStatusCode.BadRequest, tooMany.StatusCode);
        Assert.Equal("sales.credit_exceeds_invoiced", await SalesHarness.CodeOf(tooMany));
    }

    [Fact]
    public async Task A_return_naming_one_invoice_line_twice_is_refused_and_writes_nothing() // GH #679: was a 500
    {
        var warehouse = await _sales.CreateWarehouseAsync();
        var customer = await _sales.CreateCustomerAsync();
        var product = await _sales.CreateProductAsync();
        await _sales.ReceiveAsync(warehouse, product, 10m, 10.00m);

        var invoice = await _sales.DraftAsync(customer, warehouse, product, 3m, 20.00m);
        var postedInvoice = await _sales.PostAndReadAsync(invoice);
        var invoiceLine = postedInvoice.GetProperty("lines").EnumerateArray().Single().GetProperty("id").GetGuid();
        var headers = new Dictionary<string, string> { ["Idempotency-Key"] = Guid.NewGuid().ToString() };
        var rowsBefore = await DocumentRowsAsync();
        var stockBefore = await _sales.StockAsync(warehouse, product);

        var twice = await BffHarness.PostJsonAsync(
            _sales.Client,
            $"/api/sales/invoices/{invoice}/credit-notes",
            new
            {
                issueDate = "2026-11-28",
                lines = new[] { new { invoiceLineId = invoiceLine, quantity = "1" }, new { invoiceLineId = invoiceLine, quantity = "1" } },
            },
            headers);

        Assert.Equal(HttpStatusCode.BadRequest, twice.StatusCode);
        Assert.Equal("sales.lines_invalid", await SalesHarness.CodeOf(twice));
        Assert.Equal(rowsBefore, await DocumentRowsAsync());
        Assert.Equal(stockBefore, await _sales.StockAsync(warehouse, product));

        // A refusal is the key's answer (IdempotencyFilter stores a 4xx), so a retry replays it; a corrected request takes a new key.
        var replay = await BffHarness.PostJsonAsync(
            _sales.Client,
            $"/api/sales/invoices/{invoice}/credit-notes",
            new { issueDate = "2026-11-28", lines = new[] { new { invoiceLineId = invoiceLine, quantity = "1" } } },
            headers);
        Assert.Equal(HttpStatusCode.BadRequest, replay.StatusCode);
        Assert.True(replay.Headers.TryGetValues("Idempotent-Replay", out _));
        Assert.Equal(rowsBefore, await DocumentRowsAsync());

        var once = await _sales.PostJsonAsync(
            $"/api/sales/invoices/{invoice}/credit-notes",
            new { issueDate = "2026-11-28", lines = new[] { new { invoiceLineId = invoiceLine, quantity = "1" } } });
        Assert.Equal(HttpStatusCode.Created, once.StatusCode);
    }

    [Fact]
    public async Task One_product_on_two_invoice_lines_is_returned_from_each_line_at_its_own_price()
    {
        var warehouse = await _sales.CreateWarehouseAsync();
        var customer = await _sales.CreateCustomerAsync();
        var product = await _sales.CreateProductAsync();
        await _sales.ReceiveAsync(warehouse, product, 10m, 5.00m);

        var draft = await _sales.PostJsonAsync(
            "/api/sales/invoices",
            new
            {
                customerId = customer,
                issueDate = "2026-11-28",
                warehouseId = warehouse,
                lines = new[]
                {
                    new { productId = product, quantity = "2", unitPrice = "10.00", discountPercent = "0" },
                    new { productId = product, quantity = "2", unitPrice = "12.00", discountPercent = "0" },
                },
            });
        Assert.Equal(HttpStatusCode.Created, draft.StatusCode);
        var invoice = (await draft.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();
        var lines = (await _sales.PostAndReadAsync(invoice)).GetProperty("lines").EnumerateArray().ToArray();

        var created = await _sales.PostJsonAsync(
            $"/api/sales/invoices/{invoice}/credit-notes",
            new
            {
                issueDate = "2026-11-28",
                lines = lines.Select(line => new { invoiceLineId = line.GetProperty("id").GetGuid(), quantity = "1" }).ToArray(),
            });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var posted = await _sales.PostAndReadAsync((await created.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid());

        var nets = posted.GetProperty("lines").EnumerateArray().Select(line => Math.Abs(SalesHarness.Amount(line.GetProperty("net")))).Order().ToArray();
        Assert.Equal([10.00m, 12.00m], nets);
        Assert.Equal(10m - 4m + 2m, await _sales.StockAsync(warehouse, product));
    }

    private async Task<long> DocumentRowsAsync()
    {
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(_sales.Handler.OwnerConnectionString, Ct);
        return await TestDatabase.CountAsync(
            owner,
            $"SELECT ((SELECT count(*) FROM sales.invoices WHERE tenant_id = '{_sales.Tenant.Value}') "
                + $"+ (SELECT count(*) FROM sales.invoice_lines WHERE tenant_id = '{_sales.Tenant.Value}') "
                + $"+ (SELECT coalesce(sum(last_value), 0) FROM numbering.number_series WHERE tenant_id = '{_sales.Tenant.Value}'))::bigint",
            Ct);
    }

    [Fact]
    public async Task A_draft_invoice_is_not_corrected_with_a_credit_note()
    {
        var warehouse = await _sales.CreateWarehouseAsync();
        var customer = await _sales.CreateCustomerAsync();
        var product = await _sales.CreateProductAsync();

        var invoice = await _sales.DraftAsync(customer, warehouse, product, 1m, 20.00m);
        var draft = await _sales.Client.GetFromJsonAsync<JsonElement>($"/api/sales/invoices/{invoice}", Ct);
        var line = draft.GetProperty("lines").EnumerateArray().Single().GetProperty("id").GetGuid();

        var refused = await _sales.Handler.PostJsonAsync(
            $"/api/sales/invoices/{invoice}/credit-notes",
            new { issueDate = "2026-11-28", lines = new[] { new { invoiceLineId = line, quantity = "1" } } });

        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        Assert.Equal("sales.invoice_not_posted", await SalesHarness.CodeOf(refused));
    }
}
