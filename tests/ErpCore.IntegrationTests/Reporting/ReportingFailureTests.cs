using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ErpCore.IntegrationTests.Auth;
using ErpCore.IntegrationTests.Sales;

namespace ErpCore.IntegrationTests.Reporting;

/// <summary>
/// A posting the ledger refused is counted as a failure, not as a posting in flight: the report's banner names it, and the comparison
/// stays over what was posted. The refusal is made real the way the ledger's own tests make one: the output-VAT role points at an
/// inactive account, so posting the invoice records a failure. The role is not restored afterwards — the Fact owns the company, and the
/// unusable role is exactly the state it asserts.
/// </summary>
public sealed class ReportingFailureTests(PostgresFixture postgres) : IAsyncLifetime, IClassFixture<PostgresFixture>
{
    private BffHarness _host = null!;

    private SalesHarness _sales = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _host = new BffHarness(postgres);
        await _host.InitializeAsync();
        _sales = SalesHarness.OnHost(_host, "reports-failure");
        await _sales.InitializeAsync();
    }

    public async ValueTask DisposeAsync()
    {
        await _sales.DisposeAsync();
        await _host.DisposeAsync();
    }

    [Fact]
    public async Task A_refused_posting_is_reported_as_a_failure_and_not_as_pending()
    {
        var warehouse = await _sales.CreateWarehouseAsync();
        var product = await _sales.CreateProductAsync("P-1");
        var customer = await _sales.CreateCustomerAsync("Failure Co", "1111111111");

        // Stock first: the receipt provisions the chart, so the only thing missing afterwards is the VAT role made unusable below.
        await _sales.TrackedAsync(() => _sales.ReceiveAsync(warehouse, product, 5m, 1.00m));

        var created = await _sales.PostJsonAsync(
            "/api/ledger/accounts",
            new { code = "999", name = "Inactive VAT", type = "liability", parentCode = (string?)null });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        Assert.Equal(
            HttpStatusCode.OK,
            (await _sales.PutJsonAsync("/api/ledger/roles/vat_output", new { accountCode = "999" })).StatusCode);
        Assert.Equal(
            HttpStatusCode.OK,
            (await _sales.PutJsonAsync("/api/ledger/accounts/999", new { name = "Inactive VAT", isActive = false })).StatusCode);

        var invoice = await _sales.DraftAsync(customer, warehouse, product, 1m, 20.00m, issueDate: "2026-02-10");
        await _sales.TrackedAsync(async () =>
            Assert.Equal(HttpStatusCode.OK, (await _sales.PostAsync(invoice)).StatusCode));

        var report = await ReadAsync("/api/reporting/sales?from=2026-02-01&to=2026-02-28&groupBy=period");
        var reconciliation = report.GetProperty("reconciliation");

        Assert.Equal(1, reconciliation.GetProperty("unresolvedFailures").GetInt32());
        Assert.Equal(0, reconciliation.GetProperty("pendingPostings").GetInt32());
        Assert.True(reconciliation.GetProperty("matches").GetBoolean());
        Assert.Equal(0m, Amount(reconciliation, "subLedger"));
        Assert.Equal(0m, Amount(reconciliation, "ledger"));
        // The report still shows the document: a refused posting is a ledger problem, not a missing sale.
        Assert.Equal(20.00m, Amount(report.GetProperty("totals"), "net"));
    }

    private async Task<JsonElement> ReadAsync(string path)
    {
        var response = await _sales.Client.GetAsync(path, Ct);
        Assert.True(response.IsSuccessStatusCode, $"{path} answered {(int) response.StatusCode}: {await response.Content.ReadAsStringAsync(Ct)}");
        return await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
    }

    private static decimal Amount(JsonElement element, string name) =>
        decimal.Parse(element.GetProperty(name).GetString()!, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture);
}
