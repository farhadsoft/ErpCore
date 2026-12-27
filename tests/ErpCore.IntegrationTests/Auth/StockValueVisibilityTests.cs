using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ClosedXML.Excel;

namespace ErpCore.IntegrationTests.Auth;

/// <summary>
/// The value of the stock is a cost (GH #1036): the stock report, its downloads and the dashboard give it only with
/// <c>inventory.cost.read</c>. A member with <c>reporting.stock</c> and not that right still gets an answer, with the quantities.
/// Both sides are asserted, so a value lost for everybody fails too.
/// </summary>
public sealed class StockValueVisibilityTests(PostgresFixture postgres, PermissionMatrixTests.SharedHost host)
    : IAsyncLifetime, IClassFixture<PermissionMatrixTests.SharedHost>, IClassFixture<PostgresFixture>
{
    private const string CostRead = "inventory.cost.read";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private HttpClient Admin => host.Harness.Client;

    public async ValueTask InitializeAsync() => await host.EnsureStartedAsync(postgres);

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    [Theory]
    [InlineData("")]
    [InlineData("&groupBy=warehouse")]
    [InlineData("&groupBy=product")]
    public async Task The_stock_report_gives_the_value_only_with_the_cost_right(string grouping)
    {
        var warehouse = await StockedAsync();
        var member = await host.MemberWithAllButAsync(CostRead);
        var path = $"/api/reporting/stock?warehouseId={warehouse}{grouping}";

        var full = await JsonAsync(Admin, path);
        Assert.Equal("21.94", full.GetProperty("totalValue").GetString());
        Assert.Equal("21.94", Assert.Single(full.GetProperty("rows").EnumerateArray()).GetProperty("value").GetString());
        Assert.Equal(JsonValueKind.Object, full.GetProperty("reconciliation").ValueKind);

        const string check = "/api/reporting/stock/reconciliation";
        Assert.Equal(JsonValueKind.Object, (await JsonAsync(Admin, check)).GetProperty("reconciliation").ValueKind);
        var bareCheck = await JsonAsync(member.Browser, check);
        Assert.Equal(["asOf", "reconciliation"], bareCheck.EnumerateObject().Select(field => field.Name));
        Assert.True(NoFigure(bareCheck, "reconciliation"), $"check: {bareCheck}");

        var plain = await JsonAsync(member.Browser, path);
        Assert.True(NoFigure(plain, "totalValue"), $"total: {plain}");
        Assert.True(NoFigure(plain, "reconciliation"), $"reconciliation: {plain}");
        var row = Assert.Single(plain.GetProperty("rows").EnumerateArray());
        Assert.True(NoFigure(row, "value"), $"row: {plain}");
        Assert.Equal(3m, Number(row, "quantity"));
        Assert.Equal(3m, Number(plain, "totalQuantity"));
        if (grouping.Length > 0)
        {
            Assert.Equal("21.94", Assert.Single(full.GetProperty("groups").EnumerateArray()).GetProperty("value").GetString());
            var group = Assert.Single(plain.GetProperty("groups").EnumerateArray());
            Assert.True(NoFigure(group, "value"), $"group: {plain}");
            Assert.Equal(3m, Number(group, "quantity"));
        }
    }

    [Fact]
    public async Task The_stock_export_has_the_value_column_only_with_the_cost_right()
    {
        var warehouse = await StockedAsync();
        var member = await host.MemberWithAllButAsync(CostRead);
        var path = $"/api/reporting/stock/export?warehouseId={warehouse}&groupBy=warehouse&format=";

        var full = await CsvAsync(Admin, path);
        Assert.Contains("Value", full[0].Split(','));
        Assert.All(full[1..], line => Assert.Contains("21.94", line, StringComparison.Ordinal));

        var plain = await CsvAsync(member.Browser, path);
        Assert.Equal(["Warehouse", "Product", "Quantity", "Unit", "Reserved", "Free"], plain[0].Split(','));
        Assert.Equal(3, plain.Length);
        Assert.All(plain[1..], line =>
        {
            Assert.Equal(6, line.Split(',').Length);
            Assert.Equal(3m, decimal.Parse(line.Split(',')[2], System.Globalization.CultureInfo.InvariantCulture));
            Assert.DoesNotContain("21.94", line, StringComparison.Ordinal);
        });

        using var file = new MemoryStream(await member.Browser.GetByteArrayAsync($"{path}xlsx", Ct));
        using var workbook = new XLWorkbook(file);
        var header = workbook.Worksheet(1).Row(1).CellsUsed().Select(cell => cell.GetString()).ToList();
        Assert.Equal(["Warehouse", "Product", "Quantity", "Unit", "Reserved", "Free"], header);
    }

    [Fact]
    public async Task The_dashboard_gives_the_stock_value_only_with_the_cost_right()
    {
        await StockedAsync();
        var member = await host.MemberWithAllButAsync(CostRead);

        var full = (await JsonAsync(Admin, "/api/reporting/dashboard")).GetProperty("stock");
        Assert.True(Number(full, "value") >= 21.94m, full.ToString());

        var answer = await JsonAsync(member.Browser, "/api/reporting/dashboard");
        var plain = answer.GetProperty("stock");
        Assert.True(NoFigure(plain, "value"), plain.ToString());
        Assert.Equal(full.GetProperty("outOfStockProducts").GetInt32(), plain.GetProperty("outOfStockProducts").GetInt32());

        // The other cards are no cost and stay.
        Assert.Equal(JsonValueKind.Object, answer.GetProperty("sales").ValueKind);
        Assert.Equal(JsonValueKind.Object, answer.GetProperty("receivables").ValueKind);
    }

    /// <summary>Absent or null, never zero.</summary>
    private static bool NoFigure(JsonElement holder, string name) =>
        !holder.TryGetProperty(name, out var value) || value.ValueKind == JsonValueKind.Null;

    private static decimal Number(JsonElement holder, string name) =>
        decimal.Parse(holder.GetProperty(name).GetString()!, System.Globalization.CultureInfo.InvariantCulture);

    private static async Task<JsonElement> JsonAsync(HttpClient browser, string path)
    {
        using var response = await browser.GetAsync(path, Ct);
        Assert.True(response.StatusCode == HttpStatusCode.OK, $"{path}: {(int)response.StatusCode}");
        return await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
    }

    private static async Task<string[]> CsvAsync(HttpClient browser, string path) =>
        (await browser.GetStringAsync($"{path}csv", Ct)).TrimStart('\uFEFF').Trim().Split('\n', StringSplitOptions.TrimEntries);

    /// <summary>A warehouse of its own holding 3 pieces of a new product, received at 7.3137: a value of 21.94.</summary>
    private async Task<Guid> StockedAsync()
    {
        var code = $"W{Guid.NewGuid():N}"[..12];
        var warehouse = await CreatedAsync("/api/inventory/warehouses", new { code, name = code, isActive = true }, "id");
        var data = new Dictionary<string, object?>
        {
            ["code"] = $"P{Guid.NewGuid():N}"[..12],
            ["name"] = "Widget",
            ["kind"] = "goods",
            ["unit"] = "C62",
            ["vatRate"] = "23",
            ["isActive"] = true,
        };
        var product = await CreatedAsync("/api/metadata/records/product", new { data }, "id");
        await CreatedAsync(
            "/api/inventory/receipts",
            new { warehouseId = warehouse, lines = new[] { new { productId = product, quantity = "3", unitCost = "7.3137" } } },
            "documentId");
        return warehouse;
    }

    private async Task<Guid> CreatedAsync(string path, object body, string id)
    {
        var response = await BffHarness.PostJsonAsync(Admin, path, body);
        Assert.True(response.StatusCode == HttpStatusCode.Created, $"{path}: {(int)response.StatusCode}");
        return (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty(id).GetGuid();
    }
}
