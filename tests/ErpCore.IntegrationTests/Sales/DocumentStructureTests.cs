using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace ErpCore.IntegrationTests.Sales;

/// <summary>
/// The document structure: from an order, its invoice or one of the invoice's credit notes the web app reaches the
/// same chain through the links each document carries, and <c>correctsInvoiceId</c> lists exactly the credit notes of one invoice. The
/// chain's amounts add up to what the receivable of the invoice says.
/// </summary>
public sealed class DocumentStructureTests(PostgresFixture postgres) : IAsyncLifetime, IClassFixture<PostgresFixture>
{
    private SalesHarness _sales = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _sales = new SalesHarness(postgres, "doc-structure");
        await _sales.InitializeAsync();
    }

    public async ValueTask DisposeAsync() => await _sales.DisposeAsync();

    [Fact]
    public async Task The_credit_notes_of_one_invoice_are_listed_and_the_chain_adds_up_from_any_document()
    {
        var warehouse = await _sales.CreateWarehouseAsync();
        var customer = await _sales.CreateCustomerAsync();
        var product = await _sales.CreateProductAsync();
        await _sales.ReceiveAsync(warehouse, product, 10m, 10m);

        var order = await OrderAsync(customer, product);
        var invoice = await InvoiceOrderAsync(order, warehouse);
        var posted = await _sales.PostAndReadAsync(invoice);
        var line = posted.GetProperty("lines").EnumerateArray().Single().GetProperty("id").GetGuid();

        // A second invoice with its own credit note: the filter must leave it out.
        var other = await _sales.DraftAsync(customer, warehouse, product, 1m, 50m);
        var otherLine = (await _sales.PostAndReadAsync(other)).GetProperty("lines").EnumerateArray().Single().GetProperty("id").GetGuid();
        var foreignNote = await CreditAsync(other, otherLine, "1");

        var firstNote = await CreditAsync(invoice, line, "1");
        var secondNote = await CreditAsync(invoice, line, "1");
        var payment = await PayAsync(invoice, "20.00");

        var notes = await ListAsync($"/api/sales/invoices?correctsInvoiceId={invoice}");
        Assert.Equal([secondNote, firstNote], notes.Select(Id));
        Assert.All(notes, note => Assert.Equal("credit_note", note.GetProperty("kind").GetString()));
        Assert.Equal([foreignNote], (await ListAsync($"/api/sales/invoices?correctsInvoiceId={other}")).Select(Id));
        Assert.Empty(await ListAsync($"/api/sales/invoices?correctsInvoiceId={firstNote}"));

        // Every document of the chain leads to the same invoice, and the invoice back to its order.
        var fromOrder = await ReadAsync($"/api/sales/orders/{order}");
        Assert.Equal(invoice, fromOrder.GetProperty("invoiceId").GetGuid());
        var fromInvoice = await ReadAsync($"/api/sales/invoices/{invoice}");
        Assert.Equal(order, fromInvoice.GetProperty("orderId").GetGuid());
        foreach (var note in new[] { firstNote, secondNote })
        {
            Assert.Equal(invoice, (await ReadAsync($"/api/sales/invoices/{note}")).GetProperty("correctsInvoiceId").GetGuid());
        }

        var payments = await ListAsync($"/api/payments/payments?invoiceId={invoice}");
        Assert.Equal([payment], payments.Select(Id));
        Assert.Equal("payment", payments[0].GetProperty("kind").GetString());

        // The sums the dialog shows are the documents' own, and they match the receivable.
        var receivable = await ReadAsync($"/api/payments/receivables/{invoice}");
        Assert.Equal(SalesHarness.Amount(fromInvoice.GetProperty("gross")), SalesHarness.Amount(receivable.GetProperty("gross")));
        Assert.Equal(notes.Sum(note => SalesHarness.Amount(note.GetProperty("gross"))), SalesHarness.Amount(receivable.GetProperty("credited")));
        Assert.Equal(payments.Sum(row => SalesHarness.Amount(row.GetProperty("amount"))), SalesHarness.Amount(receivable.GetProperty("paid")));
        Assert.Equal(
            SalesHarness.Amount(receivable.GetProperty("gross"))
                - SalesHarness.Amount(receivable.GetProperty("credited"))
                - SalesHarness.Amount(receivable.GetProperty("paid")),
            SalesHarness.Amount(receivable.GetProperty("outstanding")));
    }

    private static Guid Id(JsonElement row) => row.GetProperty("id").GetGuid();

    private async Task<JsonElement> ReadAsync(string path) => await _sales.Client.GetFromJsonAsync<JsonElement>(path, Ct);

    private async Task<List<JsonElement>> ListAsync(string path) => [.. (await ReadAsync(path)).EnumerateArray()];

    private async Task<Guid> OrderAsync(Guid customer, Guid product)
    {
        var response = await _sales.PostJsonAsync(
            "/api/sales/orders",
            new
            {
                customerId = customer,
                orderDate = "2026-11-27",
                lines = new[] { new { productId = product, quantity = "3", unitPrice = "100", discountPercent = "0" } },
            });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();
    }

    private async Task<Guid> InvoiceOrderAsync(Guid order, Guid warehouse)
    {
        var response = await _sales.PostJsonAsync(
            $"/api/sales/orders/{order}/invoice",
            new { issueDate = "2026-11-28", warehouseId = warehouse });
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync(Ct));
        return (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();
    }

    private async Task<Guid> CreditAsync(Guid invoice, Guid line, string quantity)
    {
        var created = await _sales.PostJsonAsync(
            $"/api/sales/invoices/{invoice}/credit-notes",
            new { issueDate = "2026-11-29", lines = new[] { new { invoiceLineId = line, quantity } } });
        Assert.True(created.StatusCode == HttpStatusCode.Created, await created.Content.ReadAsStringAsync(Ct));
        var note = (await created.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();
        await _sales.PostAndReadAsync(note);
        return note;
    }

    private async Task<Guid> PayAsync(Guid invoice, string amount)
    {
        var response = await _sales.PostJsonAsync(
            "/api/payments/payments",
            new
            {
                invoiceId = invoice,
                amount,
                method = "bank",
                paymentDate = DateOnly.FromDateTime(DateTime.UtcNow).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            });
        Assert.True(response.StatusCode == HttpStatusCode.Created, await response.Content.ReadAsStringAsync(Ct));
        return (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();
    }
}
