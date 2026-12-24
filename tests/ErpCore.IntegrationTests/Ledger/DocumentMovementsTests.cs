using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ErpCore.IntegrationTests.Auth;
using ErpCore.IntegrationTests.Sales;

namespace ErpCore.IntegrationTests.Ledger;

/// <summary>
/// The Hərəkətlər view of one sales document: GET /api/ledger/entries and GET /api/inventory/movements by source type and id return
/// that document's journal entry (and the reversals that follow it) and its stock movements, and nothing of another document or
/// another company. Real invoices and credit notes are posted, so a change of the key Sales stamps on its movements turns this red.
/// </summary>
public sealed class DocumentMovementsTests(PostgresFixture postgres, SharedHost host) : IAsyncLifetime, IClassFixture<SharedHost>, IClassFixture<PostgresFixture>
{
    private SalesHarness _sales = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _sales = SalesHarness.OnHost(await host.EnsureStartedAsync(postgres), "doc-moves");
        await _sales.InitializeAsync();
    }

    public async ValueTask DisposeAsync() => await _sales.DisposeAsync();

    [Fact]
    public async Task An_invoice_and_its_credit_note_list_only_their_own_entry_and_movements()
    {
        var warehouse = await _sales.CreateWarehouseAsync();
        var customer = await _sales.CreateCustomerAsync();
        var product = await _sales.CreateProductAsync();
        await _sales.TrackedAsync(() => _sales.ReceiveAsync(warehouse, product, 20m, 10.00m));

        var invoice = await PostTrackedAsync(await _sales.DraftAsync(customer, warehouse, product, 3m, 20.00m));
        var other = await PostTrackedAsync(await _sales.DraftAsync(customer, warehouse, product, 2m, 20.00m));
        var line = invoice.GetProperty("lines").EnumerateArray().Single().GetProperty("id").GetGuid();
        var invoiceId = invoice.GetProperty("id").GetGuid();
        var otherId = other.GetProperty("id").GetGuid();

        var created = await _sales.PostJsonAsync(
            $"/api/sales/invoices/{invoiceId}/credit-notes",
            new { issueDate = "2026-11-28", lines = new[] { new { invoiceLineId = line, quantity = "1" } } });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var noteId = (await created.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();
        await PostTrackedAsync(noteId);

        // The journal: one entry each, named by its own document, balanced, with the invoice's receivable at its gross.
        var entry = Assert.Single(await EntriesAsync("sales.invoice", invoiceId));
        Assert.Equal("sales.invoice", entry.GetProperty("sourceType").GetString());
        Assert.Equal(invoiceId, entry.GetProperty("sourceEventId").GetGuid());
        Assert.Equal(SalesHarness.Amount(entry.GetProperty("totalDebit")), SalesHarness.Amount(entry.GetProperty("totalCredit")));
        Assert.Equal(73.80m, Debit(entry, "200"));
        Assert.Equal(otherId, Assert.Single(await EntriesAsync("sales.invoice", otherId)).GetProperty("sourceEventId").GetGuid());
        var noteEntry = Assert.Single(await EntriesAsync("sales.credit_note", noteId));
        Assert.Equal("sales.credit_note", noteEntry.GetProperty("sourceType").GetString());
        Assert.Equal(noteId, noteEntry.GetProperty("sourceEventId").GetGuid());

        // An invoice id asked for as a credit note is not that document.
        Assert.Empty(await EntriesAsync("sales.credit_note", invoiceId));

        // The stock: the invoice issued 3, the other invoice 2, the credit note took 1 back; the receipt is in none of them.
        var issued = Assert.Single(await MovementsAsync("sales.invoice", invoiceId));
        Assert.Equal(-3m, SalesHarness.Amount(issued.GetProperty("quantity")));
        var otherIssued = Assert.Single(await MovementsAsync("sales.invoice", otherId));
        Assert.Equal(-2m, SalesHarness.Amount(otherIssued.GetProperty("quantity")));
        Assert.NotEqual(issued.GetProperty("id").GetGuid(), otherIssued.GetProperty("id").GetGuid());
        var returned = Assert.Single(await MovementsAsync("sales.credit_note", noteId));
        Assert.Equal(1m, SalesHarness.Amount(returned.GetProperty("quantity")));
        Assert.Empty(await MovementsAsync("sales.credit_note", invoiceId));
    }

    [Fact]
    public async Task A_reversed_entry_is_listed_with_its_reversal()
    {
        var warehouse = await _sales.CreateWarehouseAsync();
        var customer = await _sales.CreateCustomerAsync();
        var product = await _sales.CreateProductAsync();
        await _sales.TrackedAsync(() => _sales.ReceiveAsync(warehouse, product, 5m, 10.00m));
        var invoiceId = (await PostTrackedAsync(await _sales.DraftAsync(customer, warehouse, product, 1m, 20.00m))).GetProperty("id").GetGuid();
        var original = Assert.Single(await EntriesAsync("sales.invoice", invoiceId)).GetProperty("id").GetGuid();

        var reversed = await _sales.PostJsonAsync($"/api/ledger/entries/{original}/reverse", new { date = "2026-11-29" });
        Assert.True(reversed.StatusCode == HttpStatusCode.OK, await reversed.Content.ReadAsStringAsync(Ct));

        var entries = await EntriesAsync("sales.invoice", invoiceId);
        Assert.Equal(2, entries.Count);
        Assert.Equal(original, entries[0].GetProperty("id").GetGuid());
        Assert.Equal("sales.invoice.reversal", entries[1].GetProperty("sourceType").GetString());
        Assert.Equal(original, entries[1].GetProperty("reversesEntryId").GetGuid());
        Assert.Equal(Debit(entries[0], "200"), Credit(entries[1], "200"));
        // The reversal says what it reverses, in the company's language (this company is Polish), and holds no internal id.
        var originalText = entries[0].GetProperty("description").GetString()!;
        Assert.Equal($"Reversal: {originalText}", entries[1].GetProperty("description").GetString());
    }

    [Fact]
    public async Task A_draft_and_another_companys_document_list_nothing()
    {
        var warehouse = await _sales.CreateWarehouseAsync();
        var customer = await _sales.CreateCustomerAsync();
        var product = await _sales.CreateProductAsync();
        await _sales.TrackedAsync(() => _sales.ReceiveAsync(warehouse, product, 5m, 10.00m));
        var draft = await _sales.DraftAsync(customer, warehouse, product, 1m, 20.00m);
        Assert.Empty(await EntriesAsync("sales.invoice", draft));
        Assert.Empty(await MovementsAsync("sales.invoice", draft));

        var posted = (await PostTrackedAsync(await _sales.DraftAsync(customer, warehouse, product, 1m, 20.00m))).GetProperty("id").GetGuid();
        Assert.Single(await EntriesAsync("sales.invoice", posted));

        var other = SalesHarness.OnHost(_sales.Handler, "doc-moves-other");
        await other.InitializeAsync();
        try
        {
            Assert.Empty(await EntriesAsync("sales.invoice", posted, other.Client));
            Assert.Empty(await MovementsAsync("sales.invoice", posted, other.Client));
        }
        finally
        {
            await other.DisposeAsync();
        }
    }

    [Theory]
    [InlineData("/api/ledger/entries?sourceType=inventory.movement&sourceId=0195f6a0-0000-7000-8000-000000000001", "ledger.request_invalid")]
    [InlineData("/api/ledger/entries?sourceType=sales.invoice", "ledger.request_invalid")]
    [InlineData("/api/inventory/movements?sourceType=stock.count&sourceId=0195f6a0-0000-7000-8000-000000000001", "inventory.request_invalid")]
    [InlineData("/api/inventory/movements?sourceType=sales.invoice", "inventory.request_invalid")]
    [InlineData("/api/inventory/movements?sourceId=0195f6a0-0000-7000-8000-000000000001", "inventory.request_invalid")]
    public async Task A_source_lookup_needs_a_sales_document_type_and_an_id(string path, string code)
    {
        var response = await _sales.Client.GetAsync(path, Ct);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(code, await SalesHarness.CodeOf(response));
    }

    [Fact]
    public async Task A_member_without_ledger_read_gets_403_for_the_documents_entries()
    {
        var email = $"warehouse-{Guid.NewGuid():N}@example.com";
        Assert.Equal(HttpStatusCode.Created, (await BffHarness.InviteAsync(_sales.Client, email, ["Warehouse"])).StatusCode);
        using var browser = _sales.Handler.NewBrowser();
        await _sales.Handler.AcceptInvitationAsync(browser, email);
        await BffHarness.LoginAsync(browser, email);

        var response = await browser.GetAsync($"/api/ledger/entries?sourceType=sales.invoice&sourceId={Guid.NewGuid()}", Ct);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    private async Task<JsonElement> PostTrackedAsync(Guid invoice)
    {
        JsonElement posted = default;
        await _sales.TrackedAsync(async () => posted = await _sales.PostAndReadAsync(invoice));
        return posted;
    }

    private Task<List<JsonElement>> EntriesAsync(string sourceType, Guid id, HttpClient? client = null) =>
        ItemsAsync($"/api/ledger/entries?sourceType={sourceType}&sourceId={id}", client);

    private Task<List<JsonElement>> MovementsAsync(string sourceType, Guid id, HttpClient? client = null) =>
        ItemsAsync($"/api/inventory/movements?sourceType={sourceType}&sourceId={id}", client);

    private async Task<List<JsonElement>> ItemsAsync(string path, HttpClient? client)
    {
        var response = await (client ?? _sales.Client).GetAsync(path, Ct);
        Assert.True(response.StatusCode == HttpStatusCode.OK, await response.Content.ReadAsStringAsync(Ct));
        return [.. (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("items").EnumerateArray()];
    }

    private static decimal Debit(JsonElement entry, string account) =>
        entry.GetProperty("lines").EnumerateArray()
            .Where(line => line.GetProperty("accountCode").GetString() == account)
            .Sum(line => SalesHarness.Amount(line.GetProperty("debit")));

    private static decimal Credit(JsonElement entry, string account) =>
        entry.GetProperty("lines").EnumerateArray()
            .Where(line => line.GetProperty("accountCode").GetString() == account)
            .Sum(line => SalesHarness.Amount(line.GetProperty("credit")));
}
