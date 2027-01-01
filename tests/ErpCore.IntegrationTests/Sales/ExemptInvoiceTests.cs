using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Npgsql;
using UglyToad.PdfPig;

namespace ErpCore.IntegrationTests.Sales;

/// <summary>
/// Q14 and Q19 through the API: an exempt line (PL rate <c>zw</c>) makes the basis mandatory at posting, the document stores the
/// exempt-sales net and the stated basis, and every posted document keeps a retention date. The PDF printing of those two lines is
/// covered by the renderer unit test; here the document is real and the database is read back.
/// </summary>
public sealed class ExemptInvoiceTests(PostgresFixture postgres) : IAsyncLifetime, IClassFixture<PostgresFixture>
{
    private const string Basis = "art. 113 ust. 1";
    private const string IssueDate = "2026-11-28";

    private SalesHarness _sales = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _sales = new SalesHarness(postgres, "sales-exempt");
        await _sales.InitializeAsync();
    }

    public async ValueTask DisposeAsync() => await _sales.DisposeAsync();

    [Fact]
    public async Task An_exempt_line_without_a_basis_is_refused_at_posting()
    {
        var (invoice, customer, warehouse, _) = await DraftExemptAsync(basis: null);

        var refused = await _sales.PostAsync(invoice);

        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        var body = await refused.Content.ReadFromJsonAsync<JsonElement>(Ct);
        Assert.Equal("sales.exemption_basis_missing", body.GetProperty("code").GetString());
        Assert.Equal("1", body.GetProperty("rows").GetString());

        // The refusal released the number: the next document takes the first one.
        var normalProduct = await _sales.CreateProductAsync("P-1");
        await _sales.ReceiveAsync(warehouse, normalProduct, 1m, 10.00m);
        var next = await _sales.DraftAsync(customer, warehouse, normalProduct, 1m, 20.00m);
        Assert.Equal("FV/2026/0001", (await _sales.PostAndReadAsync(next)).GetProperty("number").GetString());
    }

    [Fact]
    public async Task An_exempt_invoice_stores_its_basis_exempt_total_and_retention_date()
    {
        var (invoice, customer, warehouse, product) = await DraftExemptAsync(basis: null);

        // The basis is typed on the draft, which is the only state a document can change in; the change echoes the version it read.
        var draft = await _sales.Client.GetFromJsonAsync<JsonElement>($"/api/sales/invoices/{invoice}", Ct);
        var updated = await _sales.Handler.PutJsonAsync(
            $"/api/sales/invoices/{invoice}",
            new
            {
                customerId = customer,
                issueDate = IssueDate,
                warehouseId = warehouse,
                version = draft.GetProperty("version").GetInt32(),
                exemptionBasis = Basis,
                lines = new[]
                {
                    new { productId = product, quantity = "1", unitPrice = "20.00", discountPercent = "0" },
                },
            });
        Assert.Equal(HttpStatusCode.OK, updated.StatusCode);

        var posted = await _sales.PostAndReadAsync(invoice);
        Assert.Equal("FV/2026/0001", posted.GetProperty("number").GetString());
        Assert.Equal("20.00", posted.GetProperty("exemptAmount").GetString());
        Assert.Equal(Basis, posted.GetProperty("exemptionBasis").GetString());
        Assert.Equal("0.00", posted.GetProperty("vat").GetString());
        Assert.Equal("20.00", posted.GetProperty("gross").GetString());
        Assert.Equal("2031-12-31", posted.GetProperty("retentionUntil").GetString());

        var pdf = await _sales.Client.GetAsync($"/api/sales/invoices/{invoice}/pdf", Ct);
        Assert.Equal(HttpStatusCode.OK, pdf.StatusCode);

        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(_sales.Handler.OwnerConnectionString, Ct);
        await using var command = new NpgsqlCommand(
            "SELECT exempt_amount, exemption_basis, retention_until FROM sales.invoices WHERE tenant_id = @tenant AND id = @invoice",
            owner);
        command.Parameters.AddWithValue("tenant", _sales.Tenant.Value);
        command.Parameters.AddWithValue("invoice", invoice);
        await using var reader = await command.ExecuteReaderAsync(Ct);
        Assert.True(await reader.ReadAsync(Ct));
        Assert.Equal(20.00m, reader.GetDecimal(0));
        Assert.Equal(Basis, reader.GetString(1));
        Assert.Equal(new DateOnly(2031, 12, 31), reader.GetFieldValue<DateOnly>(2));
    }

    [Fact]
    public async Task The_pdf_prints_exempt_and_zero_rated_as_separate_rows()
    {
        var warehouse = await _sales.CreateWarehouseAsync();
        var customer = await _sales.CreateCustomerAsync();
        var exempt = await _sales.CreateProductAsync(code: "EXEMPT", vatRate: "zw");
        var zero = await _sales.CreateProductAsync(code: "ZERO", vatRate: "0");
        await _sales.ReceiveAsync(warehouse, exempt, 1m, 10.00m);
        await _sales.ReceiveAsync(warehouse, zero, 1m, 10.00m);
        var created = await _sales.Handler.PostJsonAsync(
            "/api/sales/invoices",
            new
            {
                customerId = customer,
                issueDate = IssueDate,
                warehouseId = warehouse,
                exemptionBasis = Basis,
                lines = new[]
                {
                    new { productId = exempt, quantity = "1", unitPrice = "20.00", discountPercent = "0" },
                    new { productId = zero, quantity = "1", unitPrice = "10.00", discountPercent = "0" },
                },
            });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var invoice = (await created.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.OK, (await _sales.PostAsync(invoice)).StatusCode);

        var pdf = await _sales.Client.GetAsync($"/api/sales/invoices/{invoice}/pdf", Ct);
        Assert.Equal(HttpStatusCode.OK, pdf.StatusCode);
        var bytes = await pdf.Content.ReadAsByteArrayAsync(Ct);

        // Both rates are 0 %, so only the code can tell them apart; the merged summary would never print "zw".
        using var document = PdfDocument.Open(bytes);
        var text = new StringBuilder();
        foreach (var page in document.GetPages())
        {
            text.AppendLine(string.Join(' ', page.GetWords().Select(word => word.Text)));
        }

        Assert.Contains("zw", text.ToString());
        Assert.Contains(Basis, text.ToString());
    }

    [Fact]
    public async Task The_vat_category_backfill_reaches_a_posted_exempt_line_although_the_guard_forbids_updates()
    {
        var (invoice, _, _, _) = await DraftExemptAsync(basis: Basis);
        Assert.Equal(HttpStatusCode.OK, (await _sales.PostAsync(invoice)).StatusCode);

        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(_sales.Handler.OwnerConnectionString, Ct);

        // The write path is the point of the column: posting the draft must store Exempt, not rely on the column default.
        await using (var stored = new NpgsqlCommand(
            "SELECT vat_category FROM sales.invoice_lines WHERE invoice_id = @invoice", owner))
        {
            stored.Parameters.AddWithValue("invoice", invoice);
            Assert.Equal("Exempt", await stored.ExecuteScalarAsync(Ct));
        }

        // The guard is real: a plain UPDATE of the posted line is refused, so the migration has to switch it off around the backfill.
        await using (var naive = new NpgsqlCommand(
            "UPDATE sales.invoice_lines SET vat_category = 'Exempt' WHERE invoice_id = @invoice", owner))
        {
            naive.Parameters.AddWithValue("invoice", invoice);
            var refused = await Assert.ThrowsAsync<PostgresException>(() => naive.ExecuteNonQueryAsync(Ct));
            Assert.Equal("23001", refused.SqlState);
        }

        // Put the row back to the column's default, so the backfill matching nothing would be visible.
        await using (var disable = new NpgsqlCommand(
            "ALTER TABLE sales.invoice_lines DISABLE TRIGGER guard_invoice_line", owner))
        {
            await disable.ExecuteNonQueryAsync(Ct);
        }

        await using (var reset = new NpgsqlCommand(
            "UPDATE sales.invoice_lines SET vat_category = 'Taxable' WHERE invoice_id = @invoice", owner))
        {
            reset.Parameters.AddWithValue("invoice", invoice);
            Assert.Equal(1, await reset.ExecuteNonQueryAsync(Ct));
        }

        await using (var enable = new NpgsqlCommand(
            "ALTER TABLE sales.invoice_lines ENABLE TRIGGER guard_invoice_line", owner))
        {
            await enable.ExecuteNonQueryAsync(Ct);
        }

        await using (var backfill = new NpgsqlCommand(ErpCore.Modules.Sales.Infrastructure.Migrations.AddInvoiceLineVatCategory.BackfillSql, owner))
        {
            await backfill.ExecuteNonQueryAsync(Ct);
        }

        await using var read = new NpgsqlCommand(
            "SELECT vat_category FROM sales.invoice_lines WHERE invoice_id = @invoice", owner);
        read.Parameters.AddWithValue("invoice", invoice);
        Assert.Equal("Exempt", await read.ExecuteScalarAsync(Ct));
    }

    [Fact]
    public async Task An_exempt_invoice_posts_one_balanced_entry_with_no_vat_line()
    {
        var (invoice, _, _, _) = await DraftExemptAsync(Basis);
        await _sales.TrackedAsync(async () =>
            Assert.Equal(HttpStatusCode.OK, (await _sales.PostAsync(invoice)).StatusCode));

        Assert.Equal(0, await UnresolvedPostingFailuresAsync());
        var entry = await SingleEntryAsync("sales.invoice", invoice);

        // The Polish chart has no override for the exempt rate, so revenue resolves to the goods account: 200 receivables = gross,
        // 730 revenue = net, no 221 output-VAT line, and the cost of the goods issued (731 against 330).
        Assert.Equal(20.00m, entry["200"]);
        Assert.Equal(-20.00m, entry["730"]);
        Assert.False(entry.ContainsKey("221"));
        Assert.Equal(10.00m, entry["731"]);
        Assert.Equal(-10.00m, entry["330"]);
        Assert.Equal(0m, entry.Values.Sum());
    }

    [Fact]
    public async Task An_exempt_credit_note_posts_one_balanced_entry_with_no_vat_line()
    {
        var (invoice, _, _, _) = await DraftExemptAsync(Basis);
        var line = Guid.Empty;
        await _sales.TrackedAsync(async () =>
            line = (await _sales.PostAndReadAsync(invoice)).GetProperty("lines").EnumerateArray().Single().GetProperty("id").GetGuid());

        var created = await _sales.PostJsonAsync(
            $"/api/sales/invoices/{invoice}/credit-notes",
            new { issueDate = IssueDate, kind = "price", lines = new[] { new { invoiceLineId = line, newUnitPrice = "15.00" } } });
        Assert.True(created.StatusCode == HttpStatusCode.Created, await created.Content.ReadAsStringAsync(Ct));
        var note = (await created.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();
        await _sales.TrackedAsync(async () =>
        {
            var posted = await _sales.PostAsync(note);
            Assert.True(posted.StatusCode == HttpStatusCode.OK, await posted.Content.ReadAsStringAsync(Ct));
        });

        Assert.Equal(0, await UnresolvedPostingFailuresAsync());
        var entry = await SingleEntryAsync("sales.credit_note", note);

        // The price falls from 20.00 to 15.00: 5.00 back off the receivable and the revenue, no VAT line, no goods moved.
        Assert.Equal(-5.00m, entry["200"]);
        Assert.Equal(5.00m, entry["730"]);
        Assert.False(entry.ContainsKey("221"));
        Assert.False(entry.ContainsKey("731"));
        Assert.False(entry.ContainsKey("330"));
        Assert.Equal(0m, entry.Values.Sum());
    }

    /// <summary>A draft with one exempt line at 20.00 net, and the warehouse and product behind it.</summary>
    [Fact]
    public async Task A_draft_preview_prints_the_exempt_total_and_basis_posting_would_store()
    {
        var (invoice, _, _, _) = await DraftExemptAsync(Basis);

        var preview = await _sales.Client.GetAsync($"/api/sales/invoices/{invoice}/pdf-preview", Ct);

        Assert.True(preview.StatusCode == HttpStatusCode.OK, await preview.Content.ReadAsStringAsync(Ct));
        using var document = PdfDocument.Open(await preview.Content.ReadAsByteArrayAsync(Ct));
        var text = string.Join(' ', document.GetPages().SelectMany(page => page.GetWords()).Select(word => word.Text));
        Assert.Contains("Sprzedaż zwolniona: 20,00", text);
        Assert.Contains(Basis, text);
    }

    private async Task<(Guid Invoice, Guid Customer, Guid Warehouse, Guid Product)> DraftExemptAsync(string? basis)
    {
        var warehouse = await _sales.CreateWarehouseAsync();
        var customer = await _sales.CreateCustomerAsync();
        var product = await _sales.CreateProductAsync(code: "EXEMPT", vatRate: "zw");
        await _sales.ReceiveAsync(warehouse, product, 3m, 10.00m);
        var invoice = await _sales.DraftAsync(
            customer,
            warehouse,
            product,
            1m,
            20.00m,
            issueDate: IssueDate,
            exemptionBasis: basis);
        return (invoice, customer, warehouse, product);
    }

    /// <summary>The trial balance's count of postings the ledger refused and nobody has retried yet.</summary>
    private async Task<int> UnresolvedPostingFailuresAsync()
    {
        var balance = await _sales.Client.GetFromJsonAsync<JsonElement>("/api/ledger/trial-balance", Ct);
        return balance.GetProperty("unresolvedPostingFailures").GetInt32();
    }

    /// <summary>The one journal entry a document posted, as account code to debit minus credit, read as the table owner.</summary>
    private async Task<Dictionary<string, decimal>> SingleEntryAsync(string sourceType, Guid sourceEventId)
    {
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(_sales.Handler.OwnerConnectionString, Ct);
        await using var command = new NpgsqlCommand(
            """
            SELECT l.entry_id, l.account_code, l.debit, l.credit
            FROM ledger.journal_entries e JOIN ledger.journal_lines l ON l.entry_id = e.id
            WHERE e.tenant_id = @tenant AND e.source_type = @type AND e.source_event_id = @event
            ORDER BY l.line_no
            """,
            owner);
        command.Parameters.AddWithValue("tenant", _sales.Tenant.Value);
        command.Parameters.AddWithValue("type", sourceType);
        command.Parameters.AddWithValue("event", sourceEventId);
        var entries = new Dictionary<Guid, Dictionary<string, decimal>>();
        await using var reader = await command.ExecuteReaderAsync(Ct);
        while (await reader.ReadAsync(Ct))
        {
            var entry = reader.GetGuid(0);
            if (!entries.TryGetValue(entry, out var perAccount))
            {
                entries[entry] = perAccount = new Dictionary<string, decimal>(StringComparer.Ordinal);
            }

            perAccount[reader.GetString(1)] = perAccount.GetValueOrDefault(reader.GetString(1)) + reader.GetDecimal(2) - reader.GetDecimal(3);
        }

        return Assert.Single(entries).Value;
    }
}
