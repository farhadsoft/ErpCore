using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace ErpCore.IntegrationTests.Sales;

/// <summary>A change sent to a credit-note draft must not leave it unable to post: its lines say which invoice lines they correct.</summary>
public sealed class CreditNoteDraftEditTests(PostgresFixture postgres) : IAsyncLifetime, IClassFixture<PostgresFixture>
{
    private SalesHarness _sales = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _sales = new SalesHarness(postgres, "sales-credit-edit");
        await _sales.InitializeAsync();
    }

    public async ValueTask DisposeAsync() => await _sales.DisposeAsync();

    [Fact]
    public async Task A_put_on_a_credit_note_draft_leaves_it_postable()
    {
        var warehouse = await _sales.CreateWarehouseAsync();
        var customer = await _sales.CreateCustomerAsync();
        var product = await _sales.CreateProductAsync();
        await _sales.ReceiveAsync(warehouse, product, 10m, 10.00m);
        var invoice = await _sales.DraftAsync(customer, warehouse, product, 2m, 20.00m);
        var line = (await _sales.PostAndReadAsync(invoice)).GetProperty("lines").EnumerateArray().Single().GetProperty("id").GetGuid();
        var created = await _sales.PostJsonAsync(
            $"/api/sales/invoices/{invoice}/credit-notes",
            new { issueDate = "2026-11-28", lines = new[] { new { invoiceLineId = line, quantity = "1" } } });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var draft = await created.Content.ReadFromJsonAsync<JsonElement>(Ct);
        var id = draft.GetProperty("id").GetGuid();

        var put = await _sales.PutJsonAsync(
            $"/api/sales/invoices/{id}",
            new
            {
                customerId = customer,
                issueDate = "2026-11-29",
                saleDate = (string?) null,
                warehouseId = warehouse,
                version = draft.GetProperty("version").GetInt32(),
                lines = new[] { new { productId = product, quantity = "1", unitPrice = "20.00", discountPercent = "0" } },
            });
        var refusal = await put.Content.ReadAsStringAsync(Ct);
        var posted = await _sales.PostAsync(id);

        var body = await posted.Content.ReadAsStringAsync(Ct);
        Assert.True(posted.StatusCode == HttpStatusCode.OK, $"PUT {(int) put.StatusCode}, then post {(int) posted.StatusCode}: {body}");
        Assert.Equal(HttpStatusCode.Conflict, put.StatusCode);
        Assert.Contains("sales.credit_note_fixed", refusal, StringComparison.Ordinal);
    }
}
