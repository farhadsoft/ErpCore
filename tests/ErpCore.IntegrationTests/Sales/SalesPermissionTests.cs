using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ErpCore.IntegrationTests.Auth;

namespace ErpCore.IntegrationTests.Sales;

/// <summary>
/// Sales is its own permission: a Warehouse member neither reads nor writes a sales document, while a Sales member creates an invoice
/// and posts it, because <c>sales.post</c> is what the posting route asks for.
/// </summary>
public sealed class SalesPermissionTests(PostgresFixture postgres) : IAsyncLifetime, IClassFixture<PostgresFixture>
{
    private SalesHarness _sales = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _sales = new SalesHarness(postgres, "sales-perm");
        await _sales.InitializeAsync();
    }

    public async ValueTask DisposeAsync() => await _sales.DisposeAsync();

    [Fact]
    public async Task A_warehouse_member_reads_and_writes_nothing_in_sales()
    {
        var warehouse = await _sales.CreateWarehouseAsync();
        await _sales.CreateCustomerAsync();
        await _sales.CreateProductAsync();

        var email = $"warehouse-{Guid.NewGuid():N}@example.com";
        Assert.Equal(HttpStatusCode.Created, (await _sales.Handler.InviteAsync(email, ["Warehouse"])).StatusCode);
        await _sales.Handler.AcceptInvitationAsync(email);

        var browser = _sales.Handler.NewBrowser();
        await BffHarness.LoginAsync(browser, email);

        Assert.Equal(HttpStatusCode.Forbidden, (await browser.GetAsync("/api/sales/invoices", Ct)).StatusCode);
        Assert.Equal(
            HttpStatusCode.Forbidden,
            (await BffHarness.PostJsonAsync(browser, "/api/sales/invoices", new { customerId = Guid.Empty, warehouseId = warehouse })).StatusCode);
    }

    [Fact]
    public async Task A_sales_member_creates_and_posts_an_invoice()
    {
        var warehouse = await _sales.CreateWarehouseAsync();
        var customer = await _sales.CreateCustomerAsync();
        var product = await _sales.CreateProductAsync();
        await _sales.ReceiveAsync(warehouse, product, 10m, 10.00m);
        var lists = await _sales.Client.GetFromJsonAsync<JsonElement>("/api/catalog/price-lists", Ct);
        var standard = lists.EnumerateArray().Single(list => list.GetProperty("isDefault").GetBoolean()).GetProperty("id").GetGuid();
        var priced = await _sales.PutJsonAsync(
            $"/api/catalog/price-lists/{standard}/items", new { productId = product, unitPrice = "20", validFrom = _sales.Today });
        Assert.Equal(HttpStatusCode.OK, priced.StatusCode);

        var email = $"sales-{Guid.NewGuid():N}@example.com";
        Assert.Equal(HttpStatusCode.Created, (await _sales.Handler.InviteAsync(email, ["Sales"])).StatusCode);
        await _sales.Handler.AcceptInvitationAsync(email);

        var browser = _sales.Handler.NewBrowser();
        await BffHarness.LoginAsync(browser, email);

        var created = await BffHarness.PostJsonAsync(
            browser,
            "/api/sales/invoices",
            new
            {
                customerId = customer,
                issueDate = _sales.Today,
                warehouseId = warehouse,
                lines = new[] { new { productId = product, quantity = "1", unitPrice = "20.00", discountPercent = "0" } },
            });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var invoice = (await created.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();

        var posted = await BffHarness.PostJsonAsync(browser, $"/api/sales/invoices/{invoice}/post", new { });
        Assert.Equal(HttpStatusCode.OK, posted.StatusCode);
        Assert.Equal($"FV/{_sales.Today[..4]}/0001", (await posted.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("number").GetString());
    }

    [Fact]
    public async Task A_sales_member_credits_a_return_but_not_a_price()
    {
        var warehouse = await _sales.CreateWarehouseAsync();
        var customer = await _sales.CreateCustomerAsync();
        var product = await _sales.CreateProductAsync();
        await _sales.ReceiveAsync(warehouse, product, 3m, 10.00m);

        // The owner posts the invoice and drafts both notes; a seller holds sales.credit but not sales.credit_price.
        var invoice = await _sales.DraftAsync(customer, warehouse, product, 3m, 20.00m);
        var postedInvoice = await _sales.PostAndReadAsync(invoice);
        var invoiceLine = postedInvoice.GetProperty("lines").EnumerateArray().Single().GetProperty("id").GetGuid();
        var drafted = await _sales.Handler.PostJsonAsync(
            $"/api/sales/invoices/{invoice}/credit-notes",
            new { kind = "price", issueDate = _sales.Today, lines = new[] { new { invoiceLineId = invoiceLine, newUnitPrice = "18.00" } } });
        Assert.Equal(HttpStatusCode.Created, drafted.StatusCode);
        var priceNote = (await drafted.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();

        var sales = await MemberAsync("sales", "Sales");
        var refusedCreate = await BffHarness.PostJsonAsync(
            sales,
            $"/api/sales/invoices/{invoice}/credit-notes",
            new { kind = "price", issueDate = _sales.Today, lines = new[] { new { invoiceLineId = invoiceLine, newUnitPrice = "18.00" } } });
        Assert.Equal(HttpStatusCode.Forbidden, refusedCreate.StatusCode);
        Assert.Equal("sales.credit_price_required", await SalesHarness.CodeOf(refusedCreate));

        var refusedPost = await BffHarness.PostJsonAsync(sales, $"/api/sales/invoices/{priceNote}/post", new { });
        Assert.Equal(HttpStatusCode.Forbidden, refusedPost.StatusCode);
        Assert.Equal("sales.credit_price_required", await SalesHarness.CodeOf(refusedPost));

        var returned = await BffHarness.PostJsonAsync(
            sales,
            $"/api/sales/invoices/{invoice}/credit-notes",
            new { issueDate = _sales.Today, lines = new[] { new { invoiceLineId = invoiceLine, quantity = "1" } } });
        Assert.Equal(HttpStatusCode.Created, returned.StatusCode);
        var returnNote = (await returned.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();
        var posted = await BffHarness.PostJsonAsync(sales, $"/api/sales/invoices/{returnNote}/post", new { });
        Assert.Equal(HttpStatusCode.OK, posted.StatusCode);
        Assert.Equal($"KOR/{_sales.Today[..4]}/0001", (await posted.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("number").GetString());
    }

    /// <summary>An invited member with the given role, signed in from their own browser.</summary>
    private async Task<HttpClient> MemberAsync(string prefix, string role)
    {
        var email = $"{prefix}-{Guid.NewGuid():N}@example.com";
        Assert.Equal(HttpStatusCode.Created, (await _sales.Handler.InviteAsync(email, [role])).StatusCode);
        await _sales.Handler.AcceptInvitationAsync(email);
        var browser = _sales.Handler.NewBrowser();
        await BffHarness.LoginAsync(browser, email);
        return browser;
    }
}
