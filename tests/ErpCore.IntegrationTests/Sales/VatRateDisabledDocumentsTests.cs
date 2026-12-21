using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace ErpCore.IntegrationTests.Sales;

/// <summary>
/// Switching a VAT rate off (ADR-0009) only stops it being chosen for a product. Every document that already carries it keeps its lines
/// and totals: a posted invoice, a draft, and a credit note on that invoice, which still posts at the invoice's rate. A new draft for
/// the product, which keeps its rate, prices as before.
/// </summary>
public sealed class VatRateDisabledDocumentsTests(PostgresFixture postgres) : IAsyncLifetime, IClassFixture<PostgresFixture>
{
    private SalesHarness _sales = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _sales = new SalesHarness(postgres, "sales-vat-off");
        await _sales.InitializeAsync();
    }

    public async ValueTask DisposeAsync() => await _sales.DisposeAsync();

    [Fact]
    public async Task Documents_that_carry_a_switched_off_rate_keep_their_lines_and_totals()
    {
        var warehouse = await _sales.CreateWarehouseAsync();
        var customer = await _sales.CreateCustomerAsync();
        var product = await _sales.CreateProductAsync(vatRate: "23");
        await _sales.ReceiveAsync(warehouse, product, 20m, 10.00m);

        var invoice = await _sales.DraftAsync(customer, warehouse, product, 3m, 19.99m);
        var posted = await _sales.PostAndReadAsync(invoice);
        var invoiceLine = posted.GetProperty("lines").EnumerateArray().Single().GetProperty("id").GetGuid();
        var draft = await _sales.DraftAsync(customer, warehouse, product, 2m, 19.99m);
        var draftBefore = await ReadAsync(draft);
        var created = await _sales.PostJsonAsync(
            $"/api/sales/invoices/{invoice}/credit-notes",
            new { issueDate = "2026-11-28", lines = new[] { new { invoiceLineId = invoiceLine, quantity = "1" } } });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var note = (await created.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();
        var noteBefore = await ReadAsync(note);

        var off = await _sales.PutJsonAsync("/api/catalog/vat-rates/23", new { isEnabled = false, isDefault = false });
        Assert.True(off.StatusCode == HttpStatusCode.OK, await off.Content.ReadAsStringAsync(Ct));

        Assert.Equal(Money(posted), Money(await ReadAsync(invoice)));
        Assert.Equal(Money(draftBefore), Money(await ReadAsync(draft)));
        Assert.Equal(Money(noteBefore), Money(await ReadAsync(note)));

        // The credit note prices at the invoice's rate when it is posted after the switch.
        var postNote = await _sales.PostAsync(note);
        Assert.True(postNote.StatusCode == HttpStatusCode.OK, await postNote.Content.ReadAsStringAsync(Ct));
        var postedNote = await postNote.Content.ReadFromJsonAsync<JsonElement>(Ct);
        Assert.Equal(Money(noteBefore), Money(postedNote));

        // A new draft for the same product, which still carries 23, prices exactly as the draft made before the switch.
        var later = await _sales.DraftInvoiceAsync(customer, warehouse, product, 2m, 19.99m);
        Assert.True(later.StatusCode == HttpStatusCode.Created, await later.Content.ReadAsStringAsync(Ct));
        var laterId = (await later.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();
        Assert.Equal(Money(draftBefore), Money(await ReadAsync(laterId)));
    }

    private async Task<JsonElement> ReadAsync(Guid id) =>
        await _sales.Client.GetFromJsonAsync<JsonElement>($"/api/sales/invoices/{id}", Ct);

    /// <summary>The totals and, per line, the rate, quantity, price and amounts: what a switched-off rate must not change.</summary>
    private static string Money(JsonElement document)
    {
        var lines = document.GetProperty("lines").EnumerateArray().Select(line => string.Join(
            '|',
            line.GetProperty("vatRateCode").GetString(),
            line.GetProperty("vatPercent").GetString(),
            line.GetProperty("quantity").GetString(),
            line.GetProperty("unitPrice").GetString(),
            line.GetProperty("net").GetString(),
            line.GetProperty("vat").GetString(),
            line.GetProperty("gross").GetString()));
        return string.Join(
            '\n',
            new[] { $"{document.GetProperty("net").GetString()}|{document.GetProperty("vat").GetString()}|{document.GetProperty("gross").GetString()}" }
                .Concat(lines));
    }
}
