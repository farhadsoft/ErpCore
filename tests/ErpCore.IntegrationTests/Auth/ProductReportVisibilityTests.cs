using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ClosedXML.Excel;

namespace ErpCore.IntegrationTests.Auth;

/// <summary>
/// Who may see what sold goods cost (ERPCO-601): Income by product and its files only with <c>inventory.cost.read</c>, and Sales by
/// product carries no cost for anybody without it, in no answer and no file.
/// </summary>
public sealed class ProductReportVisibilityTests(PostgresFixture postgres, PermissionMatrixTests.SharedHost host)
    : IAsyncLifetime, IClassFixture<PermissionMatrixTests.SharedHost>, IClassFixture<PostgresFixture>
{
    private const string Period = "from=2026-10-01&to=2026-10-31";

    /// <summary>3 pieces received at 7.3137: a figure that is nowhere else in the answers.</summary>
    private const string Figure = "21.94";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private HttpClient Admin => host.Harness.Client;

    public async ValueTask InitializeAsync()
    {
        await host.EnsureStartedAsync(postgres);
        // Posting a Polish invoice needs the seller's tax id, which the shared company is signed up without.
        var profile = await BffHarness.PutJsonAsync(
            Admin,
            "/api/identity/company",
            new { name = "Acme", taxId = "1111111111", addressLine1 = "ul. Prosta 1", city = "Warszawa" });
        Assert.Equal(HttpStatusCode.NoContent, profile.StatusCode);
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    [Fact]
    public async Task A_cost_is_shown_only_with_the_cost_right_and_a_file_only_with_the_export_right()
    {
        var product = await SoldAsync();
        var full = await Admin.GetStringAsync($"/api/reporting/income-by-product?{Period}", Ct);
        Assert.Contains(Figure, full, StringComparison.Ordinal);
        Assert.Contains(Figure, await Admin.GetStringAsync($"/api/reporting/income-by-product/export?{Period}&format=csv", Ct), StringComparison.Ordinal);

        var seller = await host.MemberWithAllButAsync("inventory.cost.read");
        string[] income = [$"income-by-product?{Period}", $"income-by-product/export?{Period}&format=csv", $"income-by-product/export?{Period}&format=xlsx"];
        foreach (var path in income.Concat([$"income-by-product?{Period}&priceListId={Guid.NewGuid()}"]))
        {
            using var refused = await seller.Browser.GetAsync($"/api/reporting/{path}", Ct);
            Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
            // Refused at the route, before the report is even asked; the report's own check says reporting.cost_denied.
            var body = await refused.Content.ReadAsStringAsync(Ct);
            Assert.DoesNotContain("reporting.cost_denied", body, StringComparison.Ordinal);
            Assert.DoesNotContain(Figure, body, StringComparison.Ordinal);
        }

        // The seller still sees what was sold.
        var screen = await seller.Browser.GetStringAsync($"/api/reporting/sales-by-product?{Period}", Ct);
        var file = await seller.Browser.GetStringAsync($"/api/reporting/sales-by-product/export?{Period}&format=csv", Ct);
        using var stream = new MemoryStream(await seller.Browser.GetByteArrayAsync($"/api/reporting/sales-by-product/export?{Period}&format=xlsx", Ct));
        using var workbook = new XLWorkbook(stream);
        var sheet = string.Join('|', workbook.Worksheet(1).CellsUsed().Select(cell => cell.GetFormattedString()));
        foreach (var answer in new[] { screen, file, sheet })
        {
            Assert.Contains(product, answer, StringComparison.Ordinal);
            Assert.DoesNotContain(Figure, answer, StringComparison.Ordinal);
            Assert.DoesNotContain("7.31", answer, StringComparison.Ordinal);
            Assert.DoesNotContain("cost", answer, StringComparison.OrdinalIgnoreCase);
        }

        // The Sales starter role reads the report and downloads nothing.
        var sales = host.StarterMembers["Sales"];
        Assert.Equal(HttpStatusCode.OK, (await sales.Browser.GetAsync($"/api/reporting/sales-by-product?{Period}", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await sales.Browser.GetAsync($"/api/reporting/sales-by-product/export?{Period}&format=csv", Ct)).StatusCode);
    }

    /// <summary>Sells the 3 pieces for 90.00 on 5 October and gives the product's code.</summary>
    private async Task<string> SoldAsync()
    {
        var code = $"P{Guid.NewGuid():N}"[..12];
        var warehouse = await CreatedAsync("/api/inventory/warehouses", new { code = $"W{code[..8]}", name = code, isActive = true });
        var customer = await CreatedAsync(
            "/api/metadata/records/customer", new { data = new { name = "Acme", kind = "legal", country = "PL", taxId = "1111111111" } });
        var product = await CreatedAsync(
            "/api/metadata/records/product",
            new { data = new { code, name = "Widget", kind = "goods", unit = "C62", vatRate = "23", isActive = true } });
        await CreatedAsync(
            "/api/inventory/receipts",
            new { warehouseId = warehouse, documentDate = "2026-01-01", lines = new[] { new { productId = product, quantity = "3", unitCost = "7.3137" } } },
            "documentId");
        var invoice = await CreatedAsync(
            "/api/sales/invoices",
            new
            {
                customerId = customer,
                issueDate = "2026-10-05",
                warehouseId = warehouse,
                lines = new[] { new { productId = product, quantity = "3", unitPrice = "30", discountPercent = "0" } },
            });
        Assert.Equal(HttpStatusCode.OK, (await BffHarness.PostJsonAsync(Admin, $"/api/sales/invoices/{invoice}/post", new { })).StatusCode);
        return code;
    }

    private async Task<Guid> CreatedAsync(string path, object body, string id = "id")
    {
        var response = await BffHarness.PostJsonAsync(Admin, path, body);
        Assert.True(response.StatusCode == HttpStatusCode.Created, $"{path}: {await response.Content.ReadAsStringAsync(Ct)}");
        return (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty(id).GetGuid();
    }
}
