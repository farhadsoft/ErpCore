using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ErpCore.IntegrationTests.Auth;
using ErpCore.IntegrationTests.Sales;
using static ErpCore.IntegrationTests.Auth.LocationScopeSetup;

namespace ErpCore.IntegrationTests.Inventory;

/// <summary>
/// The report of transfer differences and losses over the database (transfer plan 3.11): its period, pages and totals, and who reads
/// a cost or downloads it. The figures of a line are unit-tested; the shop scope is in the location scope tests.
///
/// Each Fact has a host of its own: one moves the clock.
/// </summary>
public sealed class TransferDifferencesReportTests(PostgresFixture postgres) : IAsyncLifetime, IClassFixture<PostgresFixture>
{
    private const string Route = "/api/inventory/transfer-differences";

    private SalesHarness _company = null!;

    private Guid _depot;

    private Guid _shop;

    private Guid _product;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _company = new SalesHarness(postgres, "differences");
        await _company.InitializeAsync();
        _depot = await _company.CreateWarehouseAsync("DEPOT");
        _shop = await _company.CreateWarehouseAsync("SHOP");
        _product = await _company.CreateProductAsync();
        await _company.TrackedAsync(() => _company.ReceiveAsync(_depot, _product, 30m, 6m));
        Assert.Equal(HttpStatusCode.OK, (await _company.PutJsonAsync("/api/inventory/settings", new { allowNegativeStock = false })).StatusCode);
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(_company.Handler.OwnerConnectionString, Ct);
        await TestDatabase.ExecuteAsync(
            owner,
            $"UPDATE inventory.settings SET require_transfer_receipt = true WHERE tenant_id = '{_company.Tenant.Value}'",
            Ct);
    }

    public async ValueTask DisposeAsync() => await _company.DisposeAsync();

    [Fact]
    public async Task A_row_stays_in_the_period_it_was_first_recorded_in_and_the_totals_are_of_every_row()
    {
        var first = await SendAsync("10");
        await ActAsync(first, "receipts", new { lineNo = 1, good = "6", damagedIn = "1", damagedBack = "1" });
        var second = await SendAsync("4");
        _company.Handler.Clock.Advance(TimeSpan.FromSeconds(1));
        await ActAsync(second, "receipts", new { lineNo = 1, good = "3" });
        var found = _company.Today;

        _company.Handler.Clock.Advance(TimeSpan.FromDays(1));
        await _company.SignInAgainAsync();
        await ActAsync(first, "write-offs", new { lineNo = 1, neverArrived = "1" });
        await ActAsync(first, "return-confirmations", new { lineNo = 1, quantity = "1" });
        var closed = _company.Today;

        var report = await ReadAsync($"{Route}?from={found}&to={found}");
        Assert.Equal(2, report.GetProperty("count").GetInt32());
        AssertTotals(report, writtenOff: 6m, stillOpen: 12m);
        var row = Assert.Single(report.GetProperty("items").EnumerateArray(), item => item.GetProperty("documentId").GetGuid() == first);

        // Short 2 and damaged 2 are the 1 taken in, the 1 sent back, the 1 written off and the 1 still open.
        Assert.Equal(
            (2m, 2m, 1m, 1m, 0m, 1m, 1m, 0m),
            (Number(row, "short"), Number(row, "damaged"), Number(row, "takenIn"), Number(row, "sentBack"),
                Number(row, "neverArrived"), Number(row, "writtenOff"), Number(row, "stillOpen"), Number(row, "goingBack")));
        Assert.Equal((6m, 6m, 6m, 6m), (Cost(row, "takenInCost"), Cost(row, "sentBackCost"), Cost(row, "writtenOffCost"), Cost(row, "stillOpenCost")));
        Assert.Equal(closed, row.GetProperty("writtenOffOn").GetString());
        Assert.Equal(("received", found), ActionOf(row, "recorded"));
        Assert.Equal(("return_confirmed", closed), ActionOf(row, "last"));

        // What happened the next day does not bring the row into that day.
        Assert.Equal(0, (await ReadAsync($"{Route}?from={closed}")).GetProperty("count").GetInt32());

        var page = await ReadAsync($"{Route}?limit=1");
        var next = page.GetProperty("nextCursor").GetGuid();
        var rest = await ReadAsync($"{Route}?limit=1&cursor={next}");
        Assert.Equal(
            [second, first],
            new[] { page, rest }.Select(part => Assert.Single(part.GetProperty("items").EnumerateArray()).GetProperty("documentId").GetGuid()));
        Assert.Equal(JsonValueKind.Null, rest.GetProperty("nextCursor").ValueKind);
        AssertTotals(rest, writtenOff: 6m, stillOpen: 12m);

        // Each filter leaves its own rows: both lines were short, only the first was damaged, and both left the depot.
        foreach (var (filter, rows) in new[]
        {
            ("reason=short", 2), ("reason=damaged", 1), ("reason=extra", 0), ($"productId={_product}", 2),
            ($"productId={Guid.NewGuid()}", 0), ($"fromWarehouseId={_depot}", 2), ($"fromWarehouseId={_shop}", 0),
        })
        {
            Assert.Equal((filter, rows), (filter, (await ReadAsync($"{Route}?{filter}")).GetProperty("count").GetInt32()));
        }

        foreach (var wrong in new[] { "reason=lost", $"from={closed}&to={found}" })
        {
            using var refused = await _company.Client.GetAsync($"{Route}?{wrong}", Ct);
            Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        }
    }

    [Fact]
    public async Task A_cost_needs_the_cost_right_and_the_file_needs_the_export_right()
    {
        var document = await SendAsync("10");
        await ActAsync(document, "receipts", new { lineNo = 1, good = "9" });

        var reader = await MemberAsync(_company.Handler, _company.Client, "Sales");
        await GrantAsync(_company.Handler, _company.Client, reader.Email, ["inventory.read"]);
        var shown = await reader.Browser.GetStringAsync(Route, Ct);
        Assert.Contains("\"count\":1", shown, StringComparison.Ordinal);
        Assert.DoesNotContain("cost", shown, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("currency", shown, StringComparison.OrdinalIgnoreCase);
        using (var refused = await reader.Browser.GetAsync($"{Route}/export?format=csv", Ct))
        {
            Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
        }

        await GrantAsync(_company.Handler, _company.Client, reader.Email, ["inventory.read", "reporting.export"]);
        var theirs = await reader.Browser.GetStringAsync($"{Route}/export?format=csv", Ct);
        Assert.Contains("Still open", theirs, StringComparison.Ordinal);
        Assert.DoesNotContain("cost", theirs, StringComparison.OrdinalIgnoreCase);

        var own = await _company.Client.GetStringAsync($"{Route}/export?format=csv", Ct);
        Assert.Contains("Written off cost", own, StringComparison.Ordinal);

        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(_company.Handler.OwnerConnectionString, Ct);
        Assert.Equal(
            2L,
            await TestDatabase.CountAsync(
                owner,
                $"SELECT count(*) FROM audit.entries WHERE tenant_id = '{_company.Tenant.Value}' AND entity_type = 'inventory.transfer_differences' AND action = 'export'",
                Ct));
    }

    private static void AssertTotals(JsonElement report, decimal writtenOff, decimal stillOpen) =>
        Assert.Equal((writtenOff, stillOpen), (Cost(report, "writtenOffCost"), Cost(report, "stillOpenCost")));

    private static decimal Number(JsonElement row, string field) =>
        decimal.Parse(row.GetProperty(field).GetString()!, CultureInfo.InvariantCulture);

    private static decimal Cost(JsonElement element, string field) => SalesHarness.Amount(element.GetProperty(field).GetProperty("amount"));

    private static (string?, string?) ActionOf(JsonElement row, string field) =>
        (row.GetProperty(field).GetProperty("action").GetString(), row.GetProperty(field).GetProperty("date").GetString());

    private async Task<JsonElement> ReadAsync(string path)
    {
        var response = await _company.Client.GetAsync(path, Ct);
        Assert.True(response.IsSuccessStatusCode, $"{path} answered {(int)response.StatusCode}: {await response.Content.ReadAsStringAsync(Ct)}");
        return await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
    }

    private async Task<Guid> SendAsync(string quantity)
    {
        var document = Guid.Empty;
        await _company.TrackedAsync(async () =>
            document = await CreatedDocumentAsync(await _company.PostJsonAsync(
                "/api/inventory/transfers",
                new { warehouseId = _depot, targetWarehouseId = _shop, lines = new[] { new { productId = _product, quantity } } })));
        return document;
    }

    private static async Task<Guid> CreatedDocumentAsync(HttpResponseMessage response)
    {
        var body = await response.Content.ReadAsStringAsync(Ct);
        Assert.True(response.StatusCode == HttpStatusCode.Created, $"{(int)response.StatusCode} {body}");
        return JsonDocument.Parse(body).RootElement.GetProperty("documentId").GetGuid();
    }

    private async Task ActAsync(Guid document, string route, object line) =>
        await _company.TrackedAsync(async () =>
        {
            using var response = await BffHarness.PostJsonAsync(
                _company.Client,
                $"/api/inventory/documents/{document}/{route}",
                new { lines = new[] { line } },
                new Dictionary<string, string> { ["Idempotency-Key"] = Guid.NewGuid().ToString("N") });
            Assert.True(response.StatusCode == HttpStatusCode.OK, $"{route}: {await response.Content.ReadAsStringAsync(Ct)}");
        });
}
