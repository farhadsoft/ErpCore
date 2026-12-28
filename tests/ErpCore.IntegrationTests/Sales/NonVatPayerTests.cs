using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ErpCore.Modules.Sales.Domain;
using ErpCore.SharedKernel;
using Npgsql;

namespace ErpCore.IntegrationTests.Sales;

/// <summary>
/// A company that is not a VAT payer (GH #89): the status on the issue date prices a draft, is stored on it, is checked again at
/// posting under a lock, and a credit note keeps its invoice's treatment. Nothing records a status through the product yet, so the
/// tests write the history rows themselves. Each test signs up a company of its own.
/// </summary>
public sealed class NonVatPayerTests(PostgresFixture postgres) : IClassFixture<PostgresFixture>, IAsyncLifetime
{
    private const string IssueDate = "2026-11-28";

    private SalesHarness _sales = null!;

    private Guid _warehouse;

    private Guid _customer;

    private Guid _product;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _sales = new SalesHarness(postgres, "sales-non-vat");
        await _sales.InitializeAsync();
        _warehouse = await _sales.CreateWarehouseAsync();
        _customer = await _sales.CreateCustomerAsync();
        _product = await _sales.CreateProductAsync();
        await _sales.ReceiveAsync(_warehouse, _product, 20m, 10.00m);
    }

    public async ValueTask DisposeAsync() => await _sales.DisposeAsync();

    [Fact]
    public async Task A_non_payers_preview_and_draft_carry_no_vat_and_every_line_is_not_subject()
    {
        await RecordStatusAsync("2026-01-01", isVatPayer: false);

        var preview = await _sales.PostJsonAsync("/api/sales/invoices/preview", Body(IssueDate));
        Assert.True(preview.StatusCode == HttpStatusCode.OK, await preview.Content.ReadAsStringAsync(Ct));
        var previewed = await preview.Content.ReadFromJsonAsync<JsonElement>(Ct);
        Assert.Equal(0m, SalesHarness.Amount(previewed.GetProperty("vat")));
        Assert.Equal(40.00m, SalesHarness.Amount(previewed.GetProperty("gross")));
        Assert.Equal("NotSubject", previewed.GetProperty("lines")[0].GetProperty("category").GetString());

        var draft = await DraftAsync(IssueDate);

        Assert.Equal(0m, SalesHarness.Amount((await ReadAsync(draft)).GetProperty("vat")));
        Assert.False(await IsVatPayerAsync(draft));
        Assert.Equal(["NotSubject"], await CategoriesAsync(draft));

        var posted = await _sales.PostAndReadAsync(draft);
        Assert.Equal(40.00m, SalesHarness.Amount(posted.GetProperty("net")));
        Assert.Equal(0m, SalesHarness.Amount(posted.GetProperty("vat")));
        Assert.Equal(40.00m, SalesHarness.Amount(posted.GetProperty("gross")));
    }

    [Fact]
    public async Task An_invoice_made_from_a_non_payers_order_carries_no_vat()
    {
        await RecordStatusAsync("2026-01-01", isVatPayer: false);
        var created = await _sales.PostJsonAsync(
            "/api/sales/orders",
            new
            {
                customerId = _customer,
                orderDate = IssueDate,
                lines = new[] { new { productId = _product, quantity = "2", unitPrice = "20.00", discountPercent = "0" } },
            });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var order = (await created.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();

        var converted = await _sales.PostJsonAsync(
            $"/api/sales/orders/{order}/invoice",
            new { issueDate = IssueDate, warehouseId = _warehouse });

        Assert.True(converted.IsSuccessStatusCode, await converted.Content.ReadAsStringAsync(Ct));
        var invoice = (await converted.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();
        Assert.Equal(0m, SalesHarness.Amount((await ReadAsync(invoice)).GetProperty("vat")));
        Assert.False(await IsVatPayerAsync(invoice));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Posting_a_draft_priced_under_the_other_status_is_refused_until_it_is_saved_again(bool draftedAsPayer)
    {
        await RecordStatusAsync("2026-01-01", draftedAsPayer);
        var draft = await DraftAsync(IssueDate);
        await RecordStatusAsync("2026-02-01", !draftedAsPayer);

        var refused = await _sales.PostAsync(draft);

        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        Assert.Equal("sales.vat_status_changed", await SalesHarness.CodeOf(refused));
        var unchanged = await ReadAsync(draft);
        Assert.Equal(draftedAsPayer ? 9.20m : 0m, SalesHarness.Amount(unchanged.GetProperty("vat")));

        var saved = await _sales.PutJsonAsync(
            $"/api/sales/invoices/{draft}",
            Body(IssueDate, unchanged.GetProperty("version").GetInt32()));
        Assert.True(saved.StatusCode == HttpStatusCode.OK, await saved.Content.ReadAsStringAsync(Ct));
        Assert.Equal(!draftedAsPayer, await IsVatPayerAsync(draft));

        var posted = await _sales.PostAndReadAsync(draft);
        Assert.Equal(draftedAsPayer ? 0m : 9.20m, SalesHarness.Amount(posted.GetProperty("vat")));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_credit_note_posted_after_a_change_keeps_its_invoices_treatment(bool invoicedAsPayer)
    {
        await RecordStatusAsync("2026-01-01", invoicedAsPayer);
        var invoice = await DraftAsync(IssueDate);
        var line = (await _sales.PostAndReadAsync(invoice)).GetProperty("lines")[0].GetProperty("id").GetGuid();
        await RecordStatusAsync("2026-02-01", !invoicedAsPayer);

        var created = await _sales.PostJsonAsync(
            $"/api/sales/invoices/{invoice}/credit-notes",
            new { issueDate = IssueDate, lines = new[] { new { invoiceLineId = line, quantity = "1" } } });
        Assert.True(created.StatusCode == HttpStatusCode.Created, await created.Content.ReadAsStringAsync(Ct));
        var note = (await created.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();
        var posted = await _sales.PostAndReadAsync(note);

        Assert.Equal(invoicedAsPayer ? 4.60m : 0m, SalesHarness.Amount(posted.GetProperty("vat")));
        Assert.Equal(invoicedAsPayer, await IsVatPayerAsync(note));
        Assert.Equal([invoicedAsPayer ? "Taxable" : "NotSubject"], await CategoriesAsync(note));
    }

    [Fact]
    public async Task A_status_change_leaves_posted_invoices_and_earlier_dates_as_they_were()
    {
        var posted = await DraftAsync("2026-10-15");
        await _sales.PostAndReadAsync(posted);
        await RecordStatusAsync("2026-11-01", isVatPayer: false);

        Assert.Equal(9.20m, SalesHarness.Amount((await ReadAsync(posted)).GetProperty("vat")));
        Assert.True(await IsVatPayerAsync(posted));
        Assert.Equal(["Taxable"], await CategoriesAsync(posted));

        // The day before the status starts is still a payer's.
        var earlier = await DraftAsync("2026-10-31");
        Assert.Equal(9.20m, SalesHarness.Amount((await _sales.PostAndReadAsync(earlier)).GetProperty("vat")));
        var first = await DraftAsync("2026-11-01");
        Assert.Equal(0m, SalesHarness.Amount((await ReadAsync(first)).GetProperty("vat")));
    }

    [Fact]
    public async Task Posting_waits_for_a_status_being_recorded_and_then_reads_it()
    {
        var draft = await DraftAsync(IssueDate);
        var key = VatStatusLock.Key(_sales.Tenant);
        await using var recorder = new NpgsqlConnection(_sales.Handler.OwnerConnectionString);
        await recorder.OpenAsync(Ct);
        await TestDatabase.ExecuteAsync(recorder, $"SELECT pg_advisory_lock(hashtext('{key}'))", Ct);
        Task<HttpResponseMessage> posting;
        try
        {
            posting = _sales.PostAsync(draft);
            await Eventually.UntilAsync(
                token => TestDatabase.CountAsync(
                    recorder,
                    $"SELECT count(*) FROM pg_locks WHERE locktype = 'advisory' AND objsubid = 1 AND objid = hashtext('{key}')::oid " +
                    $"AND NOT granted AND {TestDatabase.InThisDatabase}",
                    token),
                waiting => waiting > 0,
                "the posting waiting for the VAT status",
                Ct);
            Assert.False(posting.IsCompleted);
            await RecordStatusAsync("2026-01-01", isVatPayer: false);
        }
        finally
        {
            await TestDatabase.ExecuteAsync(recorder, $"SELECT pg_advisory_unlock(hashtext('{key}'))", Ct);
        }

        var refused = await posting;
        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        Assert.Equal("sales.vat_status_changed", await SalesHarness.CodeOf(refused));
    }

    [Fact]
    public async Task Posting_refuses_a_non_payers_draft_with_a_line_that_is_subject_to_vat()
    {
        await RecordStatusAsync("2026-01-01", isVatPayer: false);
        var draft = await DraftAsync(IssueDate);
        await using (var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct))
        {
            await TestDatabase.ExecuteAsync(
                owner,
                $"UPDATE sales.invoice_lines SET vat_category = 'Exempt' WHERE invoice_id = '{draft}'",
                Ct);
        }

        var refused = await _sales.PostAsync(draft);

        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        Assert.Equal("sales.vat_status_changed", await SalesHarness.CodeOf(refused));
    }

    [Fact]
    public async Task The_database_refuses_vat_on_a_non_payers_invoice()
    {
        var draft = await DraftAsync(IssueDate);
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);

        var failure = await Assert.ThrowsAsync<PostgresException>(
            () => TestDatabase.ExecuteAsync(owner, $"UPDATE sales.invoices SET is_vat_payer = false WHERE id = '{draft}'", Ct));

        Assert.Equal(PostgresErrorCodes.CheckViolation, failure.SqlState);
        Assert.Equal("ck_invoices_non_payer_has_no_vat", failure.ConstraintName);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_non_payers_preview_and_pdf_name_no_vat_and_a_payers_do(bool isVatPayer)
    {
        await using var shop = await AzShopAsync();
        await RecordStatusAsync("2026-01-01", isVatPayer, shop.Sales);
        var draft = await shop.DraftAsync();

        var preview = await PdfAsync(shop.Sales, draft, "pdf-preview");
        await shop.Sales.PostAndReadAsync(draft);
        var pdf = await PdfAsync(shop.Sales, draft);

        foreach (var text in new[] { preview, pdf })
        {
            Assert.Equal(isVatPayer, text.Contains("ƏDV", StringComparison.Ordinal));
            Assert.Contains(isVatPayer ? "Yekunməbləğ:47,20AZN" : "Yekunməbləğ:40,00AZN", text);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_return_note_prints_its_invoices_treatment_after_the_status_changed(bool invoicedAsPayer)
    {
        await using var shop = await AzShopAsync();
        await RecordStatusAsync("2026-01-01", invoicedAsPayer, shop.Sales);
        var (invoice, line) = await shop.PostedAsync();
        await RecordStatusAsync("2026-02-01", !invoicedAsPayer, shop.Sales);
        var note = await CreditNoteAsync(
            shop.Sales, invoice, new { issueDate = IssueDate, lines = new[] { new { invoiceLineId = line, quantity = "1" } } });

        var preview = await PdfAsync(shop.Sales, note, "pdf-preview");
        await shop.Sales.PostAndReadAsync(note);
        var pdf = await PdfAsync(shop.Sales, note);

        foreach (var text in new[] { preview, pdf })
        {
            Assert.Equal(invoicedAsPayer, text.Contains("ƏDV", StringComparison.Ordinal));
            Assert.Contains(invoicedAsPayer ? "Yekunməbləğ:23,60AZN" : "Yekunməbləğ:20,00AZN", text);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_price_note_prints_its_invoices_treatment(bool isVatPayer)
    {
        await using var shop = await AzShopAsync();
        await RecordStatusAsync("2026-01-01", isVatPayer, shop.Sales);
        var (invoice, line) = await shop.PostedAsync();
        var note = await CreditNoteAsync(
            shop.Sales, invoice, new { issueDate = IssueDate, kind = "price", lines = new[] { new { invoiceLineId = line, newUnitPrice = "15.00" } } });
        await shop.Sales.PostAndReadAsync(note);

        var text = await PdfAsync(shop.Sales, note);

        Assert.Equal(isVatPayer, text.Contains("ƏDV", StringComparison.Ordinal));
        Assert.Contains("Əvvəlkiqiymət", text);
        Assert.Contains(isVatPayer ? "Yekunməbləğ:11,80AZN" : "Yekunməbləğ:10,00AZN", text);
    }

    [Fact]
    public async Task A_payers_invoice_first_downloaded_after_the_change_still_prints_vat()
    {
        await using var shop = await AzShopAsync();
        var (invoice, _) = await shop.PostedAsync();
        await RecordStatusAsync("2026-02-01", isVatPayer: false, shop.Sales);

        var text = await PdfAsync(shop.Sales, invoice);

        Assert.Contains("ƏDV-sizcəmi:40,00", text);
        Assert.Contains("Yekunməbləğ:47,20AZN", text);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task The_preview_of_a_draft_priced_under_the_other_status_is_refused_until_it_is_saved_again(bool draftedAsPayer)
    {
        await using var shop = await AzShopAsync();
        await RecordStatusAsync("2026-01-01", draftedAsPayer, shop.Sales);
        var draft = await shop.DraftAsync();
        await RecordStatusAsync("2026-02-01", !draftedAsPayer, shop.Sales);

        var refused = await shop.Sales.Client.GetAsync($"/api/sales/invoices/{draft}/pdf-preview", Ct);

        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        Assert.Equal("sales.vat_status_changed", await SalesHarness.CodeOf(refused));

        var read = await shop.Sales.Client.GetFromJsonAsync<JsonElement>($"/api/sales/invoices/{draft}", Ct);
        var saved = await shop.Sales.PutJsonAsync($"/api/sales/invoices/{draft}", shop.Body(read.GetProperty("version").GetInt32()));
        Assert.True(saved.StatusCode == HttpStatusCode.OK, await saved.Content.ReadAsStringAsync(Ct));
        var text = await PdfAsync(shop.Sales, draft, "pdf-preview");
        Assert.Equal(!draftedAsPayer, text.Contains("ƏDV", StringComparison.Ordinal));
    }

    /// <summary>An Azerbaijani company: only its documents print "ƏDV", so only there does its absence prove anything.</summary>
    private async Task<AzShop> AzShopAsync()
    {
        var sales = SalesHarness.OnHost(_sales.Handler, "non-vat-az", country: "AZ", currency: "AZN", taxId: "1400057421");
        await sales.InitializeAsync();
        var warehouse = await sales.CreateWarehouseAsync();
        var customer = await sales.CreateCustomerAsync();
        var product = await sales.CreateProductAsync(vatRate: "18");
        await sales.ReceiveAsync(warehouse, product, 20m, 10.00m);
        return new AzShop(sales, warehouse, customer, product);
    }

    private static async Task<Guid> CreditNoteAsync(SalesHarness sales, Guid invoice, object body)
    {
        var created = await sales.PostJsonAsync($"/api/sales/invoices/{invoice}/credit-notes", body);
        Assert.True(created.StatusCode == HttpStatusCode.Created, await created.Content.ReadAsStringAsync(Ct));
        return (await created.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();
    }

    /// <summary>The document's text without white space, so a phrase matches however the page wraps it.</summary>
    private static async Task<string> PdfAsync(SalesHarness sales, Guid invoice, string document = "pdf")
    {
        var response = await sales.Client.GetAsync($"/api/sales/invoices/{invoice}/{document}", Ct);
        Assert.True(response.StatusCode == HttpStatusCode.OK, await response.Content.ReadAsStringAsync(Ct));
        using var pdf = UglyToad.PdfPig.PdfDocument.Open(await response.Content.ReadAsByteArrayAsync(Ct));
        return string.Concat(pdf.GetPages().SelectMany(page => page.Letters).SelectMany(letter => letter.Value)
            .Where(character => !char.IsWhiteSpace(character)));
    }

    private object Body(string issueDate, int? version = null) =>
        new
        {
            customerId = _customer,
            issueDate,
            saleDate = (string?) null,
            warehouseId = _warehouse,
            version,
            lines = new[] { new { productId = _product, quantity = "2", unitPrice = "20.00", discountPercent = "0" } },
        };

    private Task<Guid> DraftAsync(string issueDate) => _sales.DraftAsync(_customer, _warehouse, _product, 2m, 20.00m, issueDate);

    private async Task<JsonElement> ReadAsync(Guid invoice) =>
        await _sales.Client.GetFromJsonAsync<JsonElement>($"/api/sales/invoices/{invoice}", Ct);

    private async Task RecordStatusAsync(string effectiveFrom, bool isVatPayer, SalesHarness? company = null)
    {
        var tenant = (company ?? _sales).Tenant;
        await using var app = await TestDatabase.OpenAppConnectionAsync(postgres.AppConnectionString, tenant, Ct);
        await TestDatabase.ExecuteAsync(
            app,
            $"""
             INSERT INTO sales.vat_statuses (id, tenant_id, effective_from, is_vat_payer, recorded_at, recorded_by)
             VALUES ('{Guid.CreateVersion7()}', '{tenant.Value}', '{effectiveFrom}', {(isVatPayer ? "true" : "false")}, now(), NULL);
             """,
            Ct);
    }

    private async Task<bool> IsVatPayerAsync(Guid invoice)
    {
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        return await TestDatabase.CountAsync(owner, $"SELECT count(*) FROM sales.invoices WHERE id = '{invoice}' AND is_vat_payer", Ct) == 1;
    }

    private async Task<IReadOnlyList<string>> CategoriesAsync(Guid invoice)
    {
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        return await TestDatabase.StringsAsync(
            owner,
            $"SELECT vat_category FROM sales.invoice_lines WHERE invoice_id = '{invoice}' ORDER BY line_no",
            Ct);
    }

    private sealed record AzShop(SalesHarness Sales, Guid Warehouse, Guid Customer, Guid Product) : IAsyncDisposable
    {
        public Task<Guid> DraftAsync() => Sales.DraftAsync(Customer, Warehouse, Product, 2m, 20.00m, IssueDate);

        public async Task<(Guid Invoice, Guid Line)> PostedAsync()
        {
            var invoice = await DraftAsync();
            return (invoice, (await Sales.PostAndReadAsync(invoice)).GetProperty("lines")[0].GetProperty("id").GetGuid());
        }

        public object Body(int version) =>
            new
            {
                customerId = Customer,
                issueDate = IssueDate,
                warehouseId = Warehouse,
                version,
                lines = new[] { new { productId = Product, quantity = "2", unitPrice = "20.00", discountPercent = "0" } },
            };

        public ValueTask DisposeAsync() => Sales.DisposeAsync();
    }
}
