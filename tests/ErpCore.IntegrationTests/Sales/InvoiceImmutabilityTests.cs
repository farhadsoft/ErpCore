using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ErpCore.SharedKernel;
using Npgsql;

namespace ErpCore.IntegrationTests.Sales;

/// <summary>
/// A posted invoice is immutable: the draft routes refuse it, a second posting is a conflict, and the runtime role has no DELETE on
/// the table at all -- a correction is a credit note, not an edit or a deletion.
/// </summary>
public sealed class InvoiceImmutabilityTests(PostgresFixture postgres) : IAsyncLifetime, IClassFixture<PostgresFixture>
{
    private SalesHarness _sales = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _sales = new SalesHarness(postgres, "sales-immutable");
        await _sales.InitializeAsync();
    }

    public async ValueTask DisposeAsync() => await _sales.DisposeAsync();

    [Fact]
    public async Task A_posted_invoice_is_not_editable_and_not_posted_twice()
    {
        var warehouse = await _sales.CreateWarehouseAsync();
        var customer = await _sales.CreateCustomerAsync();
        var product = await _sales.CreateProductAsync();
        await _sales.ReceiveAsync(warehouse, product, 10m, 10.00m);

        var invoice = await _sales.DraftAsync(customer, warehouse, product, 1m, 20.00m);
        await _sales.PostAndReadAsync(invoice);

        var changed = await _sales.Handler.PutJsonAsync(
            $"/api/sales/invoices/{invoice}",
            new
            {
                customerId = customer,
                issueDate = "2026-11-28",
                saleDate = (string?)null,
                warehouseId = warehouse,
                lines = new[] { new { productId = product, quantity = "2", unitPrice = "20.00", discountPercent = "0" } },
            });
        Assert.Equal(HttpStatusCode.Conflict, changed.StatusCode);
        Assert.Equal("sales.invoice_posted", await SalesHarness.CodeOf(changed));

        var again = await _sales.PostAsync(invoice);
        Assert.Equal(HttpStatusCode.Conflict, again.StatusCode);
        Assert.Equal("sales.invoice_posted", await SalesHarness.CodeOf(again));

        // The document still says what it said.
        var read = await _sales.Client.GetFromJsonAsync<JsonElement>($"/api/sales/invoices/{invoice}", Ct);
        Assert.Equal("24.60", read.GetProperty("gross").GetString());
        Assert.Equal(9m, await _sales.StockAsync(warehouse, product));
    }

    [Fact]
    public async Task The_runtime_role_cannot_delete_an_invoice()
    {
        await using var app = await TestDatabase.OpenAppConnectionAsync(postgres.AppConnectionString, TenantId.New(), Ct);

        var failure = await Assert.ThrowsAsync<PostgresException>(
            () => TestDatabase.ExecuteAsync(app, "DELETE FROM sales.invoices", Ct));

        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, failure.SqlState);
        Assert.Contains("permission denied for table invoices", failure.MessageText, StringComparison.Ordinal);
    }
}
