using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace ErpCore.IntegrationTests.Sales;

/// <summary>
/// The price-change kind of credit note (art. 163). It lowers the price of what is still on the invoice, moves no stock,
/// adds no quantity to the sales report, and a later return or price change starts from the latest posted price. A draft priced
/// against a state another note has since changed is refused at posting (sales.credit_stale), and the credits together never exceed
/// the invoice.
/// </summary>
public sealed class PriceCreditNoteTests(PostgresFixture postgres) : IAsyncLifetime, IClassFixture<PostgresFixture>
{
    private SalesHarness _sales = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _sales = new SalesHarness(postgres, "sales-price-credit");
        await _sales.InitializeAsync();
    }

    public async ValueTask DisposeAsync() => await _sales.DisposeAsync();

    [Fact]
    public async Task A_price_change_credits_the_difference_and_moves_no_stock()
    {
        var (invoice, line, warehouse, product) = await PostedInvoiceAsync(3m, 20.00m);

        var draft = await PriceDraftAsync(invoice, line, "17.50");
        Assert.Equal("price", draft.GetProperty("creditKind").GetString());
        var draftLine = draft.GetProperty("lines").EnumerateArray().Single();
        Assert.Equal(3m, SalesHarness.Amount(draftLine.GetProperty("quantity")));
        Assert.Equal(20.00m, SalesHarness.Amount(draftLine.GetProperty("unitPrice")));
        Assert.Equal(17.50m, SalesHarness.Amount(draftLine.GetProperty("newUnitPrice")));

        var posted = await _sales.PostAndReadAsync(draft.GetProperty("id").GetGuid());

        // 3 × 20.00 = 60.00 / 13.80; 3 × 17.50 = 52.50 / 12.08. The note is the difference: 7.50 net, 1.72 VAT.
        Assert.Equal(7.50m, SalesHarness.Amount(posted.GetProperty("net")));
        Assert.Equal(1.72m, SalesHarness.Amount(posted.GetProperty("vat")));
        Assert.Equal(9.22m, SalesHarness.Amount(posted.GetProperty("gross")));
        Assert.Equal(0m, SalesHarness.Amount(posted.GetProperty("cost")));
        Assert.Equal(7m, await _sales.StockAsync(warehouse, product));

        var pdf = await _sales.Client.GetAsync($"/api/sales/invoices/{posted.GetProperty("id").GetGuid()}/pdf", Ct);
        Assert.Equal(HttpStatusCode.OK, pdf.StatusCode);
    }

    [Fact]
    public async Task A_credit_note_prints_no_payment_due_date()
    {
        var (invoice, line, _, _) = await PostedInvoiceAsync(3m, 20.00m);
        var price = await _sales.PostAndReadAsync((await PriceDraftAsync(invoice, line, "18.00")).GetProperty("id").GetGuid());
        var returned = await _sales.PostAndReadAsync(await ReturnDraftAsync(invoice, line, "1"));

        // The invoice asks for payment and says by when; the two notes give money back.
        Assert.Contains("Terminpłatności", await PrintedAsync(invoice), StringComparison.Ordinal);
        Assert.DoesNotContain("Terminpłatności", await PrintedAsync(price.GetProperty("id").GetGuid()), StringComparison.Ordinal);
        Assert.DoesNotContain("Terminpłatności", await PrintedAsync(returned.GetProperty("id").GetGuid()), StringComparison.Ordinal);
    }

    /// <summary>The words of a posted document's PDF with the spaces taken out, as the letters come back one by one.</summary>
    private async Task<string> PrintedAsync(Guid document)
    {
        using var pdf = UglyToad.PdfPig.PdfDocument.Open(
            await _sales.Client.GetByteArrayAsync($"/api/sales/invoices/{document}/pdf", Ct));
        return string.Concat(pdf.GetPages().SelectMany(page => page.Letters).SelectMany(letter => letter.Value)
            .Where(character => !char.IsWhiteSpace(character)));
    }

    [Fact]
    public async Task A_price_change_adds_no_quantity_to_the_sales_report()
    {
        var (invoice, line, _, product) = await PostedInvoiceAsync(3m, 20.00m);
        await _sales.PostAndReadAsync((await PriceDraftAsync(invoice, line, "15.00")).GetProperty("id").GetGuid());

        var report = await _sales.Client.GetFromJsonAsync<JsonElement>(
            "/api/reporting/sales?from=2026-11-01&to=2026-11-30&groupBy=product", Ct);
        var row = report.GetProperty("rows").EnumerateArray().Single(candidate => candidate.GetProperty("key").GetString() == product.ToString("N"));

        // The money goes down by the credit; the units sold stay three.
        Assert.Equal(3m, SalesHarness.Amount(row.GetProperty("quantity")));
        Assert.Equal(45.00m, SalesHarness.Amount(row.GetProperty("net")));
    }

    [Fact]
    public async Task A_price_change_is_not_returned_quantity_so_the_whole_line_can_still_come_back()
    {
        var (invoice, line, warehouse, product) = await PostedInvoiceAsync(3m, 20.00m);
        await _sales.PostAndReadAsync((await PriceDraftAsync(invoice, line, "18.00")).GetProperty("id").GetGuid());

        var returned = await _sales.PostAndReadAsync(await ReturnDraftAsync(invoice, line, "3"));

        Assert.Equal(3m, SalesHarness.Amount(returned.GetProperty("lines").EnumerateArray().Single().GetProperty("quantity")));
        Assert.Equal(10m, await _sales.StockAsync(warehouse, product));
    }

    [Fact]
    public async Task A_return_after_a_price_change_is_credited_at_the_latest_price()
    {
        var (invoice, line, _, _) = await PostedInvoiceAsync(3m, 20.00m);
        await _sales.PostAndReadAsync((await PriceDraftAsync(invoice, line, "15.00")).GetProperty("id").GetGuid());

        var returned = await _sales.PostAndReadAsync(await ReturnDraftAsync(invoice, line, "1"));

        // One unit at 15.00, not at the invoice's 20.00: 3 × 15 = 45.00 / 10.35 before, 2 × 15 = 30.00 / 6.90 after.
        Assert.Equal(15.00m, SalesHarness.Amount(returned.GetProperty("lines").EnumerateArray().Single().GetProperty("unitPrice")));
        Assert.Equal(15.00m, SalesHarness.Amount(returned.GetProperty("net")));
        Assert.Equal(3.45m, SalesHarness.Amount(returned.GetProperty("vat")));
    }

    [Fact]
    public async Task A_mixed_sequence_credits_exactly_the_original_value_minus_the_final_value()
    {
        var (invoice, line, _, _) = await PostedInvoiceAsync(7m, 1.99m);

        var gross = 0m;
        gross += Gross(await _sales.PostAndReadAsync(await ReturnDraftAsync(invoice, line, "2")));
        gross += Gross(await _sales.PostAndReadAsync((await PriceDraftAsync(invoice, line, "1.49")).GetProperty("id").GetGuid()));
        gross += Gross(await _sales.PostAndReadAsync(await ReturnDraftAsync(invoice, line, "1")));
        gross += Gross(await _sales.PostAndReadAsync((await PriceDraftAsync(invoice, line, "0.99")).GetProperty("id").GetGuid()));

        // Invoice: 7 × 1.99 = 13.93 + 3.20 = 17.13. What is left: 4 × 0.99 = 3.96 + 0.91 = 4.87. The credits are the difference.
        Assert.Equal(17.13m - 4.87m, gross);

        var balance = await _sales.Client.GetFromJsonAsync<JsonElement>($"/api/sales/invoices/{invoice}", Ct);
        Assert.Equal(17.13m, SalesHarness.Amount(balance.GetProperty("gross")));
    }

    [Fact]
    public async Task A_price_draft_that_went_stale_is_refused_at_posting()
    {
        var (invoice, line, _, _) = await PostedInvoiceAsync(3m, 20.00m);

        var first = (await PriceDraftAsync(invoice, line, "18.00")).GetProperty("id").GetGuid();
        var second = (await PriceDraftAsync(invoice, line, "17.00")).GetProperty("id").GetGuid();
        await _sales.PostAndReadAsync(first);

        // The second draft lowered 20.00; the line is at 18.00 now. Posting it would credit 18 → 17 under a line that says 20.
        var refused = await _sales.PostAsync(second);

        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        Assert.Equal("sales.credit_stale", await SalesHarness.CodeOf(refused));
    }

    [Fact]
    public async Task A_price_draft_after_a_return_on_its_line_is_refused_at_posting()
    {
        var (invoice, line, _, _) = await PostedInvoiceAsync(3m, 20.00m);

        var price = (await PriceDraftAsync(invoice, line, "18.00")).GetProperty("id").GetGuid();
        await _sales.PostAndReadAsync(await ReturnDraftAsync(invoice, line, "1"));

        var refused = await _sales.PostAsync(price);

        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        Assert.Equal("sales.credit_stale", await SalesHarness.CodeOf(refused));
    }

    [Fact]
    public async Task A_return_draft_after_a_price_change_on_its_line_is_refused_at_posting()
    {
        var (invoice, line, _, _) = await PostedInvoiceAsync(3m, 20.00m);

        var returned = await ReturnDraftAsync(invoice, line, "1");
        await _sales.PostAndReadAsync((await PriceDraftAsync(invoice, line, "18.00")).GetProperty("id").GetGuid());

        // The return was drafted at 20.00; posting it would credit more for the unit than the invoice still charges.
        var refused = await _sales.PostAsync(returned);

        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        Assert.Equal("sales.credit_stale", await SalesHarness.CodeOf(refused));
    }

    [Fact]
    public async Task A_price_change_that_rounds_to_nothing_is_refused_before_it_can_take_a_number()
    {
        var (invoice, line, _, _) = await PostedInvoiceAsync(1m, 10.004m);

        var refused = await PriceRequestAsync(invoice, line, "10.001");

        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        Assert.Equal("sales.credit_zero", await SalesHarness.CodeOf(refused));
    }

    [Fact]
    public async Task A_price_increase_or_a_price_on_a_fully_returned_line_is_refused()
    {
        var (invoice, line, _, _) = await PostedInvoiceAsync(2m, 20.00m);

        var increase = await PriceRequestAsync(invoice, line, "20.01");
        Assert.Equal(HttpStatusCode.BadRequest, increase.StatusCode);
        Assert.Equal("sales.credit_price_invalid", await SalesHarness.CodeOf(increase));

        await _sales.PostAndReadAsync(await ReturnDraftAsync(invoice, line, "2"));
        var nothingLeft = await PriceRequestAsync(invoice, line, "10.00");
        Assert.Equal(HttpStatusCode.BadRequest, nothingLeft.StatusCode);
        Assert.Equal("sales.credit_exceeds_invoiced", await SalesHarness.CodeOf(nothingLeft));
    }

    [Fact]
    public async Task A_price_line_with_a_quantity_or_a_return_line_with_a_price_is_refused()
    {
        var (invoice, line, _, _) = await PostedInvoiceAsync(2m, 20.00m);

        var withQuantity = await _sales.PostJsonAsync(
            $"/api/sales/invoices/{invoice}/credit-notes",
            new { issueDate = "2026-11-28", kind = "price", lines = new[] { new { invoiceLineId = line, quantity = "1", newUnitPrice = "10" } } });
        Assert.Equal(HttpStatusCode.BadRequest, withQuantity.StatusCode);
        Assert.Equal("sales.lines_invalid", await SalesHarness.CodeOf(withQuantity));

        var withPrice = await _sales.PostJsonAsync(
            $"/api/sales/invoices/{invoice}/credit-notes",
            new { issueDate = "2026-11-28", lines = new[] { new { invoiceLineId = line, quantity = "1", newUnitPrice = "10" } } });
        Assert.Equal(HttpStatusCode.BadRequest, withPrice.StatusCode);
        Assert.Equal("sales.lines_invalid", await SalesHarness.CodeOf(withPrice));

        var unknownKind = await _sales.PostJsonAsync(
            $"/api/sales/invoices/{invoice}/credit-notes",
            new { issueDate = "2026-11-28", kind = "debit", lines = new[] { new { invoiceLineId = line, quantity = "1" } } });
        Assert.Equal(HttpStatusCode.BadRequest, unknownKind.StatusCode);
        Assert.Equal("sales.credit_kind_invalid", await SalesHarness.CodeOf(unknownKind));
    }

    [Fact]
    public async Task A_posted_invoice_line_shows_what_a_credit_note_can_still_take_and_at_which_price()
    {
        var (invoice, line, _, _) = await PostedInvoiceAsync(7m, 1.99m);
        var fresh = await LineAsync(invoice);
        Assert.Equal(7m, SalesHarness.Amount(fresh.GetProperty("creditableQuantity")));
        Assert.Equal(1.99m, SalesHarness.Amount(fresh.GetProperty("currentUnitPrice")));

        await _sales.PostAndReadAsync(await ReturnDraftAsync(invoice, line, "2"));
        await _sales.PostAndReadAsync((await PriceDraftAsync(invoice, line, "1.49")).GetProperty("id").GetGuid());
        var draft = await ReturnDraftAsync(invoice, line, "1");

        // Posted notes only: the unposted return of one unit does not count yet.
        var shown = await LineAsync(invoice);
        Assert.Equal(5m, SalesHarness.Amount(shown.GetProperty("creditableQuantity")));
        Assert.Equal(1.49m, SalesHarness.Amount(shown.GetProperty("currentUnitPrice")));

        // The same numbers the credit-note endpoint enforces: one unit more is refused, the price shown is not a reduction.
        var over = await _sales.PostJsonAsync(
            $"/api/sales/invoices/{invoice}/credit-notes",
            new { issueDate = "2026-11-28", lines = new[] { new { invoiceLineId = line, quantity = "6" } } });
        Assert.Equal("sales.credit_exceeds_invoiced", await SalesHarness.CodeOf(over));
        Assert.Equal("sales.credit_price_invalid", await SalesHarness.CodeOf(await PriceRequestAsync(invoice, line, "1.49")));
        var all = await _sales.PostAndReadAsync(await ReturnDraftAsync(invoice, line, "5"));
        Assert.Equal(1.49m, SalesHarness.Amount(all.GetProperty("lines").EnumerateArray().Single().GetProperty("unitPrice")));

        // A credit note is not itself credited, so its lines carry neither value.
        var note = (await _sales.Client.GetFromJsonAsync<JsonElement>($"/api/sales/invoices/{draft}", Ct))
            .GetProperty("lines").EnumerateArray().Single();
        Assert.False(note.TryGetProperty("creditableQuantity", out var noted) && noted.ValueKind != JsonValueKind.Null);
    }

    private async Task<JsonElement> LineAsync(Guid invoice) =>
        (await _sales.Client.GetFromJsonAsync<JsonElement>($"/api/sales/invoices/{invoice}", Ct))
            .GetProperty("lines").EnumerateArray().Single();

    private static decimal Gross(JsonElement document) => SalesHarness.Amount(document.GetProperty("gross"));

    private async Task<(Guid Invoice, Guid Line, Guid Warehouse, Guid Product)> PostedInvoiceAsync(decimal quantity, decimal price)
    {
        var warehouse = await _sales.CreateWarehouseAsync();
        var customer = await _sales.CreateCustomerAsync();
        var product = await _sales.CreateProductAsync();
        await _sales.ReceiveAsync(warehouse, product, 10m, 10.00m);
        var invoice = await _sales.DraftAsync(customer, warehouse, product, quantity, price);
        var posted = await _sales.PostAndReadAsync(invoice);
        return (invoice, posted.GetProperty("lines").EnumerateArray().Single().GetProperty("id").GetGuid(), warehouse, product);
    }

    private Task<HttpResponseMessage> PriceRequestAsync(Guid invoice, Guid line, string newUnitPrice) =>
        _sales.PostJsonAsync(
            $"/api/sales/invoices/{invoice}/credit-notes",
            new { issueDate = "2026-11-28", kind = "price", lines = new[] { new { invoiceLineId = line, newUnitPrice } } });

    private async Task<JsonElement> PriceDraftAsync(Guid invoice, Guid line, string newUnitPrice)
    {
        var created = await PriceRequestAsync(invoice, line, newUnitPrice);
        Assert.True(created.StatusCode == HttpStatusCode.Created, await created.Content.ReadAsStringAsync(Ct));
        return await created.Content.ReadFromJsonAsync<JsonElement>(Ct);
    }

    private async Task<Guid> ReturnDraftAsync(Guid invoice, Guid line, string quantity)
    {
        var created = await _sales.PostJsonAsync(
            $"/api/sales/invoices/{invoice}/credit-notes",
            new { issueDate = "2026-11-28", lines = new[] { new { invoiceLineId = line, quantity } } });
        Assert.True(created.StatusCode == HttpStatusCode.Created, await created.Content.ReadAsStringAsync(Ct));
        return (await created.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();
    }
}
