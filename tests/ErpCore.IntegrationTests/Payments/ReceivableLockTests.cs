using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ErpCore.IntegrationTests.Sales;
using ErpCore.Modules.Sales.Contracts;
using Npgsql;

namespace ErpCore.IntegrationTests.Payments;

/// <summary>
/// A payment and a credit note both decide from one invoice's outstanding amount, so both take the same advisory lock
/// (<see cref="ReceivableLock"/>). The proof is a held key: while the test holds it, each command waits instead of reading a balance
/// the other is about to change, and finishes once it is released.
/// </summary>
public sealed class ReceivableLockTests(PostgresFixture postgres) : IAsyncLifetime, IClassFixture<PostgresFixture>
{
    private SalesHarness _sales = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _sales = new SalesHarness(postgres, "receivable-lock");
        await _sales.InitializeAsync();
    }

    public async ValueTask DisposeAsync() => await _sales.DisposeAsync();

    [Fact]
    public async Task A_payment_waits_for_the_receivable_lock()
    {
        var (invoice, _) = await PostedInvoiceAsync();

        await using var owner = new NpgsqlConnection(postgres.MigrationsConnectionString);
        await owner.OpenAsync(Ct);
        await using var held = await owner.BeginTransactionAsync(Ct);
        await LockAsync(owner, invoice);

        // A command that took the key would finish in milliseconds; this one can only be waiting on it.
        var payment = RecordAsync(invoice, "10.00");
        await Assert.ThrowsAsync<TimeoutException>(() => payment.WaitAsync(TimeSpan.FromSeconds(2), Ct));

        await held.RollbackAsync(Ct);
        Assert.Equal(HttpStatusCode.Created, (await payment).StatusCode);
    }

    [Fact]
    public async Task A_credit_note_waits_for_the_receivable_lock()
    {
        var (invoice, line) = await PostedInvoiceAsync();

        await using var owner = new NpgsqlConnection(postgres.MigrationsConnectionString);
        await owner.OpenAsync(Ct);
        await using var held = await owner.BeginTransactionAsync(Ct);
        await LockAsync(owner, invoice);

        var created = await _sales.Handler.PostJsonAsync(
            $"/api/sales/invoices/{invoice}/credit-notes",
            new { issueDate = Today, lines = new[] { new { invoiceLineId = line, quantity = "1" } } });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var note = (await created.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();

        var posted = _sales.Handler.PostJsonAsync($"/api/sales/invoices/{note}/post", new { });
        await Assert.ThrowsAsync<TimeoutException>(() => posted.WaitAsync(TimeSpan.FromSeconds(2), Ct));

        await held.RollbackAsync(Ct);
        Assert.Equal(HttpStatusCode.OK, (await posted).StatusCode);
    }

    private static string Today => DateOnly.FromDateTime(DateTime.UtcNow).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);

    private static Task<int> LockAsync(NpgsqlConnection connection, Guid invoice) =>
        TestDatabase.ExecuteAsync(
            connection,
            $"SELECT pg_advisory_xact_lock(hashtext('{ReceivableLock.Key(invoice)}'))",
            Ct);

    private Task<HttpResponseMessage> RecordAsync(Guid invoice, string amount) =>
        _sales.Handler.PostJsonAsync(
            "/api/payments/payments",
            new { invoiceId = invoice, amount, method = "bank", paymentDate = Today });

    private async Task<(Guid Invoice, Guid Line)> PostedInvoiceAsync()
    {
        var warehouse = await _sales.CreateWarehouseAsync();
        var customer = await _sales.CreateCustomerAsync();
        var product = await _sales.CreateProductAsync();
        await _sales.ReceiveAsync(warehouse, product, 10m, 10.00m);

        var invoice = await _sales.DraftAsync(customer, warehouse, product, 3m, 20.00m);
        var posted = await _sales.PostAndReadAsync(invoice);
        var line = posted.GetProperty("lines").EnumerateArray().Single().GetProperty("id").GetGuid();
        return (invoice, line);
    }
}
