using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ErpCore.IntegrationTests.Auth;
using ErpCore.IntegrationTests.Identity;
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
        Assert.Contains("WERSJAROBOCZA", Squash(bytes));
        Assert.Contains("po zaksięgowaniu", text);
        Assert.Contains("nie jest dokument", text);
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
        Assert.DoesNotContain("WERSJAROBOCZA", Squash(postedBytes));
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
        Assert.Contains("WERSJAROBOCZA", Squash(bytes));
        Assert.Contains("po zaksięgowaniu", text);
        Assert.Contains("obniżka ceny", text);
        Assert.Contains("20,00", text);
        Assert.Contains("17,50", text);
        Assert.Contains("2,50", text);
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

    [Theory]
    [InlineData("AZ", "AZN", "1400057421", "18", "az", "Hesab-faktura", "Satıcı", "Alıcı", "Yekun məbləğ")]
    [InlineData("UA", "UAH", "14360570", "20", "uk", "Рахунок-фактура", "Постачальник", "Покупець", "Всього")]
    [InlineData("PL", "PLN", "1111111111", "23", "pl", "Faktura", "Sprzedawca", "Nabywca", "Razem do zapłaty")]
    [InlineData("DE", "EUR", "DE123456789", "19", "de", "Rechnung", "Verkäufer", "Käufer", "Gesamtbetrag")]
    public async Task A_posted_invoice_is_written_in_the_language_of_the_companys_country(
        string country, string currency, string taxId, string vatRate, string language, string title, string seller, string buyer, string total)
    {
        await using var company = await CompanyAsync(country, currency, taxId);
        var invoice = await PostedInvoiceAsync(company, vatRate);

        var bytes = await DownloadAsync(company, $"/api/sales/invoices/{invoice}/pdf");

        var text = Squash(bytes);
        foreach (var word in new[] { title, seller, buyer, total })
        {
            Assert.Contains(Squash(word), text);
        }

        Assert.DoesNotContain("Duedate", text);
        Assert.Equal($"5-{language}", await RendererVersionAsync(company, invoice));
    }

    [Theory]
    [InlineData("AZ", "AZN", "1400057421", "18", "QARALAMA", "təsdiqləndikdən sonra", "Önbaxış: mühasibat sənədi deyil.")]
    [InlineData("UA", "UAH", "14360570", "20", "ЧЕРНЕТКА", "після проведення", "Попередній перегляд: не є бухгалтерським документом.")]
    [InlineData("PL", "PLN", "1111111111", "23", "WERSJA ROBOCZA", "po zaksięgowaniu", "Podgląd: to nie jest dokument księgowy.")]
    [InlineData("DE", "EUR", "DE123456789", "19", "ENTWURF", "nach dem Buchen", "Vorschau: kein Buchhaltungsbeleg.")]
    public async Task A_draft_preview_is_written_in_the_language_of_the_companys_country(
        string country, string currency, string taxId, string vatRate, string watermark, string pending, string footer)
    {
        await using var company = await CompanyAsync(country, currency, taxId);
        var draft = await DraftInvoiceAsync(company, vatRate);

        var preview = await company.Client.GetAsync($"/api/sales/invoices/{draft}/pdf-preview", Ct);
        Assert.True(preview.StatusCode == HttpStatusCode.OK, await preview.Content.ReadAsStringAsync(Ct));
        // Kestrel refuses a non-ASCII header with a 500, which the in-memory test server does not.
        var header = preview.Content.Headers.NonValidated["Content-Disposition"].ToString();
        Assert.All(header, character => Assert.InRange(character, ' ', '~'));
        var disposition = preview.Content.Headers.ContentDisposition;
        Assert.Equal($"{watermark}.pdf", disposition?.FileNameStar ?? disposition?.FileName?.Trim('"'));
        var bytes = await preview.Content.ReadAsByteArrayAsync(Ct);

        var text = Squash(bytes);
        Assert.Contains(Squash(watermark), text);
        Assert.Contains(Squash(pending), text);
        Assert.Contains(Squash(footer), text);
    }

    [Fact]
    public async Task A_company_in_any_other_country_gets_an_English_document()
    {
        // No other country has VAT rates to post with, so the company posts in Poland and moves before the first download.
        var invoice = await PostedInvoiceAsync();
        await MoveCompanyAsync(_sales, "GB");

        var bytes = await DownloadAsync(_sales, $"/api/sales/invoices/{invoice}/pdf");

        var text = Squash(bytes);
        Assert.Contains("Invoice", text);
        Assert.Contains("Seller", text);
        Assert.DoesNotContain("Sprzedawca", text);
        Assert.Equal("5-en", await RendererVersionAsync(_sales, invoice));
    }

    [Fact]
    public async Task The_readers_browser_language_does_not_change_the_document()
    {
        await using var company = await CompanyAsync("AZ", "AZN", "1400057421");
        var invoice = await PostedInvoiceAsync(company, "18");
        using var request = new HttpRequestMessage(HttpMethod.Get, $"/api/sales/invoices/{invoice}/pdf");
        request.Headers.AcceptLanguage.ParseAdd("de-DE, de;q=0.9");

        var response = await company.Client.SendAsync(request, Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var text = Squash(await response.Content.ReadAsByteArrayAsync(Ct));
        Assert.Contains("Hesab-faktura", text);
        Assert.DoesNotContain("Rechnung", text);
    }

    [Fact]
    public async Task A_stored_document_keeps_its_language_when_the_company_changes_country()
    {
        await using var company = await CompanyAsync("AZ", "AZN", "1400057421");
        var invoice = await PostedInvoiceAsync(company, "18");
        var issued = await DownloadAsync(company, $"/api/sales/invoices/{invoice}/pdf");
        var stored = (await StoredAsync(invoice, company)).Single();

        await MoveCompanyAsync(company, "DE");
        var again = await DownloadAsync(company, $"/api/sales/invoices/{invoice}/pdf");

        Assert.Equal(issued, again);
        Assert.Equal(stored, (await StoredAsync(invoice, company)).Single());
        Assert.Equal(stored.Sha256, Convert.ToHexStringLower(SHA256.HashData(again)));
        Assert.Equal("5-az", await RendererVersionAsync(company, invoice));
    }

    [Fact]
    public async Task A_document_prints_the_phone_it_was_posted_with_and_the_companys_own_format()
    {
        await using var company = await CompanyAsync("AZ", "AZN", "1400057421");
        await SetPhoneAsync(company, "+994 12 555 01 02");
        var format = DisplayFormatTests.Format(".", "'", "yyyy/MM/dd");
        Assert.Equal(HttpStatusCode.NoContent, (await DisplayFormatTests.PutAsync(company.Client, format)).StatusCode);
        var draft = await DraftInvoiceAsync(company, "18");
        var preview = Squash(await DownloadAsync(company, $"/api/sales/invoices/{draft}/pdf-preview"));
        Assert.Equal(HttpStatusCode.OK, (await company.PostAsync(draft)).StatusCode);

        // The first download is after the change: the document still has the phone of its posting day.
        await SetPhoneAsync(company, "+994 50 999 99 99");
        var issued = await DownloadAsync(company, $"/api/sales/invoices/{draft}/pdf");

        foreach (var text in new[] { preview, Squash(issued) })
        {
            Assert.Contains("Tel.:+994125550102", text);
            Assert.DoesNotContain("9999999", text);
            Assert.Contains("Yekunməbləğ:70.80AZN", text);
            Assert.Matches(@"Tarix\d{4}/\d{2}/\d{2}", text);
        }

        // Another format changes no document that was already issued.
        Assert.Equal(
            HttpStatusCode.NoContent,
            (await DisplayFormatTests.PutAsync(company.Client, DisplayFormatTests.Format(",", ".", "dd.MM.yyyy"))).StatusCode);
        Assert.Equal(issued, await DownloadAsync(company, $"/api/sales/invoices/{draft}/pdf"));
    }

    [Fact]
    public async Task A_document_posted_without_a_phone_prints_none_after_the_company_gets_one()
    {
        await using var company = await CompanyAsync("AZ", "AZN", "1400057421");
        await SetPhoneAsync(company, null);
        var invoice = await PostedInvoiceAsync(company, "18");
        await SetPhoneAsync(company, "+994 12 555 01 02");

        var text = Squash(await DownloadAsync(company, $"/api/sales/invoices/{invoice}/pdf"));

        Assert.DoesNotContain("Tel.:", text);
        Assert.Contains("Yekunməbləğ:70,80AZN", text);
    }

    private async Task SetPhoneAsync(SalesHarness company, string? phone)
    {
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(_sales.Handler.OwnerConnectionString, Ct);
        await using var command = new NpgsqlCommand("UPDATE identity.tenants SET phone = @phone WHERE id = @tenant", owner);
        command.Parameters.AddWithValue("phone", NpgsqlTypes.NpgsqlDbType.Text, (object?)phone ?? DBNull.Value);
        command.Parameters.AddWithValue("tenant", company.Tenant.Value);
        Assert.Equal(1, await command.ExecuteNonQueryAsync(Ct));
    }

    /// <summary>The text without any white space, so that a phrase matches however the extractor splits or wraps it.</summary>
    private static string Squash(byte[] pdf) => Squash(Letters(pdf));

    private static string Squash(string text) => string.Concat(text.Where(character => !char.IsWhiteSpace(character)));

    private async Task<SalesHarness> CompanyAsync(string country, string currency, string taxId)
    {
        var company = SalesHarness.OnHost(_sales.Handler, $"pdf-{country}", country: country, currency: currency, taxId: taxId);
        await company.InitializeAsync();
        return company;
    }

    private static async Task<byte[]> DownloadAsync(SalesHarness company, string path)
    {
        var response = await company.Client.GetAsync(path, Ct);
        Assert.True(response.StatusCode == HttpStatusCode.OK, await response.Content.ReadAsStringAsync(Ct));
        return await response.Content.ReadAsByteArrayAsync(Ct);
    }

    private async Task MoveCompanyAsync(SalesHarness company, string country)
    {
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(_sales.Handler.OwnerConnectionString, Ct);
        await using var command = new NpgsqlCommand("UPDATE identity.tenants SET country_code = @country WHERE id = @tenant", owner);
        command.Parameters.AddWithValue("country", country);
        command.Parameters.AddWithValue("tenant", company.Tenant.Value);
        Assert.Equal(1, await command.ExecuteNonQueryAsync(Ct));
    }

    private async Task<string> RendererVersionAsync(SalesHarness company, Guid invoice)
    {
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(_sales.Handler.OwnerConnectionString, Ct);
        await using var command = new NpgsqlCommand(
            "SELECT renderer_version FROM sales.invoice_documents WHERE tenant_id = @tenant AND invoice_id = @invoice",
            owner);
        command.Parameters.AddWithValue("tenant", company.Tenant.Value);
        command.Parameters.AddWithValue("invoice", invoice);
        return (string)(await command.ExecuteScalarAsync(Ct))!;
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

    private Task<Guid> PostedInvoiceAsync() => PostedInvoiceAsync(_sales, "23");

    private static async Task<Guid> PostedInvoiceAsync(SalesHarness company, string vatRate)
    {
        var invoice = await DraftInvoiceAsync(company, vatRate);
        var posted = await company.PostAsync(invoice);
        Assert.True(posted.StatusCode == HttpStatusCode.OK, await posted.Content.ReadAsStringAsync(Ct));
        return invoice;
    }

    private static async Task<Guid> DraftInvoiceAsync(SalesHarness company, string vatRate)
    {
        var warehouse = await company.CreateWarehouseAsync();
        var customer = await company.CreateCustomerAsync();
        var product = await company.CreateProductAsync(vatRate: vatRate);
        await company.ReceiveAsync(warehouse, product, 3m, 10.00m);
        return await company.DraftAsync(customer, warehouse, product, 3m, 20.00m);
    }

    private async Task<List<(string Path, string Sha256)>> StoredAsync(Guid invoice, SalesHarness? company = null)
    {
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(_sales.Handler.OwnerConnectionString, Ct);
        await using var command = new NpgsqlCommand(
            "SELECT path, sha256 FROM sales.invoice_documents WHERE tenant_id = @tenant AND invoice_id = @invoice",
            owner);
        command.Parameters.AddWithValue("tenant", (company ?? _sales).Tenant.Value);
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
