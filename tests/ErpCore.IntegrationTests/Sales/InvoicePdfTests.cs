using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ErpCore.IntegrationTests.Auth;
using ErpCore.IntegrationTests.Sales;
using Npgsql;

namespace ErpCore.IntegrationTests.Sales;

/// <summary>
/// The document endpoints: a posted invoice downloads as a PDF, the first download stores it with its SHA-256 and the second returns
/// exactly those bytes, while a tampered file is an integrity error instead of a plausible invoice and a draft has no document at all.
/// </summary>
public sealed class InvoicePdfTests(PostgresFixture postgres) : IAsyncLifetime, IClassFixture<PostgresFixture>
{
    private SalesHarness _sales = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _sales = new SalesHarness(postgres, "invoice-pdf");
        await _sales.InitializeAsync();
    }

    public async ValueTask DisposeAsync() => await _sales.DisposeAsync();

    [Fact]
    public async Task A_posted_invoice_downloads_once_and_the_second_download_is_the_stored_file()
    {
        var invoice = await PostedInvoiceAsync();

        var first = await _sales.Client.GetAsync($"/api/sales/invoices/{invoice}/pdf", Ct);
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal("application/pdf", first.Content.Headers.ContentType?.MediaType);
        Assert.Equal("FV-2026-0001.pdf", first.Content.Headers.ContentDisposition?.FileNameStar ?? first.Content.Headers.ContentDisposition?.FileName?.Trim('"'));

        var bytes = await first.Content.ReadAsByteArrayAsync(Ct);
        Assert.Equal("%PDF", Encoding.ASCII.GetString(bytes, 0, 4));

        var second = await _sales.Client.GetAsync($"/api/sales/invoices/{invoice}/pdf", Ct);
        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
        Assert.Equal(bytes, await second.Content.ReadAsByteArrayAsync(Ct));

        var stored = await StoredAsync(invoice);
        Assert.Single(stored);
        Assert.EndsWith($"/invoices/{invoice:N}.pdf", stored[0].Path, StringComparison.Ordinal);
        Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(bytes)), stored[0].Sha256);
    }

    [Fact]
    public async Task A_tampered_stored_document_is_refused_with_an_integrity_error()
    {
        var invoice = await PostedInvoiceAsync();
        Assert.Equal(HttpStatusCode.OK, (await _sales.Client.GetAsync($"/api/sales/invoices/{invoice}/pdf", Ct)).StatusCode);

        var stored = (await StoredAsync(invoice)).Single();
        var root = _sales.Handler.Factory.StoragePath;
        await File.WriteAllBytesAsync(Path.Combine(root, stored.Path), "%PDF not the document that was issued"u8.ToArray(), Ct);

        var tampered = await _sales.Client.GetAsync($"/api/sales/invoices/{invoice}/pdf", Ct);

        Assert.Equal(HttpStatusCode.InternalServerError, tampered.StatusCode);
        var problem = await tampered.Content.ReadFromJsonAsync<JsonElement>(Ct);
        Assert.Equal("sales.document_integrity", problem.GetProperty("code").GetString());
    }

    [Fact]
    public async Task A_draft_has_no_document()
    {
        var warehouse = await _sales.CreateWarehouseAsync();
        var customer = await _sales.CreateCustomerAsync();
        var product = await _sales.CreateProductAsync();
        await _sales.ReceiveAsync(warehouse, product, 1m, 10.00m);
        var draft = await _sales.DraftAsync(customer, warehouse, product, 1m, 20.00m);

        var response = await _sales.Client.GetAsync($"/api/sales/invoices/{draft}/pdf", Ct);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
        Assert.Equal("sales.invoice_not_posted", problem.GetProperty("code").GetString());
    }

    [Fact]
    public async Task A_draft_previews_with_a_watermark_and_no_number_and_nothing_is_stored()
    {
        var warehouse = await _sales.CreateWarehouseAsync();
        var customer = await _sales.CreateCustomerAsync();
        var product = await _sales.CreateProductAsync();
        await _sales.ReceiveAsync(warehouse, product, 1m, 10.00m);
        var draft = await _sales.DraftAsync(customer, warehouse, product, 1m, 20.00m);

        var preview = await _sales.Client.GetAsync($"/api/sales/invoices/{draft}/pdf-preview", Ct);

        Assert.True(preview.StatusCode == HttpStatusCode.OK, await preview.Content.ReadAsStringAsync(Ct));
        Assert.Equal("application/pdf", preview.Content.Headers.ContentType?.MediaType);
        Assert.True(preview.Headers.CacheControl?.NoStore, "a preview must never be cached");
        Assert.Equal("inline", preview.Content.Headers.ContentDisposition?.DispositionType);
        var bytes = await preview.Content.ReadAsByteArrayAsync(Ct);
        var text = Text(bytes);
        Assert.Contains("QARALAMA", Letters(bytes));
        Assert.Contains("yazılışdan sonra", text);
        Assert.Contains("mühasibat sənədi deyil", text);
        Assert.DoesNotContain("FV/", text);
        Assert.Contains("Acme", text);

        // Nothing is issued: no stored document, no number, and the draft is still a draft.
        Assert.Empty(await StoredAsync(draft));
        var read = await _sales.Client.GetFromJsonAsync<JsonElement>($"/api/sales/invoices/{draft}", Ct);
        Assert.Equal(JsonValueKind.Null, read.GetProperty("number").ValueKind);
        Assert.Equal("draft", read.GetProperty("status").GetString());

        // Posting is unchanged: the preview consumed no number, so the first posting still takes the first one.
        Assert.Equal(HttpStatusCode.OK, (await _sales.PostAsync(draft)).StatusCode);
        var posted = await _sales.Client.GetAsync($"/api/sales/invoices/{draft}/pdf", Ct);
        Assert.Equal(HttpStatusCode.OK, posted.StatusCode);
        var postedBytes = await posted.Content.ReadAsByteArrayAsync(Ct);
        Assert.Contains("FV/2026/0001", Text(postedBytes));
        Assert.DoesNotContain("QARALAMA", Letters(postedBytes));
    }

    [Fact]
    public async Task A_price_note_draft_previews_with_the_price_columns_a_watermark_and_no_number()
    {
        var invoice = await PostedInvoiceAsync();
        var read = await _sales.Client.GetFromJsonAsync<JsonElement>($"/api/sales/invoices/{invoice}", Ct);
        var line = read.GetProperty("lines").EnumerateArray().Single().GetProperty("id").GetGuid();
        var created = await _sales.PostJsonAsync(
            $"/api/sales/invoices/{invoice}/credit-notes",
            new { issueDate = "2026-11-28", kind = "price", lines = new[] { new { invoiceLineId = line, newUnitPrice = "17.50" } } });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var draft = (await created.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();

        var preview = await _sales.Client.GetAsync($"/api/sales/invoices/{draft}/pdf-preview", Ct);

        Assert.True(preview.StatusCode == HttpStatusCode.OK, await preview.Content.ReadAsStringAsync(Ct));
        var bytes = await preview.Content.ReadAsByteArrayAsync(Ct);
        var text = Text(bytes);
        Assert.Contains("QARALAMA", Letters(bytes));
        Assert.Contains("yazılışdan sonra", text);
        Assert.Contains("price reduction", text);
        Assert.Contains("20.00", text);
        Assert.Contains("17.50", text);
        Assert.Contains("2.50", text);
        Assert.Empty(await StoredAsync(draft));
    }

    [Fact]
    public async Task A_posted_invoice_has_no_preview()
    {
        var invoice = await PostedInvoiceAsync();

        var response = await _sales.Client.GetAsync($"/api/sales/invoices/{invoice}/pdf-preview", Ct);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
        Assert.Equal("sales.invoice_posted", problem.GetProperty("code").GetString());
        Assert.Equal(
            HttpStatusCode.NotFound,
            (await _sales.Client.GetAsync($"/api/sales/invoices/{Guid.NewGuid()}/pdf-preview", Ct)).StatusCode);
    }

    [Fact]
    public async Task A_member_without_sales_read_gets_403_for_a_preview()
    {
        var email = $"warehouse-{Guid.NewGuid():N}@example.com";
        Assert.Equal(HttpStatusCode.Created, (await _sales.Handler.InviteAsync(email, ["Warehouse"])).StatusCode);
        await _sales.Handler.AcceptInvitationAsync(email);
        var browser = _sales.Handler.NewBrowser();
        await BffHarness.LoginAsync(browser, email);

        var response = await browser.GetAsync($"/api/sales/invoices/{Guid.NewGuid()}/pdf-preview", Ct);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    private static string Letters(byte[] pdf)
    {
        using var document = UglyToad.PdfPig.PdfDocument.Open(pdf);
        return string.Concat(document.GetPages().SelectMany(page => page.Letters).Select(letter => letter.Value));
    }

    private static string Text(byte[] pdf)
    {
        using var document = UglyToad.PdfPig.PdfDocument.Open(pdf);
        return string.Join('\n', document.GetPages().Select(page => string.Join(' ', page.GetWords().Select(word => word.Text))));
    }

    private async Task<Guid> PostedInvoiceAsync()
    {
        var warehouse = await _sales.CreateWarehouseAsync();
        var customer = await _sales.CreateCustomerAsync();
        var product = await _sales.CreateProductAsync();
        await _sales.ReceiveAsync(warehouse, product, 3m, 10.00m);

        var invoice = await _sales.DraftAsync(customer, warehouse, product, 3m, 20.00m);
        var posted = await _sales.PostAsync(invoice);
        Assert.Equal(HttpStatusCode.OK, posted.StatusCode);
        return invoice;
    }

    private async Task<List<(string Path, string Sha256)>> StoredAsync(Guid invoice)
    {
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(_sales.Handler.OwnerConnectionString, Ct);
        await using var command = new NpgsqlCommand(
            "SELECT path, sha256 FROM sales.invoice_documents WHERE tenant_id = @tenant AND invoice_id = @invoice",
            owner);
        command.Parameters.AddWithValue("tenant", _sales.Tenant.Value);
        command.Parameters.AddWithValue("invoice", invoice);

        var rows = new List<(string, string)>();
        await using var reader = await command.ExecuteReaderAsync(Ct);
        while (await reader.ReadAsync(Ct))
        {
            rows.Add((reader.GetString(0), reader.GetString(1)));
        }

        return rows;
    }
}
