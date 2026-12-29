using System.IO.Compression;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace ErpCore.IntegrationTests.Auth;

/// <summary>
/// A cost is shown only with <c>inventory.cost.read</c> (ERPCO-398): one table of the places that answer a cost, read by members
/// who hold the permission and by members who do not. Without it a cost, and anything that says something about one, is left out.
/// Both sides are asserted, so an answer that lost its cost for everybody fails too. Each test reports every place at once.
///
/// Not in the table: the ledger screens, which <c>ledger.read</c> opens with their amounts, costs included (by decision).
/// </summary>
public sealed partial class CostVisibilityTests(PostgresFixture postgres, PermissionMatrixTests.SharedHost host)
    : IAsyncLifetime, IClassFixture<PermissionMatrixTests.SharedHost>, IClassFixture<PostgresFixture>
{
    private const string CostRead = "inventory.cost.read";

    private const string Export = "reporting.export";

    /// <summary>Field and column names that carry a cost or say something about one.</summary>
    private static readonly string[] CostNames = ["unitCost", "totalCost", "averageCost", "hasZeroCost", "Unit cost", "Total cost"];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private HttpClient Admin => host.Harness.Client;

    public async ValueTask InitializeAsync() => await host.EnsureStartedAsync(postgres);

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    [Fact]
    public async Task Reading_shows_cost_only_with_the_permission()
    {
        // 3 received at 7.3137 (total 21.94) and 1 issued: average 7.315 on the 14.63 that is left.
        var warehouse = await WarehouseAsync();
        var product = await ProductAsync();
        var receipt = await PostedAsync(Admin, "receipts", Body(warehouse, product, "3", "7.3137"));
        var issue = await PostedAsync(Admin, "issues", Body(warehouse, product, "1"));

        var draft = await LocationScopeSetup.CreatedAsync(
            Admin,
            "/api/inventory/documents/drafts",
            new { kind = "receipt", warehouseId = warehouse, lines = new[] { new { productId = product, quantity = "3", unitCost = "7.3137" } } });

        Surface[] surfaces =
        [
            new("drafts", $"/api/inventory/documents/drafts?warehouseId={warehouse}", "\"totalCost\":{\"amount\":\"21.94\""),
            new("draft", $"/api/inventory/documents/drafts/{draft}", "7.3137"),
            new("balance", $"/api/inventory/balances?warehouseId={warehouse}&productId={product}", "7.315"),
            new("movements", $"/api/inventory/movements?productId={product}", "7.3137"),
            new("movements CSV", $"/api/inventory/movements/export?productId={product}&format=csv", "7.3137", Export),
            new("movements XLSX", $"/api/inventory/movements/export?productId={product}&format=xlsx", "7.3137", Export),
            new("document list", $"/api/inventory/documents?warehouseId={warehouse}", "\"hasZeroCost\":false"),
            new("receipt journal", $"/api/inventory/documents?kind=receipt&warehouseId={warehouse}", "\"totalCost\":{\"amount\":\"21.94\""),
            new("receipt", $"/api/inventory/documents/{receipt.GetProperty("documentId").GetGuid()}", "7.3137"),
            new("issue", $"/api/inventory/documents/{issue.GetProperty("documentId").GetGuid()}", "7.31"),
        ];

        Assert.DoesNotContain("ledger.read", host.StarterRoles["Sales"]);
        var allButCost = await host.MemberWithAllButAsync(CostRead);
        (string Who, HttpClient Browser, bool SeesCost, Func<string, bool> Holds)[] callers =
        [
            ("Admin", Admin, true, _ => true),
            Starter("Accountant", seesCost: true),
            Starter("Warehouse", seesCost: true),
            Starter("Sales", seesCost: false),
            ("every permission but cost", allButCost.Browser, false, _ => true),
        ];

        List<string> wrong = [];
        foreach (var (who, browser, seesCost, holds) in callers)
        {
            foreach (var surface in surfaces.Where(surface => surface.Needs is null || holds(surface.Needs)))
            {
                var shown = await ReadAsync(browser, surface);
                if (seesCost && !shown.Contains(surface.CostReaderSees, StringComparison.Ordinal))
                {
                    wrong.Add($"{who}, {surface.Name}: no {surface.CostReaderSees}");
                }
                else if (!seesCost && Leak(shown) is { } leak)
                {
                    wrong.Add($"{who}, {surface.Name}: shows {leak}");
                }
            }
        }

        Assert.True(wrong.Count == 0, string.Join("; ", wrong));
    }

    [Fact]
    public async Task A_posting_answers_cost_only_with_the_permission_and_so_does_its_repeat()
    {
        var allButCost = await host.MemberWithAllButAsync(CostRead);
        List<string> wrong = [];
        foreach (var (who, browser, seesCost) in new[] { ("Admin", Admin, true), ("every permission but cost", allButCost.Browser, false) })
        {
            var warehouse = await WarehouseAsync();
            var target = await WarehouseAsync();
            var product = await ProductAsync();
            (string Kind, object Body)[] postings =
            [
                ("receipts", Body(warehouse, product, "3", "7.3137")),
                ("issues", Body(warehouse, product, "1")),
                ("transfers", Body(warehouse, product, "1", unitCost: null, target)),
            ];

            foreach (var (kind, body) in postings)
            {
                var key = Guid.NewGuid().ToString("N");
                using var first = await PostAsync(browser, kind, body, key);
                using var repeat = await PostAsync(browser, kind, body, key);
                using var unkeyed = await PostAsync(browser, kind, body, key: null);
                Assert.Equal("true", Assert.Single(repeat.Headers.GetValues("Idempotent-Replay")));
                foreach (var (how, response) in new[] { ("first", first), ("repeat", repeat), ("no key", unkeyed) })
                {
                    var shown = await response.Content.ReadAsStringAsync(Ct);
                    Assert.True(response.StatusCode == HttpStatusCode.Created, $"{kind}: {(int)response.StatusCode} {shown}");
                    var leak = Leak(shown);
                    if (seesCost ? leak is null : leak is not null)
                    {
                        wrong.Add($"{who}, {kind}, {how}: {(seesCost ? "no cost" : $"shows {leak}")}");
                    }
                }
            }
        }

        Assert.True(wrong.Count == 0, string.Join("; ", wrong));
    }

    [Fact]
    public async Task A_zero_cost_warning_is_given_only_with_the_permission()
    {
        var allButCost = await host.MemberWithAllButAsync(CostRead);
        List<string> wrong = [];
        foreach (var (who, browser, seesCost) in new[] { ("Admin", Admin, true), ("every permission but cost", allButCost.Browser, false) })
        {
            var warehouse = await WarehouseAsync();
            var product = await ProductAsync();
            foreach (var (kind, body, warning) in new (string, object, string)[]
            {
                ("receipts", Body(warehouse, product, "2", "0"), "unit_cost_zero"),
                ("issues", Body(warehouse, product, "1"), "issue_cost_zero"),
            })
            {
                var posted = await PostedAsync(browser, kind, body);
                var warnings = string.Join(",", posted.GetProperty("warnings").EnumerateArray().Select(w => w.GetString()));
                if (warnings != (seesCost ? warning : string.Empty))
                {
                    wrong.Add($"{who}, {kind}: warnings [{warnings}]");
                }
            }
        }

        Assert.True(wrong.Count == 0, string.Join("; ", wrong));
    }

    private (string Who, HttpClient Browser, bool SeesCost, Func<string, bool> Holds) Starter(string role, bool seesCost) =>
        (role, host.StarterMembers[role].Browser, seesCost, host.StarterRoles[role].Contains);

    /// <summary>What the caller is shown: the body, or for XLSX the text of every part of the workbook.</summary>
    private static async Task<string> ReadAsync(HttpClient browser, Surface surface)
    {
        using var response = await browser.GetAsync(surface.Path, Ct);
        Assert.True(response.StatusCode == HttpStatusCode.OK, $"{surface.Name}: {(int)response.StatusCode}");
        if (!surface.Path.EndsWith("format=xlsx", StringComparison.Ordinal))
        {
            return await response.Content.ReadAsStringAsync(Ct);
        }

        using var archive = new ZipArchive(await response.Content.ReadAsStreamAsync(Ct), ZipArchiveMode.Read);
        List<string> parts = [];
        foreach (var entry in archive.Entries)
        {
            using var reader = new StreamReader(await entry.OpenAsync(Ct));
            parts.Add(await reader.ReadToEndAsync(Ct));
        }

        return string.Join('\n', parts);
    }

    /// <summary>The first cost the text shows, by name or by one of this class's amounts, or null. Times of day are not amounts.</summary>
    private static string? Leak(string shown) =>
        CostNames.FirstOrDefault(name => shown.Contains(name, StringComparison.Ordinal))
        ?? (CostAmount().Match(TimeOfDay().Replace(shown, string.Empty)) is { Success: true } amount ? amount.Value : null);

    [GeneratedRegex(@"(?<![\d.])(7\.3137|7\.315|7\.31|21\.94|14\.63)(?!\d)")]
    private static partial Regex CostAmount();

    [GeneratedRegex(@"\d{2}:\d{2}:\d{2}(\.\d+)?")]
    private static partial Regex TimeOfDay();

    private static object Body(Guid warehouse, Guid product, string quantity, string? unitCost = null, Guid? target = null) =>
        new { warehouseId = warehouse, targetWarehouseId = target, lines = new[] { new { productId = product, quantity, unitCost } } };

    private static async Task<HttpResponseMessage> PostAsync(HttpClient browser, string kind, object body, string? key)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, $"/api/inventory/{kind}") { Content = JsonContent.Create(body) };
        request.Headers.Add("X-XSRF-TOKEN", await BffHarness.XsrfTokenAsync(browser));
        if (key is not null)
        {
            request.Headers.Add("Idempotency-Key", key);
        }

        return await browser.SendAsync(request, Ct);
    }

    private static async Task<JsonElement> PostedAsync(HttpClient browser, string kind, object body)
    {
        using var response = await PostAsync(browser, kind, body, key: null);
        Assert.True(response.StatusCode == HttpStatusCode.Created, $"{kind}: {(int)response.StatusCode}");
        return await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
    }

    private async Task<Guid> WarehouseAsync()
    {
        var code = $"W{Guid.NewGuid():N}"[..12];
        return await CreatedAsync("/api/inventory/warehouses", new { code, name = code, isActive = true });
    }

    private async Task<Guid> ProductAsync()
    {
        var data = new Dictionary<string, object?>
        {
            ["code"] = $"P{Guid.NewGuid():N}"[..12],
            ["name"] = "Widget",
            ["kind"] = "goods",
            ["unit"] = "C62",
            ["vatRate"] = "23",
            ["isActive"] = true,
        };
        return await CreatedAsync("/api/metadata/records/product", new { data });
    }

    private async Task<Guid> CreatedAsync(string path, object body)
    {
        var response = await BffHarness.PostJsonAsync(Admin, path, body);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();
    }

    private sealed record Surface(string Name, string Path, string CostReaderSees, string? Needs = null);
}
