using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ErpCore.IntegrationTests.Sales;
using Npgsql;

namespace ErpCore.IntegrationTests.Payments;

/// <summary>
/// The payment flow through the API: a posted invoice, a payment against it, the receivable it leaves, the ledger entry the event
/// produces, and the two refusals that matter (more than the invoice owes, and two payments racing for the last of it).
/// </summary>
public sealed class PaymentsFlowTests(PostgresFixture postgres) : IAsyncLifetime, IClassFixture<PostgresFixture>
{
    private SalesHarness _sales = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _sales = new SalesHarness(postgres, "payments");
        await _sales.InitializeAsync();
    }

    public async ValueTask DisposeAsync() => await _sales.DisposeAsync();

    [Fact]
    public async Task A_payment_settles_the_invoice_and_posts_cash_against_receivables()
    {
        var (invoice, _) = await PostedInvoiceAsync(3m, 20.00m, receive: 10m);

        HttpResponseMessage? recorded = null;
        await _sales.TrackedAsync(async () => recorded = await RecordAsync(invoice, "73.80", "bank"));
        Assert.Equal(HttpStatusCode.Created, recorded!.StatusCode);

        var receivable = await _sales.Client.GetFromJsonAsync<JsonElement>($"/api/payments/receivables/{invoice}", Ct);
        Assert.Equal("73.80", receivable.GetProperty("gross").GetString());
        Assert.Equal("0.00", receivable.GetProperty("outstanding").GetString());

        // The event reaches the ledger through the production route: bank debit 73.80, receivables credit 73.80.
        var entry = await SingleEntryAsync("payments.payment", invoiceId: null);
        Assert.Equal(73.80m, AmountOf(entry, "120"));
        Assert.Equal(-73.80m, AmountOf(entry, "200"));
    }

    [Fact]
    public async Task A_payment_above_the_open_amount_is_refused()
    {
        var (invoice, _) = await PostedInvoiceAsync(3m, 20.00m, receive: 10m);

        var refused = await RecordAsync(invoice, "80.00", "cash");

        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        var problem = await refused.Content.ReadFromJsonAsync<JsonElement>(Ct);
        Assert.Equal("payments.exceeds_outstanding", problem.GetProperty("code").GetString());
        Assert.Equal(
            "73.80",
            (await _sales.Client.GetFromJsonAsync<JsonElement>($"/api/payments/receivables/{invoice}", Ct))
            .GetProperty("outstanding").GetString());
    }

    [Fact]
    public async Task A_payment_dated_after_today_is_refused_and_records_nothing()
    {
        var (invoice, _) = await PostedInvoiceAsync(3m, 20.00m, receive: 10m);

        var refused = await RecordAsync(invoice, "73.80", "bank", _sales.TodayPlus(1));

        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        Assert.Equal("payments.date_future", await SalesHarness.CodeOf(refused));
        Assert.Equal(
            "73.80",
            (await _sales.Client.GetFromJsonAsync<JsonElement>($"/api/payments/receivables/{invoice}", Ct))
            .GetProperty("outstanding").GetString());
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        Assert.Equal(0, await TestDatabase.CountAsync(
            owner,
            $"SELECT count(*) FROM payments.payments WHERE tenant_id = '{_sales.Tenant.Value}'",
            Ct));
        Assert.Equal(0, await TestDatabase.CountAsync(
            owner,
            $"SELECT count(*) FROM ledger.journal_entries WHERE tenant_id = '{_sales.Tenant.Value}' AND source_type = 'payments.payment'",
            Ct));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public async Task A_payment_dated_today_or_earlier_is_recorded(int days)
    {
        var (invoice, _) = await PostedInvoiceAsync(3m, 20.00m, receive: 10m);

        Assert.Equal(HttpStatusCode.Created, (await RecordAsync(invoice, "10.00", "bank", _sales.TodayPlus(days))).StatusCode);
    }

    [Theory]
    [InlineData("25.9610", true, "payments.amount_format", "/amount")]
    [InlineData("10.00", false, "payments.date_invalid", "/paymentDate")]
    [InlineData("25.9610", false, "payments.amount_format", "/amount,/paymentDate")]
    public async Task A_refusal_names_only_what_is_wrong_the_amount_or_the_date(string amount, bool dated, string code, string fields)
    {
        var (invoice, _) = await PostedInvoiceAsync(3m, 20.00m, receive: 10m);

        var refused = await RecordAsync(invoice, amount, "bank", dated ? _sales.TodayPlus(0) : "31.12.2026");

        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        var problem = await refused.Content.ReadFromJsonAsync<JsonElement>(Ct);
        Assert.Equal(code, problem.GetProperty("code").GetString());
        Assert.Equal(fields, string.Join(',', problem.GetProperty("errors").EnumerateObject().Select(field => field.Name).Order(StringComparer.Ordinal)));
    }

    [Theory]
    [InlineData("1,000")]
    [InlineData("1,5")]
    [InlineData("1e3")]
    [InlineData(" 1")]
    [InlineData("1.505")]
    public async Task An_amount_that_is_not_a_plain_two_decimal_string_is_refused(string amount)
    {
        var (invoice, _) = await PostedInvoiceAsync(3m, 20.00m, receive: 10m);

        var refused = await RecordAsync(invoice, amount, "bank");

        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        var problem = await refused.Content.ReadFromJsonAsync<JsonElement>(Ct);
        Assert.Equal("payments.amount_format", problem.GetProperty("code").GetString());

        // Nothing was recorded: the invoice still owes its full amount.
        Assert.Equal(
            "73.80",
            (await _sales.Client.GetFromJsonAsync<JsonElement>($"/api/payments/receivables/{invoice}", Ct))
            .GetProperty("outstanding").GetString());
    }

    [Fact]
    public async Task A_payment_above_the_largest_amount_is_refused()
    {
        var (invoice, _) = await PostedInvoiceAsync(3m, 20.00m, receive: 10m);

        var refused = await RecordAsync(invoice, "10000000000000000.00", "bank");

        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        var problem = await refused.Content.ReadFromJsonAsync<JsonElement>(Ct);
        Assert.Equal("payments.amount_invalid", problem.GetProperty("code").GetString());
    }

    [Fact]
    public async Task A_plain_decimal_string_is_accepted()
    {
        var (invoice, _) = await PostedInvoiceAsync(3m, 20.00m, receive: 10m);

        Assert.Equal(HttpStatusCode.Created, (await RecordAsync(invoice, "1.50", "bank")).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await RecordAsync(invoice, "1.5", "bank")).StatusCode);
    }

    [Fact]
    public async Task Two_concurrent_payments_of_the_whole_invoice_produce_one_payment()
    {
        var (invoice, _) = await PostedInvoiceAsync(3m, 20.00m, receive: 10m);

        // Both read the same open amount; the advisory lock on the invoice serialises them, so the second sees nothing to pay.
        var responses = await Task.WhenAll(
            RecordAsync(invoice, "73.80", "bank"),
            RecordAsync(invoice, "73.80", "cash"));

        Assert.Single(responses, response => response.StatusCode == HttpStatusCode.Created);
        Assert.Single(responses, response => response.StatusCode == HttpStatusCode.Conflict);
        Assert.Equal(
            "0.00",
            (await _sales.Client.GetFromJsonAsync<JsonElement>($"/api/payments/receivables/{invoice}", Ct))
            .GetProperty("outstanding").GetString());
    }

    /// <summary>A posted invoice of the given quantity and price, returning its id and the sales harness tenant.</summary>
    private async Task<(Guid Invoice, Guid Customer)> PostedInvoiceAsync(decimal quantity, decimal unitPrice, decimal receive)
    {
        var warehouse = await _sales.CreateWarehouseAsync();
        var customer = await _sales.CreateCustomerAsync();
        var product = await _sales.CreateProductAsync();
        await _sales.ReceiveAsync(warehouse, product, receive, 10.00m);

        var invoice = await _sales.DraftAsync(customer, warehouse, product, quantity, unitPrice);
        Assert.Equal(HttpStatusCode.OK, (await _sales.PostAsync(invoice)).StatusCode);
        return (invoice, customer);
    }

    private Task<HttpResponseMessage> RecordAsync(Guid invoice, string amount, string method, string paymentDate = "2026-11-28") =>
        _sales.Handler.PostJsonAsync(
            "/api/payments/payments",
            new { invoiceId = invoice, amount, method, paymentDate });

    /// <summary>The one entry a source produced, as account → debit minus credit; the tracked session ended once it existed.</summary>
    private async Task<Dictionary<string, decimal>> SingleEntryAsync(string sourceType, Guid? invoiceId)
    {
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        var sql = invoiceId is null
            ? "SELECT id FROM ledger.journal_entries WHERE tenant_id = @tenant AND source_type = @type"
            : "SELECT id FROM ledger.journal_entries WHERE tenant_id = @tenant AND source_type = @type AND source_event_id = @event";
        await using var command = new NpgsqlCommand(sql, owner);
        command.Parameters.AddWithValue("tenant", _sales.Tenant.Value);
        command.Parameters.AddWithValue("type", sourceType);
        if (invoiceId is { } id)
        {
            command.Parameters.AddWithValue("event", id);
        }

        var ids = new List<Guid>();
        await using (var reader = await command.ExecuteReaderAsync(Ct))
        {
            while (await reader.ReadAsync(Ct))
            {
                ids.Add(reader.GetGuid(0));
            }
        }

        Assert.Single(ids);
        await using var lines = new NpgsqlCommand(
            "SELECT account_code, debit, credit FROM ledger.journal_lines WHERE entry_id = @entry",
            owner);
        lines.Parameters.AddWithValue("entry", ids[0]);
        var perAccount = new Dictionary<string, decimal>(StringComparer.Ordinal);
        await using (var reader = await lines.ExecuteReaderAsync(Ct))
        {
            while (await reader.ReadAsync(Ct))
            {
                perAccount[reader.GetString(0)] = reader.GetDecimal(1) - reader.GetDecimal(2);
            }
        }

        return perAccount;
    }

    private static decimal AmountOf(Dictionary<string, decimal> entry, string account) =>
        entry.TryGetValue(account, out var amount) ? amount : 0m;
}
