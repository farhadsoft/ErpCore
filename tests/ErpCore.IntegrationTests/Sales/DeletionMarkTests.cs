using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ErpCore.IntegrationTests.Auth;
using Npgsql;

namespace ErpCore.IntegrationTests.Sales;

/// <summary>
/// GAP-03: a draft invoice, credit note or order can be marked for deletion and unmarked. A marked draft stays
/// in the journal and stays editable, but is never posted or invoiced; a posted or invoiced document is never marked. The CHECK on
/// each table makes the same promise to any writer, so it is read back with raw SQL as the app role.
/// </summary>
public sealed class DeletionMarkTests(PostgresFixture postgres) : IAsyncLifetime, IClassFixture<PostgresFixture>
{
    private SalesHarness _sales = null!;

    private Guid _warehouse;

    private Guid _customer;

    private Guid _product;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _sales = new SalesHarness(postgres, "sales-mark");
        await _sales.InitializeAsync();
        _warehouse = await _sales.CreateWarehouseAsync();
        _customer = await _sales.CreateCustomerAsync();
        _product = await _sales.CreateProductAsync();
        await _sales.ReceiveAsync(_warehouse, _product, 20m, 10.00m);
    }

    public async ValueTask DisposeAsync() => await _sales.DisposeAsync();

    [Fact]
    public async Task Marking_a_draft_invoice_is_audited_repeatable_and_undone_by_unmarking()
    {
        var invoice = await _sales.DraftAsync(_customer, _warehouse, _product, 1m, 20.00m);
        var before = await ReadAsync($"/api/sales/invoices/{invoice}");
        Assert.False(before.GetProperty("markedForDeletion").GetBoolean());

        var marked = await OkAsync($"/api/sales/invoices/{invoice}/mark-for-deletion");
        Assert.True(marked.GetProperty("markedForDeletion").GetBoolean());
        Assert.Equal("draft", marked.GetProperty("status").GetString());
        Assert.Equal(before.GetProperty("version").GetInt32() + 1, marked.GetProperty("version").GetInt32());
        Assert.Equal(before.GetProperty("gross").GetString(), marked.GetProperty("gross").GetString());

        // Repeating the mark is harmless: same answer, same version, nothing written.
        var again = await OkAsync($"/api/sales/invoices/{invoice}/mark-for-deletion");
        Assert.True(again.GetProperty("markedForDeletion").GetBoolean());
        Assert.Equal(marked.GetProperty("version").GetInt32(), again.GetProperty("version").GetInt32());

        Assert.Equal<string>(["true"], await AuditedMarksAsync(invoice));

        var unmarked = await OkAsync($"/api/sales/invoices/{invoice}/unmark-for-deletion");
        Assert.False(unmarked.GetProperty("markedForDeletion").GetBoolean());
        var unmarkedAgain = await OkAsync($"/api/sales/invoices/{invoice}/unmark-for-deletion");
        Assert.Equal(unmarked.GetProperty("version").GetInt32(), unmarkedAgain.GetProperty("version").GetInt32());
        Assert.Equal<string>(["false", "true"], await AuditedMarksAsync(invoice));
    }

    [Fact]
    public async Task A_marked_draft_stays_editable_but_is_not_posted_and_takes_no_number()
    {
        var invoice = await _sales.DraftAsync(_customer, _warehouse, _product, 1m, 20.00m);
        var marked = await OkAsync($"/api/sales/invoices/{invoice}/mark-for-deletion");

        var edited = await _sales.PutJsonAsync(
            $"/api/sales/invoices/{invoice}",
            new
            {
                customerId = _customer,
                issueDate = "2026-11-28",
                warehouseId = _warehouse,
                version = marked.GetProperty("version").GetInt32(),
                lines = new[] { new { productId = _product, quantity = "2", unitPrice = "20.00", discountPercent = "0" } },
            });
        Assert.Equal(HttpStatusCode.OK, edited.StatusCode);
        Assert.True((await edited.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("markedForDeletion").GetBoolean());

        var refused = await _sales.PostAsync(invoice);
        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        Assert.Equal("sales.document_marked", await SalesHarness.CodeOf(refused));
        Assert.Equal(20m, await _sales.StockAsync(_warehouse, _product));

        // Unmarked, it posts with the first number of the series: the refusal consumed none.
        await OkAsync($"/api/sales/invoices/{invoice}/unmark-for-deletion");
        var posted = await _sales.PostAndReadAsync(invoice);
        Assert.Equal("FV/2026/0001", posted.GetProperty("number").GetString());
        Assert.False(posted.GetProperty("markedForDeletion").GetBoolean());
    }

    [Fact]
    public async Task A_posted_invoice_is_never_marked_and_a_credit_note_draft_is()
    {
        var invoice = await _sales.DraftAsync(_customer, _warehouse, _product, 2m, 20.00m);
        var posted = await _sales.PostAndReadAsync(invoice);

        var refused = await PostAsync($"/api/sales/invoices/{invoice}/mark-for-deletion");
        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        Assert.Equal("sales.invoice_posted", await SalesHarness.CodeOf(refused));
        Assert.False((await ReadAsync($"/api/sales/invoices/{invoice}")).GetProperty("markedForDeletion").GetBoolean());

        var line = posted.GetProperty("lines").EnumerateArray().Single().GetProperty("id").GetGuid();
        var drafted = await PostAsync(
            $"/api/sales/invoices/{invoice}/credit-notes",
            new { issueDate = "2026-11-28", lines = new[] { new { invoiceLineId = line, quantity = "1" } } });
        Assert.Equal(HttpStatusCode.Created, drafted.StatusCode);
        var note = (await drafted.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();

        Assert.True((await OkAsync($"/api/sales/invoices/{note}/mark-for-deletion")).GetProperty("markedForDeletion").GetBoolean());
        var notePost = await _sales.PostAsync(note);
        Assert.Equal(HttpStatusCode.Conflict, notePost.StatusCode);
        Assert.Equal("sales.document_marked", await SalesHarness.CodeOf(notePost));
    }

    [Fact]
    public async Task A_marked_order_is_not_invoiced_and_an_invoiced_order_is_never_marked()
    {
        var order = await DraftOrderAsync();
        var marked = await OkAsync($"/api/sales/orders/{order}/mark-for-deletion");
        Assert.True(marked.GetProperty("markedForDeletion").GetBoolean());

        var refused = await PostAsync($"/api/sales/orders/{order}/invoice", new { issueDate = "2026-11-28", warehouseId = _warehouse });
        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        Assert.Equal("sales.document_marked", await SalesHarness.CodeOf(refused));
        var drafts = await ReadAsync("/api/sales/invoices?status=draft");
        Assert.Empty(drafts.EnumerateArray());

        await OkAsync($"/api/sales/orders/{order}/unmark-for-deletion");
        var invoiced = await PostAsync($"/api/sales/orders/{order}/invoice", new { issueDate = "2026-11-28", warehouseId = _warehouse });
        Assert.Equal(HttpStatusCode.Created, invoiced.StatusCode);

        var refusedMark = await PostAsync($"/api/sales/orders/{order}/mark-for-deletion");
        Assert.Equal(HttpStatusCode.Conflict, refusedMark.StatusCode);
        Assert.Equal("sales.order_invoiced", await SalesHarness.CodeOf(refusedMark));

        // Marking the draft invoice gives its goods back, so the order opens again (plan H rev 3, rule 8; before it, it stayed invoiced).
        var invoice = (await invoiced.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();
        await OkAsync($"/api/sales/invoices/{invoice}/mark-for-deletion");
        Assert.Equal("draft", (await ReadAsync($"/api/sales/orders/{order}")).GetProperty("status").GetString());
    }

    [Fact]
    public async Task The_app_role_cannot_post_a_marked_invoice_or_invoice_a_marked_order_with_direct_sql()
    {
        var invoice = await _sales.DraftAsync(_customer, _warehouse, _product, 1m, 20.00m);
        await OkAsync($"/api/sales/invoices/{invoice}/mark-for-deletion");
        var order = await DraftOrderAsync();
        await OkAsync($"/api/sales/orders/{order}/mark-for-deletion");

        await using var app = await TestDatabase.OpenAppConnectionAsync(postgres.AppConnectionString, _sales.Tenant, Ct);
        var invoiceRefused = await Assert.ThrowsAsync<PostgresException>(async () => await TestDatabase.ExecuteAsync(
            app,
            $"UPDATE sales.invoices SET status = 'posted', number = 'FV/2026/9999', posted_at = now() WHERE id = '{invoice}'",
            Ct));
        Assert.Equal(PostgresErrorCodes.CheckViolation, invoiceRefused.SqlState);
        Assert.Equal("ck_invoices_marked_is_draft", invoiceRefused.ConstraintName);

        var orderRefused = await Assert.ThrowsAsync<PostgresException>(async () => await TestDatabase.ExecuteAsync(
            app,
            $"UPDATE sales.orders SET status = 'invoiced' WHERE id = '{order}'",
            Ct));
        Assert.Equal(PostgresErrorCodes.CheckViolation, orderRefused.SqlState);
        Assert.Equal("ck_orders_marked_is_draft", orderRefused.ConstraintName);
    }

    [Fact]
    public async Task A_posting_that_holds_the_row_wins_and_the_mark_waiting_for_it_is_refused()
    {
        // Two writers on one draft, ordered by the row lock rather than by timing: the "posting" below holds the lock the posting
        // command takes, and the mark either queues behind it or arrives after its commit. Both ways it must read "posted".
        var invoice = await _sales.DraftAsync(_customer, _warehouse, _product, 1m, 20.00m);
        await using var app = await TestDatabase.OpenAppConnectionAsync(postgres.AppConnectionString, _sales.Tenant, Ct);
        await using var posting = await app.BeginTransactionAsync(Ct);
        await using (var locked = new NpgsqlCommand($"SELECT 1 FROM sales.invoices WHERE id = '{invoice}' FOR UPDATE", app, posting))
        {
            await locked.ExecuteNonQueryAsync(Ct);
        }

        var mark = PostAsync($"/api/sales/invoices/{invoice}/mark-for-deletion");
        await using (var post = new NpgsqlCommand(
            $"UPDATE sales.invoices SET status = 'posted', number = 'FV/2026/9001', posted_at = now(), version = version + 1 WHERE id = '{invoice}'",
            app,
            posting))
        {
            await post.ExecuteNonQueryAsync(Ct);
        }

        await posting.CommitAsync(Ct);

        var refused = await mark;
        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        Assert.Equal("sales.invoice_posted", await SalesHarness.CodeOf(refused));
        var stored = await ReadAsync($"/api/sales/invoices/{invoice}");
        Assert.Equal("posted", stored.GetProperty("status").GetString());
        Assert.False(stored.GetProperty("markedForDeletion").GetBoolean());
    }

    [Fact]
    public async Task The_journals_filter_marked_documents()
    {
        var kept = await _sales.DraftAsync(_customer, _warehouse, _product, 1m, 20.00m);
        var marked = await _sales.DraftAsync(_customer, _warehouse, _product, 1m, 30.00m);
        var posted = await _sales.DraftAsync(_customer, _warehouse, _product, 1m, 40.00m);
        await _sales.PostAndReadAsync(posted);
        await OkAsync($"/api/sales/invoices/{marked}/mark-for-deletion");

        Assert.Equal([marked], await IdsAsync("/api/sales/invoices?status=marked"));
        Assert.Equal([kept], await IdsAsync("/api/sales/invoices?status=draft"));
        Assert.Equal([posted], await IdsAsync("/api/sales/invoices?status=posted"));
        Assert.Equal([posted, marked, kept], await IdsAsync("/api/sales/invoices"));
        Assert.Equal(HttpStatusCode.BadRequest, (await _sales.Client.GetAsync("/api/sales/invoices?status=deleted", Ct)).StatusCode);

        var keptOrder = await DraftOrderAsync();
        var markedOrder = await DraftOrderAsync();
        await OkAsync($"/api/sales/orders/{markedOrder}/mark-for-deletion");

        Assert.Equal([markedOrder], await IdsAsync("/api/sales/orders?status=marked"));
        Assert.Equal([keptOrder], await IdsAsync("/api/sales/orders?status=draft"));
        Assert.Empty(await IdsAsync("/api/sales/orders?status=invoiced"));
        Assert.Equal([markedOrder, keptOrder], await IdsAsync("/api/sales/orders"));
    }

    [Fact]
    public async Task Another_company_gets_404_and_a_member_without_sales_write_gets_403()
    {
        var invoice = await _sales.DraftAsync(_customer, _warehouse, _product, 1m, 20.00m);
        var order = await DraftOrderAsync();

        await using var other = new SalesHarness(postgres, "sales-mark-other");
        await other.InitializeAsync();
        Assert.Equal(
            HttpStatusCode.NotFound,
            (await BffHarness.PostJsonAsync(other.Client, $"/api/sales/invoices/{invoice}/mark-for-deletion", new { })).StatusCode);
        Assert.Equal(
            HttpStatusCode.NotFound,
            (await BffHarness.PostJsonAsync(other.Client, $"/api/sales/orders/{order}/mark-for-deletion", new { })).StatusCode);

        var email = $"warehouse-{Guid.NewGuid():N}@example.com";
        Assert.Equal(HttpStatusCode.Created, (await _sales.Handler.InviteAsync(email, ["Warehouse"])).StatusCode);
        await _sales.Handler.AcceptInvitationAsync(email);
        var browser = _sales.Handler.NewBrowser();
        await BffHarness.LoginAsync(browser, email);
        Assert.Equal(
            HttpStatusCode.Forbidden,
            (await BffHarness.PostJsonAsync(browser, $"/api/sales/invoices/{invoice}/mark-for-deletion", new { })).StatusCode);
        Assert.Equal(
            HttpStatusCode.Forbidden,
            (await BffHarness.PostJsonAsync(browser, $"/api/sales/orders/{order}/unmark-for-deletion", new { })).StatusCode);

        Assert.False((await ReadAsync($"/api/sales/invoices/{invoice}")).GetProperty("markedForDeletion").GetBoolean());
        Assert.False((await ReadAsync($"/api/sales/orders/{order}")).GetProperty("markedForDeletion").GetBoolean());
    }

    [Fact]
    public async Task A_marked_product_is_refused_on_a_new_and_on_an_edited_order()
    {
        var order = await DraftOrderAsync();
        var other = await _sales.CreateProductAsync("P-2");
        Assert.Equal(HttpStatusCode.NoContent, (await PostAsync($"/api/catalog/products/{other}/mark-for-deletion")).StatusCode);

        object Body(int? version) => new
        {
            customerId = _customer,
            orderDate = "2026-11-28",
            version,
            lines = new[]
            {
                new { productId = _product, quantity = "1", unitPrice = "10.00", discountPercent = "0" },
                new { productId = other, quantity = "1", unitPrice = "10.00", discountPercent = "0" },
            },
        };

        var created = await PostAsync("/api/sales/orders", Body(null));
        Assert.Equal(HttpStatusCode.BadRequest, created.StatusCode);
        var said = await created.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken);
        Assert.Equal("sales.product_invalid", said.GetProperty("code").GetString());
        Assert.Matches(@"^Line 2 \(.+\) names a product", said.GetProperty("title").GetString()!);

        var version = (await ReadAsync($"/api/sales/orders/{order}")).GetProperty("version").GetInt32();
        var edited = await _sales.PutJsonAsync($"/api/sales/orders/{order}", Body(version));
        Assert.Equal(HttpStatusCode.BadRequest, edited.StatusCode);
        Assert.Equal("sales.product_invalid", await SalesHarness.CodeOf(edited));
        Assert.Single((await ReadAsync($"/api/sales/orders/{order}")).GetProperty("lines").EnumerateArray());
        Assert.Single(await IdsAsync("/api/sales/orders"));

        Assert.Equal(HttpStatusCode.NoContent, (await PostAsync($"/api/catalog/products/{other}/unmark-for-deletion")).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await PostAsync("/api/sales/orders", Body(null))).StatusCode);
    }

    private async Task<Guid> DraftOrderAsync()
    {
        var created = await PostAsync(
            "/api/sales/orders",
            new
            {
                customerId = _customer,
                orderDate = "2026-11-28",
                lines = new[] { new { productId = _product, quantity = "1", unitPrice = "10.00", discountPercent = "0" } },
            });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        return (await created.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();
    }

    private Task<HttpResponseMessage> PostAsync(string path, object? body = null) => _sales.PostJsonAsync(path, body ?? new { });

    private async Task<JsonElement> OkAsync(string path)
    {
        var response = await PostAsync(path);
        Assert.True(response.StatusCode == HttpStatusCode.OK, $"{path}: {await response.Content.ReadAsStringAsync(Ct)}");
        return await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
    }

    private async Task<JsonElement> ReadAsync(string path) => await _sales.Client.GetFromJsonAsync<JsonElement>(path, Ct);

    private async Task<List<Guid>> IdsAsync(string path) =>
        [.. (await ReadAsync(path)).EnumerateArray().Select(row => row.GetProperty("id").GetGuid())];

    /// <summary>The new value of DeletionMarked in each update the trail recorded for the invoice, sorted (the fake clock gives no order).</summary>
    private async Task<List<string>> AuditedMarksAsync(Guid invoice)
    {
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(_sales.Handler.OwnerConnectionString, Ct);
        var rows = await TestDatabase.StringsAsync(
            owner,
            $"SELECT changes::text FROM audit.entries WHERE entity_type = 'Invoice' AND entity_id = '{invoice}' AND action = 'Updated'",
            Ct);
        var marks = new List<string>();
        foreach (var row in rows)
        {
            using var document = JsonDocument.Parse(row);
            foreach (var change in document.RootElement.EnumerateArray())
            {
                if (change.GetProperty("field").GetString() == "DeletionMarked")
                {
                    marks.Add(change.GetProperty("new").GetString()!);
                }
            }
        }

        marks.Sort(StringComparer.Ordinal);
        return marks;
    }
}
