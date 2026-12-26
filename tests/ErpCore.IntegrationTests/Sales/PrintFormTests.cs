using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ErpCore.IntegrationTests.Auth;
using Npgsql;

namespace ErpCore.IntegrationTests.Sales;

/// <summary>
/// The two print forms of a document (decision 101): <c>?form=simple</c> leaves out the tax number of the seller and of the buyer, is
/// never stored, and only a document of a company of Azerbaijan that was not a VAT payer has it (decision 154). The company is
/// Azerbaijani and has a VÖEN, and so has the buyer. Each test signs up its own.
/// </summary>
public sealed class PrintFormTests(PostgresFixture postgres) : IClassFixture<PostgresFixture>, IAsyncLifetime
{
    private const string IssueDate = "2026-11-28";

    private const string SellerNumber = "2222222222";

    private const string BuyerNumber = "1111111111";

    private const string BuyerEmail = "buyer@acme.example";

    private SalesHarness _sales = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _sales = new SalesHarness(postgres, "print-form", country: "AZ", currency: "AZN", taxId: SellerNumber);
        await _sales.InitializeAsync();
    }

    public async ValueTask DisposeAsync() => await _sales.DisposeAsync();

    [Fact]
    public async Task The_simple_form_of_a_posted_invoice_has_neither_tax_number_and_is_never_stored()
    {
        var (_, invoice) = await DraftAsync(isVatPayer: false);
        await _sales.PostAndReadAsync(invoice);

        // Simple first: it must leave nothing behind for the issued document to adopt.
        var first = await GetAsync(invoice, "pdf?form=simple");
        Assert.True(first.Headers.CacheControl!.NoStore);
        AssertSimple(await TextAsync(first));
        Assert.Equal(0, await StoredCountAsync(invoice));

        var full = await GetAsync(invoice, "pdf");
        AssertFull(await TextAsync(full));
        Assert.Equal(1, await StoredCountAsync(invoice));

        var again = await GetAsync(invoice, "pdf?form=simple");
        AssertSimple(await TextAsync(again));
        Assert.Equal(1, await StoredCountAsync(invoice));

        var name = full.Content.Headers.ContentDisposition!.FileName!.Trim('"');
        Assert.Equal(name.Replace(".pdf", "-simple.pdf", StringComparison.Ordinal), again.Content.Headers.ContentDisposition!.FileName!.Trim('"'));
    }

    [Fact]
    public async Task The_preview_of_a_draft_has_the_same_two_forms()
    {
        var (_, invoice) = await DraftAsync(isVatPayer: false);

        AssertSimple(await TextAsync(await GetAsync(invoice, "pdf-preview?form=simple")));
        AssertFull(await TextAsync(await GetAsync(invoice, "pdf-preview")));
    }

    [Fact]
    public async Task A_credit_note_of_a_company_that_is_not_a_payer_has_the_simple_form_too()
    {
        var (_, invoice) = await DraftAsync(isVatPayer: false);
        var posted = await _sales.PostAndReadAsync(invoice);
        var line = posted.GetProperty("lines").EnumerateArray().Single().GetProperty("id").GetGuid();
        var created = await _sales.PostJsonAsync(
            $"/api/sales/invoices/{invoice}/credit-notes",
            new { issueDate = IssueDate, lines = new[] { new { invoiceLineId = line, quantity = "1" } } });
        Assert.True(created.StatusCode == HttpStatusCode.Created, await created.Content.ReadAsStringAsync(Ct));
        var note = (await created.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();

        AssertSimple(await TextAsync(await GetAsync(note, "pdf-preview?form=simple")));
        await _sales.PostAndReadAsync(note);
        AssertSimple(await TextAsync(await GetAsync(note, "pdf?form=simple")));
        AssertFull(await TextAsync(await GetAsync(note, "pdf")));
    }

    [Fact]
    public async Task A_document_with_vat_has_no_simple_form_whatever_the_status_is_today()
    {
        var (_, invoice) = await DraftAsync(isVatPayer: true);
        await RefusedAsync(HttpStatusCode.Conflict, "sales.print_form_not_allowed", await RequestAsync(invoice, "pdf-preview?form=simple"));
        await _sales.PostAndReadAsync(invoice);
        await RefusedAsync(HttpStatusCode.Conflict, "sales.print_form_not_allowed", await RequestAsync(invoice, "pdf?form=simple"));

        // The company stops being a payer; the invoice stays the one it was.
        await RecordNotPayerAsync();

        await RefusedAsync(HttpStatusCode.Conflict, "sales.print_form_not_allowed", await RequestAsync(invoice, "pdf?form=simple"));
        Assert.Equal(HttpStatusCode.OK, (await RequestAsync(invoice, "pdf")).StatusCode);
    }

    [Theory]
    [InlineData("PL", "PLN", "23")]
    [InlineData("DE", "EUR", "19")]
    [InlineData("UA", "UAH", "20")]
    public async Task A_company_of_another_country_has_the_full_form_only(string country, string currency, string vatRate)
    {
        await using var company = SalesHarness.OnHost(_sales.Handler, "print-form-other", country, currency);
        await company.InitializeAsync();
        var status = await company.PostJsonAsync("/api/sales/vat-statuses", new { effectiveFrom = "2026-01-01", isVatPayer = false });
        Assert.True(status.StatusCode == HttpStatusCode.Created, await status.Content.ReadAsStringAsync(Ct));
        var warehouse = await company.CreateWarehouseAsync("MAIN");
        var customer = await company.CreateCustomerAsync(taxId: BuyerNumber);
        var product = await company.CreateProductAsync("P-1", vatRate: vatRate);
        await company.ReceiveAsync(warehouse, product, 5m, 10.00m);
        var invoice = await company.DraftAsync(customer, warehouse, product, 2m, 20.00m, IssueDate);
        Task<HttpResponseMessage> Request(string document) => company.Client.GetAsync($"/api/sales/invoices/{invoice}/{document}", Ct);

        await RefusedAsync(HttpStatusCode.Conflict, "sales.print_form_not_allowed", await Request("pdf-preview?form=simple"));
        Assert.Equal(HttpStatusCode.OK, (await Request("pdf-preview")).StatusCode);
        await company.PostAndReadAsync(invoice);
        await RefusedAsync(HttpStatusCode.Conflict, "sales.print_form_not_allowed", await Request("pdf?form=simple"));
        Assert.Equal(HttpStatusCode.OK, (await Request("pdf")).StatusCode);
    }

    [Theory]
    [InlineData("full")]
    [InlineData("SIMPLE")]
    [InlineData("")]
    public async Task Another_form_is_refused(string form)
    {
        var (_, invoice) = await DraftAsync(isVatPayer: false);

        await RefusedAsync(HttpStatusCode.BadRequest, "sales.print_form_unknown", await RequestAsync(invoice, $"pdf-preview?form={form}"));
        await _sales.PostAndReadAsync(invoice);
        await RefusedAsync(HttpStatusCode.BadRequest, "sales.print_form_unknown", await RequestAsync(invoice, $"pdf?form={form}"));
        Assert.Equal(0, await StoredCountAsync(invoice));
    }

    [Fact]
    public async Task A_member_of_another_shop_finds_no_document_in_either_form()
    {
        var (_, draft) = await DraftAsync(isVatPayer: false);
        var (_, posted) = await DraftAsync(isVatPayer: false, second: true);
        await _sales.PostAndReadAsync(posted);
        var member = await LocationScopeSetup.MemberAsync(_sales.Handler, _sales.Client, "Sales");
        await LocationScopeSetup.RestrictAsync(_sales.Handler, member.Email, await _sales.CreateWarehouseAsync("OTHER"));

        foreach (var path in new[]
        {
            $"{posted}/pdf",
            $"{posted}/pdf?form=simple",
            $"{draft}/pdf-preview",
            $"{draft}/pdf-preview?form=simple",
        })
        {
            await RefusedAsync(
                HttpStatusCode.NotFound,
                "sales.invoice_not_found",
                await member.Browser.GetAsync($"/api/sales/invoices/{path}", Ct));
        }
    }

    [Fact]
    public async Task An_email_carries_the_full_form()
    {
        var (_, invoice) = await DraftAsync(isVatPayer: false, BuyerEmail);
        await _sales.PostAndReadAsync(invoice);
        AssertSimple(await TextAsync(await GetAsync(invoice, "pdf?form=simple")));

        var sent = await _sales.PostJsonAsync($"/api/sales/invoices/{invoice}/send", new { });

        Assert.Equal(HttpStatusCode.Accepted, sent.StatusCode);
        var message = Assert.Single(_sales.Handler.Emails.Messages, mail => mail.To == BuyerEmail);
        AssertFull(Text(Assert.Single(message.Attachments!).Content.ToArray()));
    }

    private static void AssertSimple(string text)
    {
        Assert.DoesNotContain("VÖEN", text, StringComparison.Ordinal);
        Assert.DoesNotContain(SellerNumber, text, StringComparison.Ordinal);
        Assert.DoesNotContain(BuyerNumber, text, StringComparison.Ordinal);
    }

    private static void AssertFull(string text)
    {
        Assert.Contains($"VÖEN:{SellerNumber}", text, StringComparison.Ordinal);
        Assert.Contains($"VÖEN:{BuyerNumber}", text, StringComparison.Ordinal);
    }

    private async Task<(Guid Warehouse, Guid Invoice)> DraftAsync(bool isVatPayer, string? buyerEmail = null, bool second = false)
    {
        if (!isVatPayer)
        {
            await RecordNotPayerAsync();
        }

        // Codes and tax numbers are unique in a company, so a second draft needs its own.
        var warehouse = await _sales.CreateWarehouseAsync(second ? "SECOND" : "MAIN");
        var customer = await _sales.CreateCustomerAsync(taxId: second ? "3333333333" : BuyerNumber, email: buyerEmail);
        var product = await _sales.CreateProductAsync(second ? "P-2" : "P-1", vatRate: "18");
        await _sales.ReceiveAsync(warehouse, product, 5m, 10.00m);
        return (warehouse, await _sales.DraftAsync(customer, warehouse, product, 2m, 20.00m, IssueDate));
    }

    /// <summary>A repeat records a second row for the same date with the same status, which changes nothing.</summary>
    private async Task RecordNotPayerAsync()
    {
        var response = await _sales.PostJsonAsync("/api/sales/vat-statuses", new { effectiveFrom = "2026-01-01", isVatPayer = false });
        Assert.True(response.StatusCode == HttpStatusCode.Created, await response.Content.ReadAsStringAsync(Ct));
    }

    private Task<HttpResponseMessage> RequestAsync(Guid invoice, string document) =>
        _sales.Client.GetAsync($"/api/sales/invoices/{invoice}/{document}", Ct);

    private async Task<HttpResponseMessage> GetAsync(Guid invoice, string document)
    {
        var response = await RequestAsync(invoice, document);
        Assert.True(response.StatusCode == HttpStatusCode.OK, await response.Content.ReadAsStringAsync(Ct));
        return response;
    }

    private static async Task RefusedAsync(HttpStatusCode status, string code, HttpResponseMessage response)
    {
        Assert.Equal(status, response.StatusCode);
        Assert.Equal(code, await SalesHarness.CodeOf(response));
    }

    private static async Task<string> TextAsync(HttpResponseMessage response) =>
        Text(await response.Content.ReadAsByteArrayAsync(Ct));

    /// <summary>The document's text without white space, so a phrase matches however the page wraps it.</summary>
    private static string Text(byte[] content)
    {
        using var pdf = UglyToad.PdfPig.PdfDocument.Open(content);
        return string.Concat(pdf.GetPages().SelectMany(page => page.Letters).SelectMany(letter => letter.Value)
            .Where(character => !char.IsWhiteSpace(character)));
    }

    private async Task<long> StoredCountAsync(Guid invoice)
    {
        await using NpgsqlConnection owner = await TestDatabase.OpenOwnerConnectionAsync(_sales.Handler.OwnerConnectionString, Ct);
        return await TestDatabase.CountAsync(
            owner,
            $"SELECT count(*) FROM sales.invoice_documents WHERE tenant_id = '{_sales.Tenant.Value}' AND invoice_id = '{invoice}'",
            Ct);
    }
}
