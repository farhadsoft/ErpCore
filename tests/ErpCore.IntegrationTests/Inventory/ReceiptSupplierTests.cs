using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ErpCore.Infrastructure.Tenancy;
using ErpCore.IntegrationTests.Auth;
using ErpCore.IntegrationTests.Sales;
using ErpCore.Modules.Inventory.Contracts;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace ErpCore.IntegrationTests.Inventory;

/// <summary>
/// A goods receipt keeps who the goods came from, the number on their paper and a comment; an issue keeps a comment (GH #81, plan money
/// out PR 1). The supplier must be the company's own, active and marked as a supplier; a receipt without one still posts, and the journal
/// entry is the same either way. The host is shared by the class; every Fact opens its own company.
/// </summary>
public sealed class ReceiptSupplierTests(PostgresFixture postgres, SharedHost host) : IAsyncLifetime, IClassFixture<SharedHost>, IClassFixture<PostgresFixture>
{
    private const string Receipts = "/api/inventory/receipts";

    private const string Issues = "/api/inventory/issues";

    private BffHarness _harness = null!;

    private SalesHarness _company = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _harness = await host.EnsureStartedAsync(postgres);
        _company = SalesHarness.OnHost(_harness, "supplier");
        await _company.InitializeAsync();
    }

    public async ValueTask DisposeAsync() => await _company.DisposeAsync();

    [Fact]
    public async Task A_receipt_keeps_its_supplier_their_number_and_the_comment()
    {
        var (warehouse, product) = await ReadyAsync();
        var supplier = await PartyAsync(_company.Client, "supplier", "Alfa MMC");

        var id = await PostedAsync(await ReceiveAsync(warehouse, product, supplier, "  QA-15/7 ", " two boxes "));

        var document = await DocumentAsync(_company.Client, id);
        Assert.Equal("Alfa MMC", document.GetProperty("supplierName").GetString());
        Assert.Equal("QA-15/7", document.GetProperty("supplierDocumentNumber").GetString());
        Assert.Equal("two boxes", document.GetProperty("comment").GetString());

        // By name only: the id would lead to the contact, which has a right of its own.
        Assert.False(document.TryGetProperty("supplierId", out _));
        Assert.Equal([$"{supplier}"], await RowsAsync($"SELECT supplier_id::text FROM inventory.stock_documents WHERE id = '{id}'"));
    }

    [Fact]
    public async Task A_receipt_without_a_supplier_still_posts()
    {
        var (warehouse, product) = await ReadyAsync();

        var id = await PostedAsync(await ReceiveAsync(warehouse, product, number: " ", comment: ""));

        var document = await DocumentAsync(_company.Client, id);
        Assert.Equal(JsonValueKind.Null, document.GetProperty("supplierName").ValueKind);
        Assert.Equal(JsonValueKind.Null, document.GetProperty("supplierDocumentNumber").ValueKind);
        Assert.Equal(JsonValueKind.Null, document.GetProperty("comment").ValueKind);
    }

    [Fact]
    public async Task A_customer_an_inactive_supplier_and_another_companys_supplier_are_refused()
    {
        var (warehouse, product) = await ReadyAsync();
        var customer = await PartyAsync(_company.Client, "customer", "Only a customer");
        var inactive = await PartyAsync(_company.Client, "supplier", "Closed MMC");
        await using (var owner = await OwnerAsync())
        {
            await TestDatabase.ExecuteAsync(owner, $"UPDATE parties.parties SET is_active = false WHERE id = '{inactive}'", Ct);
        }

        await using var other = SalesHarness.OnHost(_harness, "supplier-other");
        await other.InitializeAsync();
        var theirs = await PartyAsync(other.Client, "supplier", "Theirs MMC");

        await AssertRefusedAsync(await ReceiveAsync(warehouse, product, customer), HttpStatusCode.BadRequest, "inventory.not_a_supplier", "/supplierId");
        await AssertRefusedAsync(await ReceiveAsync(warehouse, product, inactive), HttpStatusCode.Conflict, "inventory.supplier_inactive", "/supplierId");
        await AssertRefusedAsync(await ReceiveAsync(warehouse, product, theirs), HttpStatusCode.BadRequest, "inventory.supplier_unknown", "/supplierId");
        Assert.Empty(await RowsAsync($"SELECT id::text FROM inventory.stock_documents WHERE tenant_id = '{_company.Tenant.Value}'"));
        Assert.Equal(0m, await _company.StockAsync(warehouse, product));
    }

    [Fact]
    public async Task An_issue_keeps_its_comment_and_refuses_a_supplier()
    {
        var (warehouse, product) = await ReadyAsync();
        await PostedAsync(await ReceiveAsync(warehouse, product));
        var supplier = await PartyAsync(_company.Client, "supplier", "Alfa MMC");
        var lines = new[] { new { productId = product, quantity = "1" } };

        var id = await PostedAsync(await _company.PostJsonAsync(Issues, new { warehouseId = warehouse, lines, comment = "broken box" }));
        Assert.Equal("broken box", (await DocumentAsync(_company.Client, id)).GetProperty("comment").GetString());

        await AssertRefusedAsync(
            await _company.PostJsonAsync(Issues, new { warehouseId = warehouse, lines, supplierId = supplier }),
            HttpStatusCode.BadRequest,
            "inventory.posting_invalid",
            "/supplierId");
        await AssertRefusedAsync(
            await _company.PostJsonAsync(Issues, new { warehouseId = warehouse, lines, supplierDocumentNumber = "QA-1" }),
            HttpStatusCode.BadRequest,
            "inventory.posting_invalid",
            "/supplierDocumentNumber");
    }

    [Fact]
    public async Task A_transfer_refuses_a_comment_instead_of_dropping_it()
    {
        var (warehouse, product) = await ReadyAsync();
        await PostedAsync(await ReceiveAsync(warehouse, product));
        var target = await _company.CreateWarehouseAsync("SHOP");

        await AssertRefusedAsync(
            await _company.PostJsonAsync(
                "/api/inventory/transfers",
                new { warehouseId = warehouse, targetWarehouseId = target, lines = new[] { new { productId = product, quantity = "1" } }, comment = "note" }),
            HttpStatusCode.BadRequest,
            "inventory.posting_invalid",
            "/comment");
    }

    [Theory]
    [InlineData("supplierDocumentNumber", 64)]
    [InlineData("comment", 500)]
    public async Task A_text_longer_than_its_column_is_refused(string field, int max)
    {
        var (warehouse, product) = await ReadyAsync();
        Task<HttpResponseMessage> With(string text) => field == "comment"
            ? ReceiveAsync(warehouse, product, comment: text)
            : ReceiveAsync(warehouse, product, number: text);

        await PostedAsync(await With(new string('x', max)));
        await AssertRefusedAsync(await With(new string('x', max + 1)), HttpStatusCode.BadRequest, "inventory.posting_invalid", $"/{field}");
    }

    [Theory]
    [InlineData("supplierDocumentNumber")]
    [InlineData("comment")]
    public async Task A_text_with_a_control_or_direction_character_is_refused(string field)
    {
        var (warehouse, product) = await ReadyAsync();
        Task<HttpResponseMessage> With(string text) => field == "comment"
            ? ReceiveAsync(warehouse, product, comment: text)
            : ReceiveAsync(warehouse, product, number: text);

        foreach (var hidden in new[] { "\0", "\n", "\u001b", "\u202e", "\u2066", "\u200b", "\u2028" })
        {
            await AssertRefusedAsync(await With($"a{hidden}b"), HttpStatusCode.BadRequest, "inventory.posting_invalid", $"/{field}");
        }

        Assert.Empty(await RowsAsync($"SELECT id::text FROM inventory.stock_documents WHERE tenant_id = '{_company.Tenant.Value}'"));
        await PostedAsync(await With("Qəbz № 7/ə – Їжак"));
    }

    [Fact]
    public async Task A_posted_receipt_keeps_the_name_its_supplier_had_then()
    {
        var (warehouse, product) = await ReadyAsync();
        var supplier = await PartyAsync(_company.Client, "supplier", "Alfa MMC");
        var before = await PostedAsync(await ReceiveAsync(warehouse, product, supplier));
        await using (var owner = await OwnerAsync())
        {
            await TestDatabase.ExecuteAsync(owner, $"UPDATE parties.parties SET name = 'Beta MMC' WHERE id = '{supplier}'", Ct);
        }

        var after = await PostedAsync(await ReceiveAsync(warehouse, product, supplier));

        Assert.Equal("Alfa MMC", (await DocumentAsync(_company.Client, before)).GetProperty("supplierName").GetString());
        Assert.Equal("Beta MMC", (await DocumentAsync(_company.Client, after)).GetProperty("supplierName").GetString());
    }

    [Fact]
    public async Task The_journal_entry_is_the_same_with_and_without_a_supplier()
    {
        var (warehouse, product) = await ReadyAsync();
        var supplier = await PartyAsync(_company.Client, "supplier", "Alfa MMC");

        await _company.TrackedAsync(async () => await PostedAsync(await ReceiveAsync(warehouse, product)));
        var without = await LedgerLinesAsync();
        await _company.TrackedAsync(async () => await PostedAsync(await ReceiveAsync(warehouse, product, supplier, "QA-1", "note")));
        var both = await LedgerLinesAsync();

        Assert.NotEmpty(without);
        Assert.Equal(without.Concat(without).Order(StringComparer.Ordinal), both.Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task A_seller_reads_the_suppliers_name_and_no_cost()
    {
        var (warehouse, product) = await ReadyAsync();
        var supplier = await PartyAsync(_company.Client, "supplier", "Alfa MMC");
        var id = await PostedAsync(await ReceiveAsync(warehouse, product, supplier, "QA-1", "note"));
        var email = $"seller-{Guid.NewGuid():N}@example.com";
        Assert.Equal(HttpStatusCode.Created, (await BffHarness.InviteAsync(_company.Client, email, ["Sales"])).StatusCode);
        await _harness.AcceptInvitationAsync(_company.Client, email);
        using var seller = _harness.NewBrowser();
        await BffHarness.LoginAsync(seller, email);

        var document = await DocumentAsync(seller, id);

        Assert.Equal("Alfa MMC", document.GetProperty("supplierName").GetString());
        Assert.Equal("QA-1", document.GetProperty("supplierDocumentNumber").GetString());
        Assert.Equal("note", document.GetProperty("comment").GetString());
        var line = Assert.Single(document.GetProperty("lines").EnumerateArray());
        foreach (var cost in new[] { "unitCost", "totalCost" })
        {
            Assert.True(!line.TryGetProperty(cost, out var shown) || shown.ValueKind == JsonValueKind.Null, $"{cost} is shown to a seller");
        }

        // The buyer's own reading has them, so the check above is of the right and not of the document.
        var full = Assert.Single((await DocumentAsync(_company.Client, id)).GetProperty("lines").EnumerateArray());
        Assert.Equal(10m, StockPostingTests.Amount(full.GetProperty("unitCost")));
    }

    [Theory]
    [InlineData("supplier_id", "gen_random_uuid()")]
    [InlineData("supplier_id", "NULL")]
    [InlineData("supplier_name", "'Beta MMC'")]
    [InlineData("supplier_document_number", "'QA-2'")]
    [InlineData("comment", "'another note'")]
    public async Task A_posted_receipt_refuses_a_change_of_its_supplier_number_and_comment(string column, string value)
    {
        var (warehouse, product) = await ReadyAsync();
        var supplier = await PartyAsync(_company.Client, "supplier", "Alfa MMC");
        var id = await PostedAsync(await ReceiveAsync(warehouse, product, supplier, "QA-1", "note"));

        var refused = await Assert.ThrowsAsync<PostgresException>(async () =>
        {
            await using var owner = await OwnerAsync();
            await TestDatabase.ExecuteAsync(owner, $"UPDATE inventory.stock_documents SET {column} = {value} WHERE id = '{id}'", Ct);
        });

        Assert.Equal(PostgresErrorCodes.RestrictViolation, refused.SqlState);
        Assert.Contains("supplier", refused.MessageText, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("issue", "'Alfa MMC'")]
    [InlineData("receipt", "NULL")]
    public async Task The_database_keeps_a_supplier_off_an_issue_and_never_without_a_name(string kind, string name)
    {
        var warehouse = await _company.CreateWarehouseAsync();

        var refused = await Assert.ThrowsAsync<PostgresException>(async () =>
        {
            await using var owner = await OwnerAsync();
            await TestDatabase.ExecuteAsync(
                owner,
                $"""
                INSERT INTO inventory.stock_documents (id, tenant_id, kind, status, document_date, warehouse_id, deletion_marked, created_at, supplier_id, supplier_name)
                VALUES (gen_random_uuid(), '{_company.Tenant.Value}', '{kind}', 'draft', DATE '2026-12-22', '{warehouse}', false, now(), gen_random_uuid(), {name})
                """,
                Ct);
        });

        Assert.Equal("ck_stock_documents_supplier", refused.ConstraintName);
    }

    [Fact]
    public async Task A_posting_without_a_document_refuses_what_only_a_document_keeps()
    {
        var (warehouse, product) = await ReadyAsync();
        var plain = new StockPosting(StockMovementKinds.Receipt, warehouse, null, [new StockPostingLine(product, 1m, 10m)], null);
        await using var scope = _harness.Factory.Services.CreateAsyncScope();
        var tenant = scope.ServiceProvider.GetRequiredService<TenantContext>();
        tenant.Current = _company.Tenant;
        tenant.UserId = Guid.CreateVersion7();
        var stock = scope.ServiceProvider.GetRequiredService<IStockService>();

        foreach (var posting in new[] { plain with { SupplierId = Guid.CreateVersion7() }, plain with { SupplierDocumentNumber = "QA-1" }, plain with { Comment = "note" } })
        {
            Assert.Equal("inventory.posting_invalid", (await stock.PostAsync(posting, null, Ct)).Error?.Code);
        }

        Assert.True((await stock.PostAsync(plain, null, Ct)).IsSuccess);
    }

    private async Task<(Guid Warehouse, Guid Product)> ReadyAsync() =>
        (await _company.CreateWarehouseAsync(), await _company.CreateProductAsync());

    private Task<HttpResponseMessage> ReceiveAsync(Guid warehouse, Guid product, Guid? supplier = null, string? number = null, string? comment = null) =>
        _company.PostJsonAsync(
            Receipts,
            new
            {
                warehouseId = warehouse,
                lines = new[] { new { productId = product, quantity = "2", unitCost = "10" } },
                supplierId = supplier,
                supplierDocumentNumber = number,
                comment,
            });

    private static async Task<Guid> PartyAsync(HttpClient browser, string entity, string name)
    {
        var data = new Dictionary<string, object?> { ["name"] = name, ["kind"] = "legal", ["country"] = "PL" };
        var response = await BffHarness.PostJsonAsync(browser, $"/api/metadata/records/{entity}", new { data });
        var body = await response.Content.ReadAsStringAsync(Ct);
        Assert.True(response.StatusCode == HttpStatusCode.Created, $"{(int)response.StatusCode} {body}");
        return JsonDocument.Parse(body).RootElement.GetProperty("id").GetGuid();
    }

    private static async Task<Guid> PostedAsync(HttpResponseMessage response)
    {
        var body = await response.Content.ReadAsStringAsync(Ct);
        Assert.True(response.StatusCode == HttpStatusCode.Created, $"{(int)response.StatusCode} {body}");
        return JsonDocument.Parse(body).RootElement.GetProperty("documentId").GetGuid();
    }

    private static async Task<JsonElement> DocumentAsync(HttpClient browser, Guid id)
    {
        using var response = await browser.GetAsync($"/api/inventory/documents/{id}", Ct);
        var body = await response.Content.ReadAsStringAsync(Ct);
        Assert.True(response.StatusCode == HttpStatusCode.OK, $"{(int)response.StatusCode} {body}");
        return JsonDocument.Parse(body).RootElement.Clone();
    }

    private static async Task AssertRefusedAsync(HttpResponseMessage response, HttpStatusCode status, string code, string field)
    {
        var body = await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
        Assert.Equal((status, code), (response.StatusCode, body.GetProperty("code").GetString()));
        Assert.True(body.GetProperty("errors").TryGetProperty(field, out _), body.ToString());
    }

    private Task<List<string>> LedgerLinesAsync() => RowsAsync(
        $"SELECT account_code || '|' || debit || '|' || credit FROM ledger.journal_lines WHERE tenant_id = '{_company.Tenant.Value}'");

    private async Task<List<string>> RowsAsync(string sql)
    {
        await using var owner = await OwnerAsync();
        return await TestDatabase.StringsAsync(owner, sql, Ct);
    }

    private Task<NpgsqlConnection> OwnerAsync() => TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
}
