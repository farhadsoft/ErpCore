using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Npgsql;

namespace ErpCore.IntegrationTests.Sales;

/// <summary>
/// posted sales documents are immutable in PostgreSQL, binding the owner as well as the app role, and drafts stay editable.
/// The guard is read back with raw SQL, because the point is that no code path — or operator — can rewrite a posted invoice, its lines
/// or the stored PDF after the fact.
/// </summary>
public sealed class PostedDocumentGuardsTests(PostgresFixture postgres) : IAsyncLifetime, IClassFixture<PostgresFixture>
{
    private SalesHarness _sales = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _sales = new SalesHarness(postgres, "sales-guards");
        await _sales.InitializeAsync();
    }

    public async ValueTask DisposeAsync() => await _sales.DisposeAsync();

    [Fact]
    public async Task A_posted_document_refuses_every_change_for_the_owner_and_the_app_role()
    {
        var (invoice, line) = await PostedInvoiceAsync();
        Assert.Equal(HttpStatusCode.OK, (await _sales.Client.GetAsync($"/api/sales/invoices/{invoice}/pdf", Ct)).StatusCode);

        await using (var owner = await TestDatabase.OpenOwnerConnectionAsync(_sales.Handler.OwnerConnectionString, Ct))
        {
            await RefusedAsync(owner, $"UPDATE sales.invoices SET net_amount = 0 WHERE id = '{invoice}'");
            await RefusedAsync(owner, $"DELETE FROM sales.invoices WHERE id = '{invoice}'");
            await RefusedAsync(owner, $"UPDATE sales.invoice_lines SET quantity = 9 WHERE id = '{line}'");
            await RefusedAsync(owner, $"DELETE FROM sales.invoice_lines WHERE id = '{line}'");
            await RefusedAsync(owner, "UPDATE sales.invoice_documents SET sha256 = repeat('0', 64)");
            await RefusedAsync(owner, "DELETE FROM sales.invoice_documents");
        }

        await using (var app = await TestDatabase.OpenAppConnectionAsync(postgres.AppConnectionString, _sales.Tenant, Ct))
        {
            await RefusedAsync(app, $"UPDATE sales.invoices SET net_amount = 0 WHERE id = '{invoice}'");
            await RefusedAsync(app, $"UPDATE sales.invoice_lines SET quantity = 9 WHERE id = '{line}'");

            // DELETE is already outside the app role's grant; the refusal must come from the database either way.
            var denied = await Assert.ThrowsAsync<PostgresException>(
                async () => await TestDatabase.ExecuteAsync(app, $"DELETE FROM sales.invoices WHERE id = '{invoice}'", Ct));
            Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, denied.SqlState);
        }
    }

    [Fact]
    public async Task A_line_cannot_be_attached_to_another_companys_posted_invoice()
    {
        // The parent is invisible to this role, so a lookup that only compared status would read NULL and let the insert through.
        await using var other = new SalesHarness(postgres, "sales-guards-other");
        await other.InitializeAsync();
        var warehouse = await other.CreateWarehouseAsync();
        var customer = await other.CreateCustomerAsync();
        var product = await other.CreateProductAsync();
        await other.ReceiveAsync(warehouse, product, 1m, 10.00m);
        var invoice = await other.DraftAsync(customer, warehouse, product, 1m, 20.00m);
        await other.PostAndReadAsync(invoice);

        await using var app = await TestDatabase.OpenAppConnectionAsync(postgres.AppConnectionString, _sales.Tenant, Ct);
        var refused = await Assert.ThrowsAsync<PostgresException>(async () => await TestDatabase.ExecuteAsync(
            app,
            $"""
             INSERT INTO sales.invoice_lines
                 (id, tenant_id, invoice_id, line_no, product_id, product_name, product_kind, unit_code, quantity,
                  unit_price, discount_percent, vat_rate_code, vat_percent, net_amount, vat_amount, gross_amount)
             VALUES
                 ('{Guid.CreateVersion7()}', '{_sales.Tenant.Value}', '{invoice}', 99, '{Guid.CreateVersion7()}', 'Forged',
                  'goods', 'C62', 1, 20, 0, '23', 23, 20, 4.60, 24.60)
             """,
            Ct));
        Assert.Equal("23001", refused.SqlState);
        Assert.Contains("sales.document_immutable", refused.MessageText);
    }

    [Fact]
    public async Task A_draft_stays_editable_and_postings_still_write_their_lines()
    {
        var warehouse = await _sales.CreateWarehouseAsync();
        var customer = await _sales.CreateCustomerAsync();
        var product = await _sales.CreateProductAsync();
        await _sales.ReceiveAsync(warehouse, product, 3m, 10.00m);

        var invoice = await _sales.DraftAsync(customer, warehouse, product, 3m, 20.00m);
        await using (var owner = await TestDatabase.OpenOwnerConnectionAsync(_sales.Handler.OwnerConnectionString, Ct))
        {
            await TestDatabase.ExecuteAsync(owner, $"UPDATE sales.invoices SET net_amount = net_amount WHERE id = '{invoice}'", Ct);
            await TestDatabase.ExecuteAsync(
                owner,
                $"UPDATE sales.invoice_lines SET quantity = quantity WHERE invoice_id = '{invoice}'",
                Ct);
        }

        // The API edits the draft too, replacing its lines.
        var draft = await _sales.Client.GetFromJsonAsync<JsonElement>($"/api/sales/invoices/{invoice}", Ct);
        var updated = await _sales.Handler.PutJsonAsync(
            $"/api/sales/invoices/{invoice}",
            new
            {
                customerId = customer,
                issueDate = "2026-11-28",
                warehouseId = warehouse,
                version = draft.GetProperty("version").GetInt32(),
                lines = new[] { new { productId = product, quantity = "3", unitPrice = "20.00", discountPercent = "0" } },
            });
        Assert.Equal(HttpStatusCode.OK, updated.StatusCode);

        // Posting writes unit costs while the header is still a draft (the split save), then flips it: both succeed under the guards.
        var posted = await _sales.PostAndReadAsync(invoice);
        var line = posted.GetProperty("lines").EnumerateArray().Single().GetProperty("id").GetGuid();
        Assert.Equal(10.0000m, SalesHarness.Amount(posted.GetProperty("lines").EnumerateArray().Single().GetProperty("unitCost")));

        // A credit note writes its difference amounts the same way before its own header is posted.
        var credit = await _sales.Handler.PostJsonAsync(
            $"/api/sales/invoices/{invoice}/credit-notes",
            new { issueDate = "2026-11-28", lines = new[] { new { invoiceLineId = line, quantity = "1" } } });
        Assert.Equal(HttpStatusCode.Created, credit.StatusCode);
        var noteId = (await credit.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.OK, (await _sales.PostAsync(noteId)).StatusCode);
    }

    private async Task<(Guid Invoice, Guid Line)> PostedInvoiceAsync()
    {
        var warehouse = await _sales.CreateWarehouseAsync();
        var customer = await _sales.CreateCustomerAsync();
        var product = await _sales.CreateProductAsync();
        await _sales.ReceiveAsync(warehouse, product, 3m, 10.00m);
        var invoice = await _sales.DraftAsync(customer, warehouse, product, 3m, 20.00m);
        var posted = await _sales.PostAndReadAsync(invoice);
        var line = posted.GetProperty("lines").EnumerateArray().Single().GetProperty("id").GetGuid();
        return (invoice, line);
    }

    private static async Task RefusedAsync(NpgsqlConnection connection, string sql)
    {
        var refused = await Assert.ThrowsAsync<PostgresException>(
            async () => await TestDatabase.ExecuteAsync(connection, sql, Ct));
        Assert.Equal("23001", refused.SqlState);
        Assert.Contains("sales.document_immutable", refused.MessageText);
    }
}
