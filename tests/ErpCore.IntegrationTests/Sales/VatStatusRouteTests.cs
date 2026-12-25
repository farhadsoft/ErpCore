using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ErpCore.IntegrationTests.Auth;
using ErpCore.Modules.Sales.Domain;
using Npgsql;

namespace ErpCore.IntegrationTests.Sales;

/// <summary>
/// The company's VAT status through its routes (GH #89, decision 100): who reads and records it, what the history says, and a company
/// that is not a payer posting without a tax number. The company is Azerbaijani and has no VÖEN. Each test signs up its own.
/// </summary>
public sealed class VatStatusRouteTests(PostgresFixture postgres) : IClassFixture<PostgresFixture>, IAsyncLifetime
{
    private const string IssueDate = "2026-11-28";

    private const string Statuses = "/api/sales/vat-statuses";

    private SalesHarness _sales = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _sales = new SalesHarness(postgres, "vat-route", country: "AZ", currency: "AZN", taxId: null);
        await _sales.InitializeAsync();
    }

    public async ValueTask DisposeAsync() => await _sales.DisposeAsync();

    [Fact]
    public async Task With_nothing_recorded_the_company_is_a_payer_and_the_history_is_empty()
    {
        var today = await TodayStatusAsync(_sales.Client);

        Assert.Equal(_sales.Today, today.GetProperty("today").GetString());
        Assert.True(today.GetProperty("isVatPayer").GetBoolean());
        Assert.Equal(JsonValueKind.Null, today.GetProperty("since").ValueKind);
        Assert.Equal(JsonValueKind.Null, today.GetProperty("nextChange").ValueKind);
        Assert.Empty((await HistoryAsync(_sales.Client)).EnumerateArray());
    }

    [Fact]
    public async Task A_recorded_status_shows_today_and_in_the_history_with_who_recorded_it_and_in_the_audit_log()
    {
        var first = await RecordAsync("2000-01-01", isVatPayer: false);

        Assert.Equal("2000-01-01", first.GetProperty("effectiveFrom").GetString());
        Assert.False(first.GetProperty("isVatPayer").GetBoolean());
        Assert.False(first.GetProperty("replaced").GetBoolean());

        await RecordAsync(_sales.TodayPlus(10), isVatPayer: false);
        await RecordAsync(_sales.TodayPlus(10), isVatPayer: true);

        var today = await TodayStatusAsync(_sales.Client);
        Assert.False(today.GetProperty("isVatPayer").GetBoolean());
        Assert.Equal("2000-01-01", today.GetProperty("since").GetString());
        var next = today.GetProperty("nextChange");
        Assert.Equal(_sales.TodayPlus(10), next.GetProperty("effectiveFrom").GetString());
        Assert.True(next.GetProperty("isVatPayer").GetBoolean());

        var history = (await HistoryAsync(_sales.Client)).EnumerateArray()
            .Select(row => (
                row.GetProperty("effectiveFrom").GetString(),
                row.GetProperty("isVatPayer").GetBoolean(),
                row.GetProperty("replaced").GetBoolean()))
            .ToList();
        Assert.Equal(
            [(_sales.TodayPlus(10), true, false), (_sales.TodayPlus(10), false, true), ("2000-01-01", false, false)],
            history);

        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        var user = Assert.Single(await TestDatabase.StringsAsync(
            owner,
            $"SELECT user_id::text FROM identity.tenant_memberships WHERE tenant_id = '{_sales.Tenant.Value}'",
            Ct));
        Assert.Equal(user, first.GetProperty("recordedBy").GetGuid().ToString());
        Assert.Equal(
            3,
            await TestDatabase.CountAsync(
                owner,
                $"SELECT count(*) FROM audit.entries WHERE tenant_id = '{_sales.Tenant.Value}' AND entity_type = 'VatStatus' " +
                $"AND action = 'Created' AND user_id = '{user}'",
                Ct));
    }

    [Theory]
    [InlineData(null, false, "/effectiveFrom")]
    [InlineData("28.11.2026", false, "/effectiveFrom")]
    [InlineData("1999-12-31", false, "/effectiveFrom")]
    [InlineData("2026-01-01", null, "/isVatPayer")]
    public async Task A_record_without_a_usable_date_or_status_is_refused_and_nothing_is_written(
        string? effectiveFrom,
        bool? isVatPayer,
        string field)
    {
        var refused = await _sales.PostJsonAsync(Statuses, new { effectiveFrom, isVatPayer });

        var body = await refused.Content.ReadFromJsonAsync<JsonElement>(Ct);
        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        Assert.Equal("sales.request_invalid", body.GetProperty("code").GetString());
        Assert.True(body.GetProperty("errors").TryGetProperty(field, out _), body.ToString());
        Assert.Empty((await HistoryAsync(_sales.Client)).EnumerateArray());
    }

    [Fact]
    public async Task Any_member_reads_today_and_only_the_company_manager_reads_the_history_and_records()
    {
        var seller = await MemberAsync("Sales");
        var keeper = await MemberAsync("Warehouse");
        await RecordAsync("2026-01-01", isVatPayer: false);

        foreach (var member in new[] { seller, keeper })
        {
            Assert.False((await TodayStatusAsync(member)).GetProperty("isVatPayer").GetBoolean());
            Assert.Equal(HttpStatusCode.Forbidden, (await member.GetAsync(Statuses, Ct)).StatusCode);
            var refused = await BffHarness.PostJsonAsync(member, Statuses, new { effectiveFrom = "2026-02-01", isVatPayer = true });
            Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
        }

        Assert.Single((await HistoryAsync(_sales.Client)).EnumerateArray());
        Assert.Equal(HttpStatusCode.Unauthorized, (await _sales.Handler.NewBrowser().GetAsync("/api/sales/vat-status", Ct)).StatusCode);
    }

    [Fact]
    public async Task Another_company_neither_reads_nor_is_changed_by_the_history()
    {
        await using var other = SalesHarness.OnHost(_sales.Handler, "vat-route-other", country: "AZ", currency: "AZN", taxId: null);
        await other.InitializeAsync();

        await RecordAsync("2026-01-01", isVatPayer: false);

        Assert.True((await TodayStatusAsync(other.Client)).GetProperty("isVatPayer").GetBoolean());
        Assert.Empty((await HistoryAsync(other.Client)).EnumerateArray());
    }

    [Fact]
    public async Task Recording_waits_for_a_posting_that_holds_the_status()
    {
        var key = VatStatusLock.Key(_sales.Tenant);
        await using var posting = new NpgsqlConnection(_sales.Handler.OwnerConnectionString);
        await posting.OpenAsync(Ct);
        await TestDatabase.ExecuteAsync(posting, $"SELECT pg_advisory_lock_shared(hashtext('{key}'))", Ct);
        Task<HttpResponseMessage> recording;
        try
        {
            recording = _sales.PostJsonAsync(Statuses, new { effectiveFrom = "2026-01-01", isVatPayer = false });
            await Eventually.UntilAsync(
                async token =>
                {
                    var waiting = await TestDatabase.CountAsync(
                        posting,
                        $"SELECT count(*) FROM pg_locks WHERE locktype = 'advisory' AND objsubid = 1 AND objid = hashtext('{key}')::oid " +
                        $"AND NOT granted AND {TestDatabase.InThisDatabase}",
                        token);
                    Assert.False(waiting == 0 && recording.IsCompleted, "the record was written without waiting for the posting");
                    return waiting;
                },
                waiting => waiting > 0,
                "the record waiting for the posting",
                Ct);
            Assert.False(recording.IsCompleted);
        }
        finally
        {
            await TestDatabase.ExecuteAsync(posting, $"SELECT pg_advisory_unlock_shared(hashtext('{key}'))", Ct);
        }

        Assert.Equal(HttpStatusCode.Created, (await recording).StatusCode);
    }

    [Fact]
    public async Task A_company_that_is_not_a_payer_posts_without_a_tax_number_and_prints_none_for_itself()
    {
        var (warehouse, customer, product) = await StockedAsync();
        await RecordAsync("2026-01-01", isVatPayer: false);
        var draft = await _sales.DraftAsync(customer, warehouse, product, 2m, 20.00m, IssueDate);

        var preview = await PdfAsync(draft, "pdf-preview");
        JsonElement posted = default;
        await _sales.TrackedAsync(async () => posted = await _sales.PostAndReadAsync(draft));
        var pdf = await PdfAsync(draft, "pdf");

        // The journal books the whole amount to the customer and to revenue, the other pair is the cost of
        // the two units at 10, and nothing goes to VAT.
        var entries = await _sales.Client.GetFromJsonAsync<JsonElement>($"/api/ledger/entries?sourceType=sales.invoice&sourceId={draft}", Ct);
        var lines = Assert.Single(entries.GetProperty("items").EnumerateArray()).GetProperty("lines").EnumerateArray()
            .Select(line => (Debit: SalesHarness.Amount(line.GetProperty("debit")), Credit: SalesHarness.Amount(line.GetProperty("credit"))))
            .Order()
            .ToList();
        Assert.Equal([(0m, 20.00m), (0m, 40.00m), (20.00m, 0m), (40.00m, 0m)], lines);

        Assert.False(posted.GetProperty("isVatPayer").GetBoolean());
        Assert.Equal(0m, SalesHarness.Amount(posted.GetProperty("vat")));
        foreach (var text in new[] { preview, pdf })
        {
            // The one tax number on the page is the buyer's.
            Assert.Equal(1, text.Split("VÖEN").Length - 1);
            Assert.Contains("VÖEN:1111111111", text, StringComparison.Ordinal);
        }

        // Becoming a payer afterwards changes nothing on the posted invoice.
        await RecordAsync("2026-02-01", isVatPayer: true);
        var read = await _sales.Client.GetFromJsonAsync<JsonElement>($"/api/sales/invoices/{draft}", Ct);
        Assert.False(read.GetProperty("isVatPayer").GetBoolean());
        Assert.Equal(0m, SalesHarness.Amount(read.GetProperty("vat")));
        Assert.DoesNotContain("ƏDV", await PdfAsync(draft, "pdf"), StringComparison.Ordinal);

        // A credit note keeps the invoice's status, so it too needs no tax number.
        var line = read.GetProperty("lines").EnumerateArray().Single().GetProperty("id").GetGuid();
        var created = await _sales.PostJsonAsync(
            $"/api/sales/invoices/{draft}/credit-notes",
            new { issueDate = IssueDate, lines = new[] { new { invoiceLineId = line, quantity = "1" } } });
        Assert.True(created.StatusCode == HttpStatusCode.Created, await created.Content.ReadAsStringAsync(Ct));
        var note = (await created.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();
        var credited = await _sales.PostAndReadAsync(note);
        Assert.False(credited.GetProperty("isVatPayer").GetBoolean());
        Assert.Equal(0m, SalesHarness.Amount(credited.GetProperty("vat")));
    }

    [Fact]
    public async Task A_payer_still_posts_nothing_without_a_tax_number()
    {
        var (warehouse, customer, product) = await StockedAsync();
        var draft = await _sales.DraftAsync(customer, warehouse, product, 2m, 20.00m, IssueDate);

        var refused = await _sales.PostAsync(draft);

        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        Assert.Equal("sales.seller_tax_id_missing", await SalesHarness.CodeOf(refused));
    }

    [Fact]
    public async Task The_preview_and_the_draft_say_whether_they_are_priced_with_vat()
    {
        var (warehouse, customer, product) = await StockedAsync();
        var body = new
        {
            customerId = customer,
            issueDate = IssueDate,
            warehouseId = warehouse,
            lines = new[] { new { productId = product, quantity = "1", unitPrice = "20.00", discountPercent = "0" } },
        };

        Assert.True(await PreviewIsVatPayerAsync(body));
        await RecordAsync("2026-01-01", isVatPayer: false);
        Assert.False(await PreviewIsVatPayerAsync(body));

        var draft = await _sales.DraftAsync(customer, warehouse, product, 1m, 20.00m, IssueDate);
        var read = await _sales.Client.GetFromJsonAsync<JsonElement>($"/api/sales/invoices/{draft}", Ct);
        Assert.False(read.GetProperty("isVatPayer").GetBoolean());
    }

    [Fact]
    public async Task A_draft_saved_before_the_company_stopped_being_a_payer_asks_to_be_saved_again()
    {
        var (warehouse, customer, product) = await StockedAsync();
        var draft = await _sales.DraftAsync(customer, warehouse, product, 2m, 20.00m, IssueDate);
        await RecordAsync("2026-01-01", isVatPayer: false);

        // The company has no tax id and needs none now: the draft is what is out of date.
        Assert.Equal("sales.vat_status_changed", await SalesHarness.CodeOf(await _sales.PostAsync(draft)));

        var version = (await _sales.Client.GetFromJsonAsync<JsonElement>($"/api/sales/invoices/{draft}", Ct)).GetProperty("version").GetInt32();
        var saved = await _sales.PutJsonAsync(
            $"/api/sales/invoices/{draft}",
            new
            {
                customerId = customer,
                issueDate = IssueDate,
                warehouseId = warehouse,
                lines = new[] { new { productId = product, quantity = "2", unitPrice = "20.00", discountPercent = "0" } },
                version,
            });
        Assert.True(saved.StatusCode == HttpStatusCode.OK, await saved.Content.ReadAsStringAsync(Ct));
        await _sales.TrackedAsync(async () => await _sales.PostAndReadAsync(draft));
    }

    [Fact]
    public async Task A_status_dated_back_changes_no_posted_document_and_opens_no_closed_day()
    {
        var (warehouse, customer, product) = await StockedAsync();
        await RecordAsync("2026-01-01", isVatPayer: false);
        var first = await _sales.DraftAsync(customer, warehouse, product, 2m, 20.00m, IssueDate);
        await _sales.TrackedAsync(async () => await _sales.PostAndReadAsync(first));
        var waiting = await _sales.DraftAsync(customer, warehouse, product, 1m, 20.00m, IssueDate);
        var invoice = await InvoiceAsync(first);
        var printed = await PdfAsync(first, "pdf");
        var journal = await JournalAsync(first);

        // Dated before the posted invoice, in an open period: recorded. The draft priced under the old status is not posted.
        await RecordAsync("2026-02-01", isVatPayer: true);

        Assert.Equal("sales.vat_status_changed", await SalesHarness.CodeOf(await _sales.PostAsync(waiting)));

        // The same days closed, then a status dated inside them: recorded too, and the closed period stops the documents of those
        // days as it always does. The draft now agrees with the status again, so only the closed period is left to stop it.
        var closed = await _sales.PutJsonAsync("/api/identity/company/closed-until", new { closedUntil = IssueDate });
        Assert.True(closed.StatusCode == HttpStatusCode.NoContent, await closed.Content.ReadAsStringAsync(Ct));
        await RecordAsync("2026-03-01", isVatPayer: false);

        Assert.Equal("identity.period_closed", await SalesHarness.CodeOf(await _sales.PostAsync(waiting)));
        var written = await _sales.DraftInvoiceAsync(customer, warehouse, product, 1m, 20.00m, IssueDate);
        Assert.Equal("identity.period_closed", await SalesHarness.CodeOf(written));

        Assert.Equal(3, (await HistoryAsync(_sales.Client)).GetArrayLength());
        Assert.Equal(invoice, await InvoiceAsync(first));
        Assert.Equal(printed, await PdfAsync(first, "pdf"));
        Assert.Equal(journal, await JournalAsync(first));
    }

    private async Task<bool> PreviewIsVatPayerAsync(object body)
    {
        var preview = await _sales.PostJsonAsync("/api/sales/invoices/preview", body);
        Assert.True(preview.StatusCode == HttpStatusCode.OK, await preview.Content.ReadAsStringAsync(Ct));
        return (await preview.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("isVatPayer").GetBoolean();
    }

    private async Task<(Guid Warehouse, Guid Customer, Guid Product)> StockedAsync()
    {
        var warehouse = await _sales.CreateWarehouseAsync();
        var customer = await _sales.CreateCustomerAsync();
        var product = await _sales.CreateProductAsync(vatRate: "18");
        await _sales.ReceiveAsync(warehouse, product, 20m, 10.00m);
        return (warehouse, customer, product);
    }

    private async Task<HttpClient> MemberAsync(string role)
    {
        var email = $"{role}-{Guid.NewGuid():N}@example.com";
        Assert.Equal(HttpStatusCode.Created, (await BffHarness.InviteAsync(_sales.Client, email, [role])).StatusCode);
        await _sales.Handler.AcceptInvitationAsync(email);
        var browser = _sales.Handler.NewBrowser();
        await BffHarness.LoginAsync(browser, email);
        return browser;
    }

    private async Task<JsonElement> RecordAsync(string effectiveFrom, bool isVatPayer)
    {
        var response = await _sales.PostJsonAsync(Statuses, new { effectiveFrom, isVatPayer });
        Assert.True(response.StatusCode == HttpStatusCode.Created, await response.Content.ReadAsStringAsync(Ct));
        return await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
    }

    private Task<string> InvoiceAsync(Guid invoice) => _sales.Client.GetStringAsync($"/api/sales/invoices/{invoice}", Ct);

    private Task<string> JournalAsync(Guid invoice) =>
        _sales.Client.GetStringAsync($"/api/ledger/entries?sourceType=sales.invoice&sourceId={invoice}", Ct);

    private static async Task<JsonElement> TodayStatusAsync(HttpClient browser) =>
        await browser.GetFromJsonAsync<JsonElement>("/api/sales/vat-status", Ct);

    private static async Task<JsonElement> HistoryAsync(HttpClient browser) =>
        await browser.GetFromJsonAsync<JsonElement>(Statuses, Ct);

    /// <summary>The document's text without white space, so a phrase matches however the page wraps it.</summary>
    private async Task<string> PdfAsync(Guid invoice, string document)
    {
        var response = await _sales.Client.GetAsync($"/api/sales/invoices/{invoice}/{document}", Ct);
        Assert.True(response.StatusCode == HttpStatusCode.OK, await response.Content.ReadAsStringAsync(Ct));
        using var pdf = UglyToad.PdfPig.PdfDocument.Open(await response.Content.ReadAsByteArrayAsync(Ct));
        return string.Concat(pdf.GetPages().SelectMany(page => page.Letters).SelectMany(letter => letter.Value)
            .Where(character => !char.IsWhiteSpace(character)));
    }
}
