using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ErpCore.IntegrationTests.Auth;
using ErpCore.IntegrationTests.Sales;

namespace ErpCore.IntegrationTests.Inventory;

/// <summary>
/// The document GET /api/inventory/movements names on each movement (decision 210): its kind, id and number. Real documents of every
/// kind that moves goods are posted; an invoice or credit note number goes only to who may read sales.
/// </summary>
public sealed class MovementDocumentTests(PostgresFixture postgres, SharedHost host) : IAsyncLifetime, IClassFixture<SharedHost>, IClassFixture<PostgresFixture>
{
    private SalesHarness _sales = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _sales = SalesHarness.OnHost(await host.EnsureStartedAsync(postgres), "move-docs");
        await _sales.InitializeAsync();
    }

    public async ValueTask DisposeAsync() => await _sales.DisposeAsync();

    [Fact]
    public async Task Each_movement_names_its_document_and_a_sale_only_to_who_reads_sales()
    {
        var warehouse = await _sales.CreateWarehouseAsync();
        var target = await _sales.CreateWarehouseAsync("SECOND");
        var customer = await _sales.CreateCustomerAsync();
        var product = await _sales.CreateProductAsync();

        var receipt = await StockAsync("receipts", new { warehouseId = warehouse, documentDate = "2026-01-01", lines = new[] { new { productId = product, quantity = "10", unitCost = "10" } } });
        var cancelled = await StockAsync("receipts", new { warehouseId = warehouse, documentDate = "2026-01-01", lines = new[] { new { productId = product, quantity = "2", unitCost = "10" } } });
        await OkAsync(await _sales.PostJsonAsync($"/api/inventory/receipts/{cancelled}/cancel", new { reason = "Entered twice" }));
        var issue = await StockAsync("issues", new { warehouseId = warehouse, lines = new[] { new { productId = product, quantity = "1" } } });
        var transfer = await StockAsync("transfers", new { warehouseId = warehouse, targetWarehouseId = target, lines = new[] { new { productId = product, quantity = "1" } } });

        var invoice = await PostSaleAsync(await _sales.DraftAsync(customer, warehouse, product, 3m, 20.00m));
        var line = invoice.GetProperty("lines").EnumerateArray().Single().GetProperty("id").GetGuid();
        var invoiceId = invoice.GetProperty("id").GetGuid();
        var created = await _sales.PostJsonAsync(
            $"/api/sales/invoices/{invoiceId}/credit-notes",
            new { issueDate = "2026-11-28", lines = new[] { new { invoiceLineId = line, quantity = "1" } } });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var note = await PostSaleAsync((await created.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid());
        var noteId = note.GetProperty("id").GetGuid();

        // 10 received, 1 issued, 1 moved away, 3 sold and 1 back: 6 are left, and the count finds 5.
        var counted = await _sales.PostJsonAsync("/api/inventory/counts", new { warehouseId = warehouse, lines = new[] { new { productId = product, countedQuantity = "5" } } });
        Assert.Equal(HttpStatusCode.Created, counted.StatusCode);
        var count = (await counted.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();
        await OkAsync(await _sales.PostJsonAsync($"/api/inventory/counts/{count}/post", new { }));

        string[] stock =
        [
            Row("receipt", receipt, await NumberAsync($"/api/inventory/documents/{receipt}"), 10),
            Row("receipt", cancelled, await NumberAsync($"/api/inventory/documents/{cancelled}"), 2),
            Row("receipt", cancelled, await NumberAsync($"/api/inventory/documents/{cancelled}"), -2),
            Row("issue", issue, await NumberAsync($"/api/inventory/documents/{issue}"), -1),
            Row("transfer", transfer, await NumberAsync($"/api/inventory/documents/{transfer}"), -1),
            Row("transfer", transfer, await NumberAsync($"/api/inventory/documents/{transfer}"), 1),
            Row("count", count, await NumberAsync($"/api/inventory/counts/{count}"), -1),
        ];
        string[] sales =
        [
            Row("invoice", invoiceId, invoice.GetProperty("number").GetString()!, -3),
            Row("credit_note", noteId, note.GetProperty("number").GetString()!, 1),
        ];

        Assert.Equal(Sorted([.. stock, .. sales]), await MovementsAsync(_sales.Client, product));

        // Who reads stock and not sales sees the same movements, the two of the sale without a document.
        var reader = await MemberWithAsync("inventory.read");
        Assert.Equal(Sorted([.. stock, "-3", "1"]), await MovementsAsync(reader, product));
    }

    private static string Row(string kind, Guid id, string number, int quantity) =>
        $"{quantity.ToString(CultureInfo.InvariantCulture)} {kind} {id} {number}";

    private static string[] Sorted(string[] rows) => [.. rows.Order(StringComparer.Ordinal)];

    private static async Task<string[]> MovementsAsync(HttpClient browser, Guid product)
    {
        var response = await browser.GetAsync($"/api/inventory/movements?productId={product}", Ct);
        Assert.True(response.StatusCode == HttpStatusCode.OK, await response.Content.ReadAsStringAsync(Ct));
        var page = await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
        return Sorted([.. page.GetProperty("items").EnumerateArray().Select(movement =>
        {
            var quantity = ((int)SalesHarness.Amount(movement.GetProperty("quantity"))).ToString(CultureInfo.InvariantCulture);
            return movement.TryGetProperty("document", out var document)
                ? $"{quantity} {document.GetProperty("kind").GetString()} {document.GetProperty("id").GetGuid()} {document.GetProperty("number").GetString()}"
                : quantity;
        })]);
    }

    private async Task<Guid> StockAsync(string kind, object body)
    {
        var response = await _sales.PostJsonAsync($"/api/inventory/{kind}", body);
        var text = await response.Content.ReadAsStringAsync(Ct);
        Assert.True(response.StatusCode == HttpStatusCode.Created, $"{kind}: {(int)response.StatusCode} {text}");
        return BffHarness.Json(text).GetProperty("documentId").GetGuid();
    }

    private async Task<string> NumberAsync(string path) =>
        (await _sales.Client.GetFromJsonAsync<JsonElement>(path, Ct)).GetProperty("number").GetString()!;

    private async Task<JsonElement> PostSaleAsync(Guid id)
    {
        JsonElement posted = default;
        await _sales.TrackedAsync(async () => posted = await _sales.PostAndReadAsync(id));
        return posted;
    }

    private static async Task OkAsync(HttpResponseMessage response) =>
        Assert.True(response.IsSuccessStatusCode, $"{(int)response.StatusCode} {await response.Content.ReadAsStringAsync(Ct)}");

    /// <summary>A member of the company whose one role holds just these permissions.</summary>
    private async Task<HttpClient> MemberWithAsync(params string[] permissions)
    {
        var role = $"r-{Guid.NewGuid():N}";
        await using (var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct))
        {
            await TestDatabase.ExecuteAsync(owner, $"INSERT INTO identity.tenant_roles (id, tenant_id, name) VALUES (gen_random_uuid(), '{_sales.Tenant.Value}', '{role}')", Ct);
            foreach (var permission in permissions)
            {
                await TestDatabase.ExecuteAsync(
                    owner,
                    $"INSERT INTO identity.tenant_role_permissions (role_id, permission, tenant_id) SELECT id, '{permission}', tenant_id FROM identity.tenant_roles WHERE name = '{role}'",
                    Ct);
            }
        }

        var email = $"move-docs-{Guid.NewGuid():N}@example.com";
        Assert.Equal(HttpStatusCode.Created, (await BffHarness.InviteAsync(_sales.Client, email, [role])).StatusCode);
        await _sales.Handler.AcceptInvitationAsync(_sales.Client, email);
        var browser = _sales.Handler.NewBrowser();
        await BffHarness.LoginAsync(browser, email);
        return browser;
    }
}
