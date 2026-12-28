using System.Globalization;
using System.Net;
using System.Text.Json;
using ErpCore.IntegrationTests.Auth;
using ErpCore.Modules.Catalog.Contracts;
using Microsoft.Extensions.DependencyInjection;

namespace ErpCore.IntegrationTests.Sales;

/// <summary>
/// The mark a sales line keeps of the price document it took its price from, and what it does to unposting that document (GH #775,
/// PR F, mutations M38-M45, M57, M60): a posted invoice with a marked line blocks the unposting and names itself; drafts and orders do
/// not; a hand-typed or changed price marks nothing; the mark survives a date change, a re-save and the order-to-invoice step; and an
/// invoice that posts while its document is being unposted either blocks the unposting or posts without the mark. One host per class,
/// one company per Fact. Goods are never used: a service product needs no stock, so no test waits for the ledger.
/// </summary>
public sealed class PriceMarkTests(PostgresFixture postgres, SharedHost host)
    : IAsyncLifetime, IClassFixture<PostgresFixture>, IClassFixture<SharedHost>
{
    private const string Documents = "/api/catalog/price-setting/documents";

    private SalesHarness _sales = null!;

    private Guid _warehouse;

    private Guid _customer;

    private Guid _product;

    private Guid _list;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _sales = SalesHarness.OnHost(await host.EnsureStartedAsync(postgres), "price-mark");
        await _sales.InitializeAsync();
        _warehouse = await _sales.CreateWarehouseAsync();
        _customer = await _sales.CreateCustomerAsync();
        _product = await _sales.CreateProductAsync("S-1", kind: "service");
        _list = await CreateListAsync("Retail");
    }

    public async ValueTask DisposeAsync() => await _sales.DisposeAsync();

    /// <summary>M38, M41, M44, M40: a posted invoice at the list price blocks the unposting, names itself and changes nothing.</summary>
    [Fact]
    public async Task A_posted_invoice_at_the_list_price_blocks_the_unposting_and_names_itself()
    {
        var document = await PostedDocumentAsync(_product, "10");
        var invoice = await PostedInvoiceAsync(_product, "10");

        var refused = await UnpostRawAsync(document);
        var body = await RefusedAsync(refused, "catalog.price_setting.in_use");
        var errors = body.GetProperty("errors");
        var number = (await GetAsync($"/api/sales/invoices/{invoice}")).GetProperty("number").GetString()!;
        Assert.Contains(number, Assert.Single(errors.GetProperty("/documents").EnumerateArray()).GetString());
        Assert.Equal(invoice.ToString(), Assert.Single(errors.GetProperty("/documentIds").EnumerateArray()).GetString());
        Assert.Equal("Invoice", Assert.Single(errors.GetProperty("/documentKinds").EnumerateArray()).GetString());

        // Nothing changed: the document is posted and the price is still in force.
        Assert.Equal("posted", (await GetAsync($"{Documents}/{document}")).GetProperty("status").GetString());
        Assert.Equal(1, await CountAsync($"SELECT count(*) FROM catalog.price_list_items WHERE source_document_id = '{document}'"));
    }

    /// <summary>M39: a draft invoice and an order that used the price do not block; the unposting then removes the price.</summary>
    [Fact]
    public async Task A_draft_invoice_and_an_order_do_not_block_the_unposting()
    {
        var document = await PostedDocumentAsync(_product, "10");
        await InvoiceAsync(_list, _product, "10");
        await OrderAsync(_list, _product, "10");
        Assert.Equal(1, await CountAsync($"SELECT count(*) FROM sales.invoice_lines WHERE price_document_id = '{document}'"));
        Assert.Equal(1, await CountAsync($"SELECT count(*) FROM sales.order_lines WHERE price_document_id = '{document}'"));

        var unposted = await UnpostRawAsync(document);
        Assert.Equal(HttpStatusCode.OK, unposted.StatusCode);
        Assert.Equal(0, await CountAsync($"SELECT count(*) FROM catalog.price_list_items WHERE source_document_id = '{document}'"));
    }

    /// <summary>M41: only the line at the list price is marked; a changed price and a price typed on the card mark nothing.</summary>
    [Fact]
    public async Task Only_a_line_at_a_document_price_is_marked()
    {
        var other = await _sales.CreateProductAsync("S-2", kind: "service");
        var third = await _sales.CreateProductAsync("S-3", kind: "service");
        var document = await PostedDocumentAsync(_product, "10");
        var second = await PostedDocumentAsync(other, "20");
        await SetCardPriceAsync(third, "30");

        var invoice = await ReadAsync(await _sales.PostJsonAsync("/api/sales/invoices", new
        {
            customerId = _customer,
            issueDate = _sales.Today,
            warehouseId = _warehouse,
            priceListId = _list,
            lines = new[] { Line(_product, "10"), Line(other, "21"), Line(third, "30") },
        }));
        var id = Id(invoice);

        Assert.Equal(1, await CountAsync($"SELECT count(*) FROM sales.invoice_lines WHERE invoice_id = '{id}' AND price_document_id = '{document}'"));
        Assert.Equal(1, await CountAsync($"SELECT count(*) FROM sales.invoice_lines WHERE invoice_id = '{id}' AND price_document_id IS NOT NULL"));
        Assert.Equal(0, await CountAsync($"SELECT count(*) FROM sales.invoice_lines WHERE invoice_id = '{id}' AND price_document_id = '{second}'"));

        await PostInvoiceAsync(id);
        Assert.Equal(HttpStatusCode.OK, (await UnpostRawAsync(second)).StatusCode);
        await RefusedAsync(await UnpostRawAsync(document), "catalog.price_setting.in_use");
    }

    /// <summary>M42: an order filled from a list, invoiced and posted keeps its mark inside the server.</summary>
    [Fact]
    public async Task The_mark_travels_from_the_order_to_its_invoice()
    {
        // The order is dated before a second document set another price, so a mark worked out again on the invoice date would be lost.
        await AllowPastDatesAsync();
        var document = await PostedDocumentAsync(_product, "10", _sales.TodayPlus(-10));
        await PostedDocumentAsync(_product, "12", _sales.TodayPlus(-5));
        var order = Id(await OrderAsync(_list, _product, "10", _sales.TodayPlus(-10)));
        var created = await ReadAsync(await _sales.PostJsonAsync($"/api/sales/orders/{order}/invoice", new { issueDate = _sales.Today, warehouseId = _warehouse }));
        var invoice = Id(created);
        await PostInvoiceAsync(invoice);

        Assert.Equal(1, await CountAsync($"SELECT count(*) FROM sales.invoice_lines WHERE invoice_id = '{invoice}' AND price_document_id = '{document}'"));
        await RefusedAsync(await UnpostRawAsync(document), "catalog.price_setting.in_use");
    }

    /// <summary>M57: a later price in force on the new date does not take the mark away: a kept line keeps its mark, whatever the date.</summary>
    [Fact]
    public async Task A_date_change_alone_keeps_the_mark_of_the_first_document()
    {
        await AllowPastDatesAsync();
        var first = await PostedDocumentAsync(_product, "10", _sales.TodayPlus(-10));
        var later = await PostedDocumentAsync(_product, "12", _sales.TodayPlus(-5));
        var invoice = Id(await InvoiceAsync(_list, _product, "10", _sales.TodayPlus(-10)));
        Assert.Equal(1, await CountAsync($"SELECT count(*) FROM sales.invoice_lines WHERE invoice_id = '{invoice}' AND price_document_id = '{first}'"));

        var version = (await GetAsync($"/api/sales/invoices/{invoice}")).GetProperty("version").GetInt32();
        await ReadAsync(await _sales.PutJsonAsync($"/api/sales/invoices/{invoice}", new
        {
            customerId = _customer,
            issueDate = _sales.TodayPlus(-3),
            warehouseId = _warehouse,
            priceListId = _list,
            version,
            lines = new[] { Line(_product, "10") },
        }));

        Assert.Equal(1, await CountAsync($"SELECT count(*) FROM sales.invoice_lines WHERE invoice_id = '{invoice}' AND price_document_id = '{first}'"));
        await PostInvoiceAsync(invoice);
        Assert.Equal(HttpStatusCode.OK, (await UnpostRawAsync(later)).StatusCode);
        await RefusedAsync(await UnpostRawAsync(first), "catalog.price_setting.in_use");
    }

    /// <summary>
    /// M58 (and the re-save of M59, which M57 also runs): the first line is removed and the others reordered; each mark stays with its
    /// product and price, not with its position. All three prices are 10, so only the product tells the lines apart.
    /// </summary>
    [Fact]
    public async Task A_removed_and_reordered_line_leaves_the_marks_with_their_products()
    {
        var one = _product;
        var two = await _sales.CreateProductAsync("S-2", kind: "service");
        var three = await _sales.CreateProductAsync("S-3", kind: "service");
        var documentOne = await PostedDocumentAsync(one, "10");
        var documentTwo = await PostedDocumentAsync(two, "10");
        var documentThree = await PostedDocumentAsync(three, "10");

        var invoice = Id(await ReadAsync(await _sales.PostJsonAsync("/api/sales/invoices", new
        {
            customerId = _customer,
            issueDate = _sales.Today,
            warehouseId = _warehouse,
            priceListId = _list,
            lines = new[] { Line(one, "10"), Line(two, "10"), Line(three, "10") },
        })));
        var version = (await GetAsync($"/api/sales/invoices/{invoice}")).GetProperty("version").GetInt32();
        await ReadAsync(await _sales.PutJsonAsync($"/api/sales/invoices/{invoice}", new
        {
            customerId = _customer,
            issueDate = _sales.Today,
            warehouseId = _warehouse,
            priceListId = _list,
            version,
            lines = new[] { Line(three, "10"), Line(two, "10") },
        }));

        Assert.Equal(1, await CountAsync($"SELECT count(*) FROM sales.invoice_lines WHERE invoice_id = '{invoice}' AND product_id = '{two}' AND price_document_id = '{documentTwo}'"));
        Assert.Equal(1, await CountAsync($"SELECT count(*) FROM sales.invoice_lines WHERE invoice_id = '{invoice}' AND product_id = '{three}' AND price_document_id = '{documentThree}'"));
        Assert.Equal(2, await CountAsync($"SELECT count(*) FROM sales.invoice_lines WHERE invoice_id = '{invoice}'"));

        await PostInvoiceAsync(invoice);
        Assert.Equal(HttpStatusCode.OK, (await UnpostRawAsync(documentOne)).StatusCode);
        await RefusedAsync(await UnpostRawAsync(documentTwo), "catalog.price_setting.in_use");
        await RefusedAsync(await UnpostRawAsync(documentThree), "catalog.price_setting.in_use");
    }

    /// <summary>
    /// Acceptance 25: a draft that remembers a document unposted since can still be posted; it keeps its price and forgets the mark.
    /// </summary>
    [Fact]
    public async Task A_draft_marked_by_an_unposted_document_posts_with_its_price_and_without_the_mark()
    {
        var document = await PostedDocumentAsync(_product, "10");
        var invoice = Id(await InvoiceAsync(_list, _product, "10"));
        Assert.Equal(HttpStatusCode.OK, (await UnpostRawAsync(document)).StatusCode);

        var posted = await PostInvoiceAsync(invoice);
        Assert.Equal(10m, SalesHarness.Amount(posted.GetProperty("lines")[0].GetProperty("unitPrice")));
        Assert.Equal(0, await CountAsync($"SELECT count(*) FROM sales.invoice_lines WHERE invoice_id = '{invoice}' AND price_document_id IS NOT NULL"));
    }

    /// <summary>
    /// M43: with the company's price lock held exclusively (a price unposting in progress), the posting waits; when the document is
    /// unposted and the lock released the invoice posts, and its line has no mark.
    /// </summary>
    [Fact]
    public async Task A_posting_waits_for_the_price_lock_and_forgets_the_mark_of_a_document_unposted_meanwhile()
    {
        var document = await PostedDocumentAsync(_product, "10");
        var invoice = Id(await InvoiceAsync(_list, _product, "10"));

        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        await using var holder = await owner.BeginTransactionAsync(Ct);
        await TestDatabase.ExecuteAsync(owner, $"SELECT pg_advisory_xact_lock(hashtext('catalog.prices:{_sales.Tenant.Value}'))", Ct);

        var posting = _sales.PostAsync(invoice);
        await WaitersAsync(1);
        Assert.False(posting.IsCompleted, "the posting must wait for the price lock");

        Assert.Equal(1, await TestDatabase.ExecuteAsync(
            owner,
            $"UPDATE catalog.price_setting_documents SET status = 'unposted', unposted_at = now(), unposted_by = gen_random_uuid() WHERE id = '{document}'",
            Ct));
        await holder.CommitAsync(Ct);

        var response = await posting;
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(0, await CountAsync($"SELECT count(*) FROM sales.invoice_lines WHERE invoice_id = '{invoice}' AND price_document_id IS NOT NULL"));
    }

    /// <summary>
    /// M60: an unposting that starts while an invoice posting holds the price lock shared waits for it, and is then refused because
    /// the invoice, now posted, carries the mark.
    /// </summary>
    [Fact]
    public async Task An_unposting_waits_for_a_posting_in_progress_and_is_then_refused()
    {
        var document = await PostedDocumentAsync(_product, "10");
        await PostedInvoiceAsync(_product, "10");
        var invoice = Id(await InvoiceAsync(_list, _product, "10"));

        // A first posting creates the series row; then hold that row so the posting stops after it took the price lock (the lock comes before the number).
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        await using var holder = await owner.BeginTransactionAsync(Ct);
        await TestDatabase.ExecuteAsync(owner, $"SELECT 1 FROM numbering.number_series WHERE tenant_id = '{_sales.Tenant.Value}' AND code = 'FV' FOR UPDATE", Ct);

        var posting = _sales.PostAsync(invoice);
        await WaitersAsync(1);
        Assert.False(posting.IsCompleted, "the posting must wait for the number series row");

        var unposting = UnpostRawAsync(document);
        await WaitersAsync(2);
        Assert.False(unposting.IsCompleted, "the unposting must wait for the posting's shared price lock");

        await holder.CommitAsync(Ct);
        Assert.Equal(HttpStatusCode.OK, (await posting).StatusCode);
        await RefusedAsync(await unposting, "catalog.price_setting.in_use");
        Assert.Equal(1, await CountAsync($"SELECT count(*) FROM sales.invoice_lines WHERE invoice_id = '{invoice}' AND price_document_id = '{document}'"));
    }

    /// <summary>M40, decision 174: every one of eleven blocking invoices is named, each with the row it took its price from.</summary>
    [Fact]
    public async Task The_refusal_names_every_invoice_and_the_row_it_stands_on()
    {
        var document = await PostedDocumentAsync(_product, "10");
        for (var i = 0; i < 11; i++)
        {
            await PostedInvoiceAsync(_product, "10");
        }

        var body = await RefusedAsync(await UnpostRawAsync(document), "catalog.price_setting.in_use");
        Assert.Equal(11, body.GetProperty("errors").GetProperty("/documents").GetArrayLength());
        Assert.Equal(11, body.GetProperty("errors").GetProperty("/documentIds").GetArrayLength());
        Assert.Equal(11, body.GetProperty("total").GetInt32());

        var row = Assert.Single(body.GetProperty("rows").EnumerateArray());
        Assert.Equal(0, row.GetProperty("line").GetInt32());
        Assert.Equal(_product, row.GetProperty("productId").GetGuid());
        Assert.False(string.IsNullOrEmpty(row.GetProperty("productName").GetString()));
        var blockers = body.GetProperty("blockers").EnumerateArray().ToList();
        Assert.Equal(11, blockers.Count);
        Assert.All(blockers, blocker => Assert.Equal(0, Assert.Single(blocker.GetProperty("lines").EnumerateArray()).GetInt32()));
    }

    /// <summary>Decision 174: of a document's two rows only the one a posted invoice stands on is named, by its own number.</summary>
    [Fact]
    public async Task The_refusal_names_only_the_rows_that_are_held()
    {
        var unsold = await _sales.CreateProductAsync("S-2", kind: "service");
        var created = await ReadAsync(await _sales.PostJsonAsync(Documents, new
        {
            documentDate = _sales.Today,
            comment = "price mark",
            zeroPricesOff = true,
            priceListIds = new[] { _list },
            lines = new[]
            {
                new { productId = unsold, cells = new[] { new { priceListId = _list, newUnitPrice = "5" } } },
                new { productId = _product, cells = new[] { new { priceListId = _list, newUnitPrice = "10" } } },
            },
        }));
        var document = Id(created);
        Assert.Equal(HttpStatusCode.OK, (await _sales.PostJsonAsync($"{Documents}/{document}/post", new { })).StatusCode);
        await PostedInvoiceAsync(_product, "10");

        var body = await RefusedAsync(await UnpostRawAsync(document), "catalog.price_setting.in_use");

        Assert.Equal(1, Assert.Single(body.GetProperty("rows").EnumerateArray()).GetProperty("line").GetInt32());
        var blocker = Assert.Single(body.GetProperty("blockers").EnumerateArray());
        Assert.Equal(1, Assert.Single(blocker.GetProperty("lines").EnumerateArray()).GetInt32());
    }

    /// <summary>
    /// Security's point: the refusal always counts every posted invoice, but names only those the caller may read: a member without
    /// <c>sales.read</c> names none, and a member limited to a shop names the invoices of that shop only.
    /// </summary>
    [Fact]
    public async Task The_named_invoices_follow_the_callers_read_right_and_shop_limit_while_the_total_counts_all()
    {
        var document = await PostedDocumentAsync(_product, "10");
        var otherWarehouse = await _sales.CreateWarehouseAsync("SECOND");
        var inOwn = Id(await InvoiceAsync(_list, _product, "10"));
        var inOther = Id(await InvoiceAsync(_list, _product, "10", warehouse: otherWarehouse));
        await PostInvoiceAsync(inOwn);
        await PostInvoiceAsync(inOther);

        var harness = _sales.Handler;
        var admin = _sales.Client;

        var blind = await LocationScopeSetup.MemberAsync(harness, admin, "Sales");
        await LocationScopeSetup.GrantAsync(harness, admin, blind.Email, ["catalog.prices.post"]);
        var reader = await LocationScopeSetup.MemberAsync(harness, admin, "Sales");
        await LocationScopeSetup.GrantAsync(harness, admin, reader.Email, ["catalog.prices.post", "sales.read"]);
        var limited = await LocationScopeSetup.MemberAsync(harness, admin, "Sales");
        await LocationScopeSetup.GrantAsync(harness, admin, limited.Email, ["catalog.prices.post", "sales.read"]);
        await LocationScopeSetup.RestrictAsync(harness, limited.Email, _warehouse);

        async Task<(string[] Ids, string Text)> RefusalAsync(HttpClient browser)
        {
            var body = await RefusedAsync(await BffHarness.PostJsonAsync(browser, $"{Documents}/{document}/unpost", new { }), "catalog.price_setting.in_use");
            var errors = body.GetProperty("errors");
            string[] ids = errors.TryGetProperty("/documentIds", out var named)
                ? [.. named.EnumerateArray().Select(id => id.GetString()!)]
                : [];
            return (ids, body.ToString());
        }

        // The total is true for everyone.
        var (blindIds, blindText) = await RefusalAsync(blind.Browser);
        Assert.Empty(blindIds);
        Assert.Contains("2 posted document(s)", blindText);
        // The row of this price document is named to whoever may unpost it; no invoice is.
        Assert.Contains("\"line\":0", blindText);
        Assert.Contains("\"blockers\":[]", blindText);
        Assert.DoesNotContain(inOwn.ToString(), blindText);

        var (readerIds, readerText) = await RefusalAsync(reader.Browser);
        Assert.Equal(new[] { inOwn.ToString(), inOther.ToString() }.Order(), readerIds.Order());
        Assert.Contains("2 posted document(s)", readerText);

        var (limitedIds, limitedText) = await RefusalAsync(limited.Browser);
        Assert.Equal([inOwn.ToString()], limitedIds);
        Assert.Contains("2 posted document(s)", limitedText);
        Assert.DoesNotContain(inOther.ToString(), limitedText);
    }

    /// <summary>
    /// The answer reads on the connection and transaction Catalog gives it, and opens none of its own (Security's LOW on PR F: under the
    /// price lock a second pooled connection could starve). Proof: a change made in the caller's open transaction, not yet committed,
    /// is seen by the answer, and a second connection would not see it.
    /// </summary>
    [Fact]
    public async Task The_dependants_answer_reads_on_the_callers_transaction()
    {
        var document = await PostedDocumentAsync(_product, "10");
        var other = Guid.NewGuid();
        var invoice = await PostedInvoiceAsync(_product, "10");

        await using var scope = _sales.Handler.Factory.Services.CreateAsyncScope();
        var answerer = scope.ServiceProvider.GetServices<IPriceDocumentDependants>().Single();
        var everything = new DependantsAccess(true, null);

        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        await using var transaction = await owner.BeginTransactionAsync(Ct);
        await TestDatabase.ExecuteAsync(owner, "ALTER TABLE sales.invoice_lines DISABLE TRIGGER USER", Ct);
        await TestDatabase.ExecuteAsync(owner, $"UPDATE sales.invoice_lines SET price_document_id = '{other}' WHERE invoice_id = '{invoice}'", Ct);

        // Seen from the caller's transaction the invoice stands on the other id now, and no longer on the document.
        Assert.Equal(1, (await answerer.PostedAsync(other, 10, everything, transaction, Ct)).Total);
        Assert.Equal(0, (await answerer.PostedAsync(document, 10, everything, transaction, Ct)).Total);
        await transaction.RollbackAsync(Ct);

        Assert.Equal(1, (await Answer(answerer, document)).Total);
    }

    private async Task<PriceDocumentDependantsResult> Answer(IPriceDocumentDependants answerer, Guid document)
    {
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        await using var transaction = await owner.BeginTransactionAsync(Ct);
        return await answerer.PostedAsync(document, 10, new DependantsAccess(true, null), transaction, Ct);
    }

    /// <summary>M45: another company's invoice that carries the same document id never blocks and is never named.</summary>
    [Fact]
    public async Task Another_companys_invoice_never_blocks_or_appears()
    {
        var document = await PostedDocumentAsync(_product, "10");

        await using var other = SalesHarness.OnHost(host.Harness, "price-mark-b");
        await other.InitializeAsync();
        var warehouse = await other.CreateWarehouseAsync();
        var customer = await other.CreateCustomerAsync();
        var product = await other.CreateProductAsync("S-9", kind: "service");
        var list = Id(await ReadAsync(await other.PostJsonAsync("/api/catalog/price-lists", new { name = "Retail", isDefault = false })));
        var invoice = Id(await ReadAsync(await other.PostJsonAsync("/api/sales/invoices", new
        {
            customerId = customer,
            issueDate = other.Today,
            warehouseId = warehouse,
            priceListId = list,
            lines = new[] { Line(product, "10") },
        })));
        Assert.Equal(HttpStatusCode.OK, (await other.PostAsync(invoice)).StatusCode);

        // The other company's posted invoice is made to carry this company's document id, as only a fault or an operator could.
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        await TestDatabase.ExecuteAsync(owner, $"ALTER TABLE sales.invoice_lines DISABLE TRIGGER USER", Ct);
        try
        {
            await TestDatabase.ExecuteAsync(owner, $"UPDATE sales.invoice_lines SET price_document_id = '{document}' WHERE invoice_id = '{invoice}'", Ct);
        }
        finally
        {
            await TestDatabase.ExecuteAsync(owner, "ALTER TABLE sales.invoice_lines ENABLE TRIGGER USER", Ct);
        }

        Assert.Equal(HttpStatusCode.OK, (await UnpostRawAsync(document)).StatusCode);
    }

    private async Task<Guid> PostedDocumentAsync(Guid product, string price, string? date = null)
    {
        var created = await ReadAsync(await _sales.PostJsonAsync(Documents, new
        {
            documentDate = date ?? _sales.Today,
            comment = "price mark",
            zeroPricesOff = true,
            priceListIds = new[] { _list },
            lines = new[] { new { productId = product, cells = new[] { new { priceListId = _list, newUnitPrice = price } } } },
        }));
        var id = Id(created);
        var posted = await _sales.PostJsonAsync($"{Documents}/{id}/post", new { });
        Assert.True(posted.StatusCode == HttpStatusCode.OK, await posted.Content.ReadAsStringAsync(Ct));
        return id;
    }

    private Task<HttpResponseMessage> UnpostRawAsync(Guid id) => _sales.PostJsonAsync($"{Documents}/{id}/unpost", new { });

    private async Task AllowPastDatesAsync() =>
        Assert.True((await _sales.PutJsonAsync("/api/catalog/price-settings", new { allowPastDates = true })).IsSuccessStatusCode);

    private async Task SetCardPriceAsync(Guid product, string unitPrice) =>
        await ReadAsync(await _sales.PutJsonAsync($"/api/catalog/price-lists/{_list}/items", new { productId = product, unitPrice, validFrom = _sales.Today }));

    private async Task<Guid> CreateListAsync(string name) =>
        Id(await ReadAsync(await _sales.PostJsonAsync("/api/catalog/price-lists", new { name, isDefault = false })));

    private static object Line(Guid product, string unitPrice) => new { productId = product, quantity = "1", unitPrice, discountPercent = "0" };

    private async Task<JsonElement> InvoiceAsync(Guid list, Guid product, string unitPrice, string? issueDate = null, Guid? warehouse = null) =>
        await ReadAsync(await _sales.PostJsonAsync("/api/sales/invoices", new
        {
            customerId = _customer,
            issueDate = issueDate ?? _sales.Today,
            warehouseId = warehouse ?? _warehouse,
            priceListId = list,
            lines = new[] { Line(product, unitPrice) },
        }));

    private async Task<JsonElement> OrderAsync(Guid list, Guid product, string unitPrice, string? orderDate = null) =>
        await ReadAsync(await _sales.PostJsonAsync("/api/sales/orders", new
        {
            customerId = _customer,
            orderDate = orderDate ?? _sales.Today,
            priceListId = list,
            lines = new[] { Line(product, unitPrice) },
        }));

    private async Task<Guid> PostedInvoiceAsync(Guid product, string unitPrice)
    {
        var invoice = Id(await InvoiceAsync(_list, product, unitPrice));
        await PostInvoiceAsync(invoice);
        return invoice;
    }

    private async Task<JsonElement> PostInvoiceAsync(Guid invoice)
    {
        var response = await _sales.PostAsync(invoice);
        var text = await response.Content.ReadAsStringAsync(Ct);
        Assert.True(response.StatusCode == HttpStatusCode.OK, text);
        return JsonDocument.Parse(text).RootElement.Clone();
    }

    private async Task<JsonElement> GetAsync(string path) => await ReadAsync(await _sales.Client.GetAsync(path, Ct));

    /// <summary>Waits until at least <paramref name="count"/> backends of this test database wait for a lock.</summary>
    private async Task WaitersAsync(int count)
    {
        await Eventually.UntilAsync(
            _ => CountAsync("SELECT count(*) FROM pg_stat_activity WHERE datname = current_database() AND wait_event_type = 'Lock'"),
            waiting => waiting >= count,
            $"{count} backend(s) waiting for a lock",
            Ct);
    }

    private async Task<long> CountAsync(string sql)
    {
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        return await TestDatabase.CountAsync(owner, sql, Ct);
    }

    private static Guid Id(JsonElement element) => element.GetProperty("id").GetGuid();

    private static async Task<JsonElement> ReadAsync(HttpResponseMessage response)
    {
        var text = await response.Content.ReadAsStringAsync(Ct);
        Assert.True(response.IsSuccessStatusCode, text);
        return JsonDocument.Parse(text).RootElement.Clone();
    }

    private static async Task<JsonElement> RefusedAsync(HttpResponseMessage response, string code)
    {
        var text = await response.Content.ReadAsStringAsync(Ct);
        Assert.True(response.StatusCode == HttpStatusCode.Conflict, text);
        var body = JsonDocument.Parse(text).RootElement.Clone();
        Assert.Equal(code, body.GetProperty("code").GetString());
        return body;
    }
}
