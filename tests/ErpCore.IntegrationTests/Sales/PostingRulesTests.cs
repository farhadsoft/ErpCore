using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace ErpCore.IntegrationTests.Sales;

/// <summary>
/// The posting rules Q18, Q23 and Q24 through the API: no issue date in the future, no issue date before the last posted document of
/// the same kind, a Polish sale date at most 60 days after the issue date, a seller tax id where the document prints one, and the
/// country's base currency. Each refusal happens before the ledger and leaves the number series without a gap.
/// </summary>
public sealed class PostingRulesTests(PostgresFixture postgres) : IAsyncLifetime, IClassFixture<PostgresFixture>
{
    private SalesHarness _sales = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _sales = new SalesHarness(postgres, "sales-rules");
        await _sales.InitializeAsync();
    }

    public async ValueTask DisposeAsync() => await _sales.DisposeAsync();

    [Fact]
    public async Task A_future_issue_date_is_refused()
    {
        var (invoice, _) = await DraftAsync(await SetupAsync(), issueDate: _sales.TodayPlus(1));

        var refused = await _sales.PostAsync(invoice);

        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        Assert.Equal("sales.issue_date_out_of_order", await SalesHarness.CodeOf(refused));
    }

    [Fact]
    public async Task An_out_of_order_issue_date_is_refused_and_releases_the_number()
    {
        var setup = await SetupAsync();
        var (first, _) = await DraftAsync(setup);
        Assert.Equal("FV/2026/0001", (await _sales.PostAndReadAsync(first)).GetProperty("number").GetString());

        var (earlier, _) = await DraftAsync(setup, issueDate: "2026-11-20");
        var refused = await _sales.PostAsync(earlier);

        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        Assert.Equal("sales.issue_date_before_last", await SalesHarness.CodeOf(refused));
        Assert.Equal("2026-11-28", await LastDateOf(refused));
        Assert.Equal("FV/2026/0001", JsonDocument.Parse(await refused.Content.ReadAsStringAsync(Ct)).RootElement.GetProperty("lastNumber").GetString());

        var (next, _) = await DraftAsync(setup);
        Assert.Equal("FV/2026/0002", (await _sales.PostAndReadAsync(next)).GetProperty("number").GetString());
    }

    [Fact]
    public async Task Ordering_is_per_series_year_so_a_december_document_can_follow_a_january_one()
    {
        var setup = await SetupAsync(received: "2025-12-01");
        var (december, _) = await DraftAsync(setup, issueDate: "2025-12-30");
        Assert.Equal("FV/2025/0001", (await _sales.PostAndReadAsync(december)).GetProperty("number").GetString());

        var (january, _) = await DraftAsync(setup, issueDate: "2026-01-05");
        Assert.Equal("FV/2026/0001", (await _sales.PostAndReadAsync(january)).GetProperty("number").GetString());

        // The same 2026 series cannot then take an earlier date...
        var (early, _) = await DraftAsync(setup, issueDate: "2026-01-02");
        var refused = await _sales.PostAsync(early);
        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        Assert.Equal("sales.issue_date_before_last", await SalesHarness.CodeOf(refused));
        Assert.Equal("2026-01-05", await LastDateOf(refused));

        // ...while the 2025 series continues in its own order.
        var (later2025, _) = await DraftAsync(setup, issueDate: "2025-12-31");
        Assert.Equal("FV/2025/0002", (await _sales.PostAndReadAsync(later2025)).GetProperty("number").GetString());
    }

    [Fact]
    public async Task A_credit_note_draft_older_than_the_latest_posted_credit_note_says_to_make_a_new_one()
    {
        var setup = await SetupAsync();
        var (invoice, _) = await DraftAsync(setup, issueDate: "2026-11-20");
        var posted = await _sales.PostAndReadAsync(invoice);
        var line = posted.GetProperty("lines").EnumerateArray().Single().GetProperty("id").GetGuid();

        async Task<Guid> CreditDraftAsync(string issueDate)
        {
            var created = await _sales.Handler.PostJsonAsync(
                $"/api/sales/invoices/{invoice}/credit-notes",
                new { issueDate, lines = new[] { new { invoiceLineId = line, quantity = "0.25" } } });
            Assert.Equal(HttpStatusCode.Created, created.StatusCode);
            return (await created.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();
        }

        var older = await CreditDraftAsync("2026-11-21");
        await _sales.PostAndReadAsync(await CreditDraftAsync("2026-11-28"));

        var refused = await _sales.PostAsync(older);

        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        Assert.Equal("sales.credit_note_date_before_last", await SalesHarness.CodeOf(refused));
        Assert.Equal("2026-11-28", await LastDateOf(refused));
    }

    [Fact]
    public async Task A_sale_date_more_than_sixty_days_after_the_issue_date_is_refused_in_Poland()
    {
        // 27 January is day 60 after 28 November: allowed. A day later is refused.
        var setup = await SetupAsync();
        var (boundary, _) = await DraftAsync(setup, saleDate: "2027-01-27");
        Assert.Equal(HttpStatusCode.OK, (await _sales.PostAsync(boundary)).StatusCode);

        var (tooLate, _) = await DraftAsync(setup, saleDate: "2027-01-28");
        var refused = await _sales.PostAsync(tooLate);

        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        var body = await refused.Content.ReadFromJsonAsync<JsonElement>(Ct);
        Assert.Equal("sales.sale_date_out_of_range", body.GetProperty("code").GetString());
        // What was written, against what is allowed, and the field it is in (decision 174).
        Assert.Equal("2027-01-28", body.GetProperty("saleDate").GetString());
        Assert.Equal("2026-11-28", body.GetProperty("issueDate").GetString());
        Assert.Equal("2027-01-27", body.GetProperty("latestSaleDate").GetString());
        Assert.True(body.GetProperty("errors").TryGetProperty("/saleDate", out _));
    }

    [Fact]
    public async Task An_exemption_basis_that_is_not_accepted_points_at_its_field()
    {
        var setup = await SetupAsync();

        var refused = await _sales.DraftInvoiceAsync(
            setup.Customer, setup.Warehouse, setup.Product, 1m, 20.00m, exemptionBasis: new string('a', 201));

        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        var body = await refused.Content.ReadFromJsonAsync<JsonElement>(Ct);
        Assert.Equal("sales.exemption_basis_invalid", body.GetProperty("code").GetString());
        Assert.True(body.GetProperty("errors").TryGetProperty("/exemptionBasis", out _));
    }

    [Fact]
    public async Task Posting_without_a_seller_tax_id_is_refused()
    {
        var (invoice, _) = await DraftAsync(await SetupAsync());

        var cleared = await _sales.Handler.PutJsonAsync("/api/identity/company", new { name = "Acme", taxId = (string?)null });
        Assert.Equal(HttpStatusCode.NoContent, cleared.StatusCode);

        var refused = await _sales.PostAsync(invoice);

        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        Assert.Equal("sales.seller_tax_id_missing", await SalesHarness.CodeOf(refused));
    }

    [Fact]
    public async Task Posting_refuses_a_base_currency_that_is_not_the_country_currency()
    {
        // PL with EUR is accepted at sign-up, and posting refuses it until foreign-currency documents exist.
        await using var euros = new SalesHarness(postgres, "sales-eur", currency: "EUR");
        await euros.InitializeAsync();
        var warehouse = await euros.CreateWarehouseAsync();
        var customer = await euros.CreateCustomerAsync();
        var product = await euros.CreateProductAsync();
        await euros.ReceiveAsync(warehouse, product, 1m, 10.00m);
        var invoice = await euros.DraftAsync(customer, warehouse, product, 1m, 20.00m);

        var refused = await euros.PostAsync(invoice);

        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        Assert.Equal("sales.base_currency_invalid", await SalesHarness.CodeOf(refused));
    }

    private static async Task<string?> LastDateOf(HttpResponseMessage response) =>
        (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).TryGetProperty("lastDate", out var day) ? day.GetString() : null;

    private sealed record Setup(Guid Warehouse, Guid Customer, Guid Product);

    /// <summary>The warehouse, customer, product and stock every draft in one test shares.</summary>
    private async Task<Setup> SetupAsync(string? received = null)
    {
        var warehouse = await _sales.CreateWarehouseAsync();
        var customer = await _sales.CreateCustomerAsync();
        var product = await _sales.CreateProductAsync();
        await _sales.ReceiveAsync(warehouse, product, 10m, 10.00m, received);
        return new Setup(warehouse, customer, product);
    }

    /// <summary>A draft for the shared setup, read back so the caller can inspect it.</summary>
    private async Task<(Guid Invoice, JsonElement Draft)> DraftAsync(
        Setup setup,
        string issueDate = "2026-11-28",
        string? saleDate = null)
    {
        var invoice = await _sales.DraftAsync(setup.Customer, setup.Warehouse, setup.Product, 1m, 20.00m, issueDate, saleDate);
        var draft = await _sales.Client.GetFromJsonAsync<JsonElement>($"/api/sales/invoices/{invoice}", Ct);
        return (invoice, draft);
    }
}
