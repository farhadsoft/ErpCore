using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using ErpCore.Infrastructure.Logging;
using ErpCore.IntegrationTests.Auth;
using ErpCore.IntegrationTests.Sales;
using Microsoft.Extensions.Logging;

namespace ErpCore.IntegrationTests.Logging;

/// <summary>
/// One trace id from the request to the audit rows: a sales invoice posted with a <c>traceparent</c> header writes its request line, its
/// own audit row and the ledger's audit row (written by the posting handler, after the request) with that id. When the ledger refuses
/// the posting, its warning line carries the same trace id, the company and the member who posted, so the line leads back to the request.
/// </summary>
public sealed class TraceLogTests(PostgresFixture postgres) : IAsyncLifetime, IClassFixture<PostgresFixture>
{
    private readonly LogCapture _log = new();

    private BffHarness _host = null!;

    private SalesHarness _sales = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _host = new BffHarness(postgres, configureServices: _log.Register, environment: "Production");
        await _host.InitializeAsync();
        _sales = SalesHarness.OnHost(_host, "trace-log");
        await _sales.InitializeAsync();
    }

    public async ValueTask DisposeAsync()
    {
        await _sales.DisposeAsync();
        await _host.DisposeAsync();
    }

    [Fact]
    public async Task The_request_line_and_the_sales_and_ledger_audit_rows_carry_the_trace_id_of_traceparent()
    {
        var warehouse = await _sales.CreateWarehouseAsync();
        var customer = await _sales.CreateCustomerAsync();
        var product = await _sales.CreateProductAsync();
        await _sales.TrackedAsync(() => _sales.ReceiveAsync(warehouse, product, 10m, 10.00m));
        var invoice = await _sales.DraftAsync(customer, warehouse, product, 1m, 20.00m);
        var traceId = ActivityTraceId.CreateRandom().ToHexString();
        _log.Clear();

        await _sales.TrackedAsync(async () => Assert.Equal(HttpStatusCode.OK, (await PostWithTraceAsync(invoice, traceId)).StatusCode));

        Assert.Contains(_log.Json(ErpLogFields.RequestCategory), line =>
            line.GetProperty(ErpLogFields.Route).GetString() == "/api/sales/invoices/{id:guid}/post"
            && line.GetProperty(ErpLogFields.TraceId).GetString() == traceId);
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        var audited = await TestDatabase.StringsAsync(
            owner,
            $"SELECT DISTINCT entity_type FROM audit.entries WHERE tenant_id = '{_sales.Tenant.Value}' AND correlation_id = '{traceId}'",
            Ct);
        Assert.Contains("Invoice", audited);
        Assert.Contains("JournalEntry", audited);
    }

    [Fact]
    public async Task The_ledgers_refusal_line_carries_the_trace_id_the_company_and_the_member()
    {
        var warehouse = await _sales.CreateWarehouseAsync("REFUSE");
        var customer = await _sales.CreateCustomerAsync();
        var product = await _sales.CreateProductAsync("P-REFUSE");
        await _sales.TrackedAsync(() => _sales.ReceiveAsync(warehouse, product, 10m, 10.00m));

        // An account the chart points at but that no longer posts: the posting rule refuses it, the invoice still posts.
        Assert.Equal(
            HttpStatusCode.Created,
            (await _sales.PostJsonAsync("/api/ledger/accounts", new { code = "998", name = "Inactive VAT", type = "liability", parentCode = (string?)null })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await _sales.PutJsonAsync("/api/ledger/roles/vat_output", new { accountCode = "998" })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await _sales.PutJsonAsync("/api/ledger/accounts/998", new { name = "Inactive VAT", isActive = false })).StatusCode);

        var invoice = await _sales.DraftAsync(customer, warehouse, product, 1m, 20.00m);
        var traceId = ActivityTraceId.CreateRandom().ToHexString();
        var userId = (await _sales.Client.GetFromJsonAsync<System.Text.Json.JsonElement>("/bff/user", Ct)).GetProperty("userId").GetString();
        _log.Clear();

        await _sales.TrackedAsync(async () => Assert.Equal(HttpStatusCode.OK, (await PostWithTraceAsync(invoice, traceId)).StatusCode));

        var refusal = Assert.Single(_log.Lines, line => line.Level == LogLevel.Warning && line.Category.EndsWith("LedgerPostingService", StringComparison.Ordinal));
        using var json = System.Text.Json.JsonDocument.Parse(refusal.Text);
        var root = json.RootElement;
        Assert.Equal(traceId, root.GetProperty(ErpLogFields.TraceId).GetString());
        Assert.Equal(_sales.Tenant.Value.ToString(), root.GetProperty(ErpLogFields.CompanyId).GetString());
        Assert.Equal(userId, root.GetProperty(ErpLogFields.UserId).GetString());

        // The handler runs after the request: its line has no route of its own.
        Assert.False(root.TryGetProperty(ErpLogFields.Route, out _));
    }

    private Task<HttpResponseMessage> PostWithTraceAsync(Guid invoice, string traceId) =>
        BffHarness.PostJsonAsync(
            _sales.Client,
            $"/api/sales/invoices/{invoice}/post",
            new { },
            new Dictionary<string, string> { ["traceparent"] = $"00-{traceId}-{ActivitySpanId.CreateRandom().ToHexString()}-01" });
}
