using System.Globalization;
using System.Net.Http.Json;
using System.Text.Json;
using ErpCore.IntegrationTests.Auth;
using ErpCore.IntegrationTests.Sales;
using ErpCore.SharedKernel;

namespace ErpCore.IntegrationTests.Reporting;

/// <summary>
/// A stock movement belongs to the company's day it happened on (GH #53), which is the day the ledger posts it: a receipt at 23:59 is
/// in one day's stock and one at 00:01 the next in the other's. The host's clock is set to 23:59 in Warsaw today and moved two minutes, so the assertion is
/// the calendar rule itself and not the wall clock of the run. The date is today rather than a past one because the browser's cookie jar
/// checks a cookie's expiry against the real clock, and a session dated last January would already be expired.
/// </summary>
public sealed class ReportingStockDateTests(PostgresFixture postgres) : IAsyncLifetime, IClassFixture<PostgresFixture>
{
    /// <summary>
    /// The company's today, not the UTC date: that one is yesterday in Warsaw after midnight, and a host clock an hour behind the real
    /// one hands out cookies that are already expired.
    /// </summary>
    private readonly DateOnly _boundary = CompanyTime.Today(DateTimeOffset.UtcNow, "Europe/Warsaw");

    private BffHarness _host = null!;

    private SalesHarness _sales = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _host = new BffHarness(
            postgres,
            now: CompanyTime.StartOfDayUtc(_boundary.AddDays(1), "Europe/Warsaw").AddMinutes(-1));
        await _host.InitializeAsync();
        _sales = SalesHarness.OnHost(_host, "stock-date");
        await _sales.InitializeAsync();
    }

    public async ValueTask DisposeAsync()
    {
        await _sales.DisposeAsync();
        await _host.DisposeAsync();
    }

    [Fact]
    public async Task A_receipt_at_2359_company_time_belongs_to_that_day_and_one_two_minutes_later_to_the_next()
    {
        var warehouse = await _sales.CreateWarehouseAsync();
        var product = await _sales.CreateProductAsync("P-1");

        await _sales.TrackedAsync(() => _sales.ReceiveAsync(warehouse, product, 10m, 1.00m, _sales.Today));
        _host.Clock.Advance(TimeSpan.FromMinutes(2));
        await _sales.TrackedAsync(() => _sales.ReceiveAsync(warehouse, product, 5m, 1.30m, _sales.Today));

        var january = await ReadAsync($"/api/reporting/stock?asOf={_boundary:yyyy-MM-dd}");
        var januaryRow = Assert.Single(january.GetProperty("rows").EnumerateArray());
        Assert.Equal(10m, Amount(januaryRow, "quantity"));
        Assert.Equal(10.00m, Amount(januaryRow, "value"));

        var february = await ReadAsync($"/api/reporting/stock?asOf={_boundary.AddDays(1):yyyy-MM-dd}");
        var februaryRow = Assert.Single(february.GetProperty("rows").EnumerateArray());
        Assert.Equal(15m, Amount(februaryRow, "quantity"));
        Assert.Equal(16.50m, Amount(februaryRow, "value"));
    }

    [Fact]
    public async Task The_warehouse_breakdown_splits_one_product_over_two_warehouses_and_keeps_the_grand_total()
    {
        var main = await _sales.CreateWarehouseAsync("MAIN");
        var branch = await _sales.CreateWarehouseAsync("BRANCH");
        var product = await _sales.CreateProductAsync("P-1");
        await _sales.TrackedAsync(() => _sales.ReceiveAsync(main, product, 10m, 1.10m, _sales.Today));
        await _sales.TrackedAsync(() => _sales.ReceiveAsync(branch, product, 3m, 2.05m, _sales.Today));

        var day = $"asOf={_boundary:yyyy-MM-dd}";
        var flat = await ReadAsync($"/api/reporting/stock?{day}");
        var split = await ReadAsync($"/api/reporting/stock?{day}&groupBy=warehouse");

        var single = Assert.Single(flat.GetProperty("rows").EnumerateArray());
        var rows = split.GetProperty("rows").EnumerateArray().ToList();
        Assert.Equal(2, rows.Count);
        Assert.Equal(Amount(single, "quantity"), rows.Sum(row => Amount(row, "quantity")));
        Assert.Equal(Amount(single, "value"), rows.Sum(row => Amount(row, "value")));
        Assert.Contains(rows, row => row.GetProperty("warehouseName").GetString() == "Warehouse BRANCH" && Amount(row, "value") == 6.15m);
        Assert.Equal(Amount(flat, "totalValue"), Amount(split, "totalValue"));
        Assert.Equal(17.15m, Amount(split, "totalValue"));
        Assert.Equal(flat.GetProperty("reconciliation").GetRawText(), split.GetProperty("reconciliation").GetRawText());
        Assert.Equal("warehouse", split.GetProperty("groupBy").GetString());
        Assert.Equal(2, split.GetProperty("groups").GetArrayLength());

        // Paged by one row, and the whole report in one answer when it is asked for.
        var page = await ReadAsync($"/api/reporting/stock?{day}&groupBy=warehouse&limit=1");
        Assert.Single(page.GetProperty("rows").EnumerateArray());
        var whole = await ReadAsync($"/api/reporting/stock?{day}&groupBy=warehouse&limit=1&all=true");
        Assert.Equal(2, whole.GetProperty("rows").GetArrayLength());
        Assert.Equal(JsonValueKind.Null, whole.GetProperty("nextCursor").ValueKind);

        var byProduct = await ReadAsync($"/api/reporting/stock?{day}&groupBy=product&warehouseId={branch}");
        var group = Assert.Single(byProduct.GetProperty("groups").EnumerateArray());
        Assert.Equal(3m, Amount(group, "quantity"));
        Assert.Equal(6.15m, Amount(byProduct, "totalValue"));

        // The export follows the same grouping and filter: a Warehouse column, only the chosen warehouse, its total. Today's report
        // also carries Reserved and Free, after Value.
        var export = await _sales.Client.GetAsync($"/api/reporting/stock/export?{day}&groupBy=warehouse&warehouseId={branch}&format=csv", Ct);
        Assert.Equal(System.Net.HttpStatusCode.OK, export.StatusCode);
        var csv = System.Text.Encoding.UTF8.GetString((await export.Content.ReadAsByteArrayAsync(Ct))[3..]);
        var lines = csv.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        Assert.Equal("Warehouse,Product,Quantity,Unit,Value,Reserved,Free", lines[0]);
        Assert.Contains(lines, line => line.StartsWith("Warehouse BRANCH,", StringComparison.Ordinal) && line.Contains(",6.15,", StringComparison.Ordinal));
        Assert.DoesNotContain("Warehouse MAIN", csv, StringComparison.Ordinal);
        Assert.StartsWith("Total,", lines[^1], StringComparison.Ordinal);
        Assert.Contains(",6.15,", lines[^1], StringComparison.Ordinal);

        // A past date reads as of that date: nothing had been received the day before.
        var before = await ReadAsync($"/api/reporting/stock?asOf={_boundary.AddDays(-1):yyyy-MM-dd}&groupBy=warehouse");
        Assert.Empty(before.GetProperty("rows").EnumerateArray());
        Assert.Empty(before.GetProperty("groups").EnumerateArray());

        var bad = await _sales.Client.GetAsync($"/api/reporting/stock?{day}&groupBy=shelf", Ct);
        Assert.Equal(System.Net.HttpStatusCode.BadRequest, bad.StatusCode);
    }

    private async Task<JsonElement> ReadAsync(string path)
    {
        var response = await _sales.Client.GetAsync(path, Ct);
        Assert.True(response.IsSuccessStatusCode, $"{path} answered {(int)response.StatusCode}: {await response.Content.ReadAsStringAsync(Ct)}");
        return await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
    }

    private static decimal Amount(JsonElement element, string name) =>
        decimal.Parse(element.GetProperty(name).GetString()!, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture);
}
