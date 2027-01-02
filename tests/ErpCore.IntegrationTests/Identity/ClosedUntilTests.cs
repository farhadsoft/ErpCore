using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ErpCore.IntegrationTests.Auth;
using ErpCore.IntegrationTests.Payments;
using ErpCore.IntegrationTests.Sales;
using Npgsql;

namespace ErpCore.IntegrationTests.Identity;

/// <summary>
/// "Closed until" (GH #786): a company closes its books through a day before today, and no dated path then accepts that day or an
/// earlier one. The clock stands at 20:30 UTC on 31 December: still 31 December for the Polish company of these tests, already
/// 1 January in Baku. The permission itself is held by <see cref="PermissionMatrixTests"/>.
/// </summary>
public sealed class ClosedUntilTests(PostgresFixture postgres) : IAsyncLifetime, IClassFixture<PostgresFixture>
{
    private const string ClosedPath = "/api/identity/company/closed-until";

    // A New Year still to come: the sign-in cookie expires by this clock, and the test client reads that expiry by the real one.
    private static readonly int Year = DateTime.UtcNow.Year + 1;

    private static readonly DateTimeOffset Now = new(Year, 12, 31, 20, 30, 0, TimeSpan.Zero);

    /// <summary>The Polish company's today.</summary>
    private static readonly DateOnly Today = new(Year, 12, 31);

    /// <summary>The day the tests close through.</summary>
    private static readonly DateOnly Closed = Today.AddDays(-10);

    private static readonly DateOnly Before = Closed.AddDays(-5);

    private static readonly DateOnly Open = Closed.AddDays(1);

    private BffHarness _harness = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _harness = new BffHarness(postgres, now: Now);
        await _harness.InitializeAsync();
    }

    public async ValueTask DisposeAsync() => await _harness.DisposeAsync();

    [Fact]
    public async Task Only_a_day_before_today_can_be_closed()
    {
        await using var company = await CompanyAsync();

        foreach (var body in new object[]
        {
            new { closedUntil = Text(Today) },
            new { closedUntil = Text(Today.AddDays(1)) },
            new { closedUntil = "31.12.2026" },
            new { closedUntil = "1999-12-31" },
            new { closedUntil = "0202-05-01" },
            new { closedUntil = "0001-01-01" },
            new { closedUntil = "" },
            new { closedUntil = 5 },
            new { },
        })
        {
            var refused = await company.PutJsonAsync(ClosedPath, body);
            Assert.Equal("identity.closed_until_invalid", await SalesHarness.CodeOf(refused));
            Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        }

        Assert.Null(await ClosedUntilAsync(company));
        await CloseAsync(company, Today.AddDays(-1));
        Assert.Equal(Text(Today.AddDays(-1)), await ClosedUntilAsync(company));
    }

    [Fact]
    public async Task The_earliest_day_that_can_be_closed_is_the_first_of_january_2000()
    {
        await using var company = await CompanyAsync();

        await CloseAsync(company, Today.AddDays(-1));
        var refused = await company.PutJsonAsync(ClosedPath, new { closedUntil = "1999-12-31" });
        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        Assert.Equal("identity.closed_until_invalid", await SalesHarness.CodeOf(refused));
        Assert.Equal(Text(Today.AddDays(-1)), await ClosedUntilAsync(company));

        await CloseAsync(company, new DateOnly(2000, 1, 1));
        Assert.Equal("2000-01-01", await ClosedUntilAsync(company));
    }

    [Fact]
    public async Task Setting_moving_back_and_clearing_the_day_are_audited_with_the_old_and_new_value()
    {
        await using var company = await CompanyAsync();

        await CloseAsync(company, Closed);
        await CloseAsync(company, Before);
        await CloseAsync(company, day: null);

        Assert.Null(await ClosedUntilAsync(company));
        await using var owner = await OwnerAsync();
        var rows = await TestDatabase.StringsAsync(
            owner,
            $"SELECT changes::text FROM audit.entries WHERE entity_type = 'identity.company' AND action = 'closed_updated' AND tenant_id = '{company.Tenant.Value}'",
            Ct);
        // The clock stands still, so the rows are told apart by their values, not their order.
        Assert.Equal(
            new[] { $"|{Text(Closed)}", $"{Text(Closed)}|{Text(Before)}", $"{Text(Before)}|" }.Order(StringComparer.Ordinal),
            rows.Select(Change).Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task A_receipt_dated_in_the_closed_period_is_refused_and_another_company_is_not()
    {
        await using var company = await CompanyAsync();
        await using var neighbour = await CompanyAsync();
        var warehouse = await company.CreateWarehouseAsync();
        var product = await company.CreateProductAsync();
        await CloseAsync(company, Closed);

        foreach (var date in new[] { Before, Closed })
        {
            var refused = await ReceiptAsync(company, warehouse, product, date);
            Assert.Equal("identity.period_closed", await SalesHarness.CodeOf(refused));
            var problem = await refused.Content.ReadFromJsonAsync<JsonElement>(Ct);
            Assert.Equal(Text(Closed), problem.GetProperty("closedUntil").GetString());
            Assert.True(problem.GetProperty("errors").TryGetProperty("/documentDate", out _));
        }

        Assert.Equal(0m, await company.StockAsync(warehouse, product));
        Assert.Equal(HttpStatusCode.Created, (await ReceiptAsync(company, warehouse, product, Open)).StatusCode);

        var theirs = await neighbour.CreateWarehouseAsync();
        var theirProduct = await neighbour.CreateProductAsync();
        Assert.Equal(HttpStatusCode.Created, (await ReceiptAsync(neighbour, theirs, theirProduct, Closed)).StatusCode);
    }

    [Fact]
    public async Task A_stock_posting_with_no_date_of_its_own_is_refused_when_the_companys_today_is_closed()
    {
        await using var company = await CompanyAsync();
        var warehouse = await company.CreateWarehouseAsync();
        var product = await company.CreateProductAsync();
        Assert.Equal(HttpStatusCode.Created, (await ReceiptAsync(company, warehouse, product, date: null)).StatusCode);
        await CloseOverZoneChangeAsync(company);

        var receipt = await ReceiptAsync(company, warehouse, product, date: null);
        Assert.Equal("identity.period_closed", await SalesHarness.CodeOf(receipt));
        var issue = await company.PostJsonAsync(
            "/api/inventory/issues", new { warehouseId = warehouse, lines = new[] { new { productId = product, quantity = "1" } } });
        Assert.Equal("identity.period_closed", await SalesHarness.CodeOf(issue));
        var count = await company.PostJsonAsync(
            "/api/inventory/counts", new { warehouseId = warehouse, lines = new[] { new { productId = product, countedQuantity = "3" } } });
        var countId = (await count.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();
        var posted = await company.PostJsonAsync($"/api/inventory/counts/{countId}/post", new { });
        Assert.Equal("identity.period_closed", await SalesHarness.CodeOf(posted));

        Assert.Equal(1m, await company.StockAsync(warehouse, product));
    }

    [Fact]
    public async Task No_invoice_is_created_or_moved_into_the_closed_period()
    {
        await using var company = await CompanyAsync();
        var (warehouse, customer, product) = await StockedAsync(company);
        var order = await OrderAsync(company, customer, product);
        var draft = await DraftAsync(company, customer, warehouse, product, Open);
        await CloseAsync(company, Closed);

        var created = await company.DraftInvoiceAsync(customer, warehouse, product, 1m, 20m, Text(Closed));
        Assert.Equal("identity.period_closed", await SalesHarness.CodeOf(created));

        var converted = await company.PostJsonAsync(
            $"/api/sales/orders/{order}/invoice", new { issueDate = Text(Closed), warehouseId = warehouse });
        Assert.Equal("identity.period_closed", await SalesHarness.CodeOf(converted));

        var before = await InvoiceAsync(company, draft);
        var moved = await company.PutJsonAsync(
            $"/api/sales/invoices/{draft}",
            new
            {
                customerId = customer,
                issueDate = Text(Closed),
                saleDate = (string?)null,
                warehouseId = warehouse,
                version = before.GetProperty("version").GetInt32(),
                lines = new[] { new { productId = product, quantity = "1", unitPrice = "20.00", discountPercent = "0" } },
            });
        Assert.Equal("identity.period_closed", await SalesHarness.CodeOf(moved));
        Assert.Equal(Text(Open), (await InvoiceAsync(company, draft)).GetProperty("issueDate").GetString());

        await using var owner = await OwnerAsync();
        Assert.Equal(1, await TestDatabase.CountAsync(owner, $"SELECT count(*) FROM sales.invoices WHERE tenant_id = '{company.Tenant.Value}'", Ct));
        Assert.Equal(HttpStatusCode.OK, (await company.PostAsync(draft)).StatusCode);
    }

    [Fact]
    public async Task A_draft_written_before_the_closing_cannot_be_posted_and_stays_a_draft()
    {
        await using var company = await CompanyAsync();
        var (warehouse, customer, product) = await StockedAsync(company);
        var invoice = await DraftAsync(company, customer, warehouse, product, Before);
        var posted = await DraftAsync(company, customer, warehouse, product, Before);
        var line = (await company.PostAndReadAsync(posted)).GetProperty("lines").EnumerateArray().Single().GetProperty("id").GetGuid();
        var note = await CreditNoteAsync(company, posted, line, Before);
        var noteId = (await note.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();
        var stock = await company.StockAsync(warehouse, product);
        await CloseAsync(company, Closed);

        foreach (var (id, code) in new[] { (invoice, "identity.period_closed"), (noteId, "sales.credit_note_period_closed") })
        {
            var refused = await company.PostAsync(id);
            Assert.Equal(code, await SalesHarness.CodeOf(refused));
            Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
            Assert.Equal("draft", (await InvoiceAsync(company, id)).GetProperty("status").GetString());
            var problem = await refused.Content.ReadFromJsonAsync<JsonElement>(Ct);
            Assert.Equal(Text(Closed), problem.GetProperty("closedUntil").GetString());
            if (id == noteId)
            {
                // Decision 174 (ERPCO-1070): which document, of what date, and what to do.
                Assert.Contains($"The credit note of {Text(Before)} was not posted", problem.GetRawText(), StringComparison.Ordinal);
                Assert.Contains("mark this one for deletion", problem.GetRawText(), StringComparison.Ordinal);
            }
        }

        Assert.Equal(stock, await company.StockAsync(warehouse, product));
    }

    [Fact]
    public async Task A_credit_note_takes_the_invoices_date_only_while_that_date_is_open()
    {
        await using var company = await CompanyAsync();
        var (warehouse, customer, product) = await StockedAsync(company);
        var old = await DraftAsync(company, customer, warehouse, product, Before);
        var oldLine = (await company.PostAndReadAsync(old)).GetProperty("lines").EnumerateArray().Single().GetProperty("id").GetGuid();
        var recent = await DraftAsync(company, customer, warehouse, product, Open);
        var recentLine = (await company.PostAndReadAsync(recent)).GetProperty("lines").EnumerateArray().Single().GetProperty("id").GetGuid();
        await CloseAsync(company, Closed);

        Assert.Equal("identity.period_closed", await SalesHarness.CodeOf(await CreditNoteAsync(company, old, oldLine, date: null)));
        Assert.Equal("identity.period_closed", await SalesHarness.CodeOf(await CreditNoteAsync(company, old, oldLine, Closed)));
        Assert.Equal(HttpStatusCode.Created, (await CreditNoteAsync(company, old, oldLine, Open)).StatusCode);

        var defaulted = await CreditNoteAsync(company, recent, recentLine, date: null);
        Assert.Equal(HttpStatusCode.Created, defaulted.StatusCode);
        Assert.Equal(Text(Open), (await defaulted.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("issueDate").GetString());
    }

    [Fact]
    public async Task A_payment_and_a_ledger_reversal_cannot_be_dated_in_the_closed_period()
    {
        await using var company = await CompanyAsync();
        var (warehouse, customer, product) = await StockedAsync(company);
        var invoice = await DraftAsync(company, customer, warehouse, product, Before);
        await company.TrackedAsync(async () => await company.PostAndReadAsync(invoice));
        var entries = await company.Client.GetFromJsonAsync<JsonElement>(
            $"/api/ledger/entries?sourceType=sales.invoice&sourceId={invoice}", Ct);
        var entry = entries.GetProperty("items")[0].GetProperty("id").GetGuid();
        await CloseAsync(company, Closed);

        var paid = await PaymentAsync(company, invoice, Closed);
        await AssertClosedAsync(paid, "/paymentDate");
        var reversed = await company.PostJsonAsync($"/api/ledger/entries/{entry}/reverse", new { date = Text(Closed) });
        Assert.Equal("identity.period_closed", await SalesHarness.CodeOf(reversed));
        Assert.Equal(Text(Closed), (await reversed.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("closedUntil").GetString());

        await using var owner = await OwnerAsync();
        Assert.Equal(0, await TestDatabase.CountAsync(owner, $"SELECT count(*) FROM payments.payments WHERE tenant_id = '{company.Tenant.Value}'", Ct));
        Assert.Equal(0, await TestDatabase.CountAsync(owner, $"SELECT count(*) FROM ledger.journal_entries WHERE tenant_id = '{company.Tenant.Value}' AND reverses_entry_id IS NOT NULL", Ct));

        Assert.Equal(HttpStatusCode.Created, (await PaymentAsync(company, invoice, Open)).StatusCode);
        var accepted = await company.PostJsonAsync($"/api/ledger/entries/{entry}/reverse", new { date = Text(Open) });
        Assert.Equal(HttpStatusCode.OK, accepted.StatusCode);
    }

    [Fact]
    public async Task A_refund_cannot_be_dated_in_the_closed_period()
    {
        await using var company = await CompanyAsync();
        var (invoice, _) = await OwedAsync(company);
        await CloseAsync(company, Closed);

        await AssertClosedAsync(await RefundAsync(company, invoice, Closed), "/refundDate");
        Assert.Equal((0, 0), await RefundsAndEntriesAsync(company));

        await company.TrackedAsync(async () => await CreatedAsync(RefundAsync(company, invoice, Open)));
        Assert.Equal((1, 1), await RefundsAndEntriesAsync(company));
    }

    [Fact]
    public async Task Cash_is_not_given_back_while_the_companys_today_is_closed()
    {
        await using var company = await CompanyAsync();
        var (invoice, _) = await OwedAsync(company);
        await CloseOverZoneChangeAsync(company);

        // The server writes the date of a cash refund, so no field of the request is at fault.
        await AssertClosedAsync(await RefundAsync(company, invoice, date: null), field: null, Today);
        Assert.Equal((0, 0), await RefundsAndEntriesAsync(company));
    }

    [Fact]
    public async Task The_undo_of_a_payment_cannot_be_dated_in_the_closed_period()
    {
        await using var company = await CompanyAsync();
        var (_, payment) = await OwedAsync(company, credited: false);
        await CloseAsync(company, Closed);

        await AssertClosedAsync(await UndoAsync(company, "payments", payment, Closed), "/date");
        Assert.Equal(0, await UndoneAsync(company, "payments"));

        await CreatedAsync(UndoAsync(company, "payments", payment, Open));
        Assert.Equal(1, await UndoneAsync(company, "payments"));
    }

    [Fact]
    public async Task The_undo_of_a_refund_cannot_be_dated_in_the_closed_period()
    {
        await using var company = await CompanyAsync();
        var (invoice, _) = await OwedAsync(company);
        var refund = await CreatedAsync(RefundAsync(company, invoice, Before));
        await CloseAsync(company, Closed);

        await AssertClosedAsync(await UndoAsync(company, "refunds", refund, Closed), "/date");
        Assert.Equal(0, await UndoneAsync(company, "refunds"));

        await CreatedAsync(UndoAsync(company, "refunds", refund, Open));
        Assert.Equal(1, await UndoneAsync(company, "refunds"));
    }

    [Fact]
    public async Task An_expense_and_its_undo_cannot_be_dated_in_the_closed_period()
    {
        await using var company = await CompanyAsync();
        await company.MapExpensesAsync();
        var early = await company.SpentAsync(Text(Before));
        await CloseAsync(company, Closed);

        await AssertClosedAsync(await company.ExpenseAsync(Text(Closed)), "/date");
        await AssertClosedAsync(await company.UndoExpenseAsync(early, Text(Closed)), "/date");
        Assert.Equal(1, await ExpenseRowsAsync(company));

        await CreatedAsync(company.ExpenseAsync(Text(Open)));
        await CreatedAsync(company.UndoExpenseAsync(early, Text(Open)));
        Assert.Equal(3, await ExpenseRowsAsync(company));
    }

    [Fact]
    public async Task A_refused_posting_retried_after_the_closing_keeps_its_closed_date()
    {
        await using var company = await CompanyAsync();
        var (warehouse, customer, product) = await StockedAsync(company);
        // The first entry imports the chart; the account remapped below must not race that import.
        var first = await DraftAsync(company, customer, warehouse, product, Before);
        await company.TrackedAsync(async () => await company.PostAndReadAsync(first));
        var account = await company.PostJsonAsync(
            "/api/ledger/accounts", new { code = "999", name = "Inactive VAT", type = "liability", parentCode = (string?)null });
        Assert.Equal(HttpStatusCode.Created, account.StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await company.PutJsonAsync("/api/ledger/roles/vat_output", new { accountCode = "999" })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await company.PutJsonAsync("/api/ledger/accounts/999", new { name = "Inactive VAT", isActive = false })).StatusCode);
        var invoice = await DraftAsync(company, customer, warehouse, product, Before);
        await company.TrackedAsync(async () => await company.PostAndReadAsync(invoice));
        var failures = await company.Client.GetFromJsonAsync<JsonElement>("/api/ledger/posting-failures?unresolved=true", Ct);
        var failure = Assert.Single(failures.EnumerateArray()).GetProperty("id").GetGuid();

        await CloseAsync(company, Closed);
        Assert.Equal(HttpStatusCode.OK, (await company.PutJsonAsync("/api/ledger/roles/vat_output", new { accountCode = "221" })).StatusCode);
        var retried = await company.PostJsonAsync($"/api/ledger/posting-failures/{failure}/retry", new { });
        Assert.True(retried.IsSuccessStatusCode, await retried.Content.ReadAsStringAsync(Ct));

        var entries = await company.Client.GetFromJsonAsync<JsonElement>(
            $"/api/ledger/entries?sourceType=sales.invoice&sourceId={invoice}", Ct);
        Assert.Equal(Text(Before), Assert.Single(entries.GetProperty("items").EnumerateArray()).GetProperty("date").GetString());
    }

    private async Task<SalesHarness> CompanyAsync()
    {
        var company = SalesHarness.OnHost(_harness, "closed-until");
        await company.InitializeAsync();
        return company;
    }

    private static async Task<(Guid Warehouse, Guid Customer, Guid Product)> StockedAsync(SalesHarness company)
    {
        var warehouse = await company.CreateWarehouseAsync();
        var customer = await company.CreateCustomerAsync();
        var product = await company.CreateProductAsync();
        await company.ReceiveAsync(warehouse, product, 20m, 10m);
        return (warehouse, customer, product);
    }

    /// <summary>
    /// Leaves the company's today closed, the only way there is: at this instant Baku is a day ahead, so there yesterday is 31
    /// December; back in UTC, 31 December is today and already closed.
    /// </summary>
    private static async Task CloseOverZoneChangeAsync(SalesHarness company)
    {
        Assert.Equal(HttpStatusCode.NoContent, (await company.PutJsonAsync("/api/identity/company/time-zone", new { timeZone = "Asia/Baku" })).StatusCode);
        await CloseAsync(company, Today);
        Assert.Equal(HttpStatusCode.NoContent, (await company.PutJsonAsync("/api/identity/company/time-zone", new { timeZone = "UTC" })).StatusCode);
    }

    private static async Task CloseAsync(SalesHarness company, DateOnly? day)
    {
        var response = await company.PutJsonAsync(ClosedPath, new { closedUntil = day is { } chosen ? Text(chosen) : null });
        Assert.True(response.StatusCode == HttpStatusCode.NoContent, await response.Content.ReadAsStringAsync(Ct));
    }

    private static async Task<string?> ClosedUntilAsync(SalesHarness company) =>
        (await company.Client.GetFromJsonAsync<JsonElement>("/api/identity/company/calendar", Ct)).GetProperty("closedUntil").GetString();

    private static string Text(DateOnly date) => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    /// <summary>One audit row's "old|new", with nothing for a day that was not set.</summary>
    private static string Change(string changes)
    {
        using var json = JsonDocument.Parse(changes);
        var change = json.RootElement.EnumerateArray().Single(item => item.GetProperty("field").GetString() == "closedUntil");
        static string? Value(JsonElement change, string name) => change.TryGetProperty(name, out var value) ? value.GetString() : null;
        return $"{Value(change, "old")}|{Value(change, "new")}";
    }

    private static Task<HttpResponseMessage> ReceiptAsync(SalesHarness company, Guid warehouse, Guid product, DateOnly? date) =>
        company.PostJsonAsync(
            "/api/inventory/receipts",
            new
            {
                warehouseId = warehouse,
                documentDate = date is { } chosen ? Text(chosen) : null,
                lines = new[] { new { productId = product, quantity = "1", unitCost = "10" } },
            });

    private static Task<Guid> DraftAsync(SalesHarness company, Guid customer, Guid warehouse, Guid product, DateOnly date) =>
        company.DraftAsync(customer, warehouse, product, 1m, 20m, Text(date));

    private static async Task<JsonElement> InvoiceAsync(SalesHarness company, Guid id) =>
        await company.Client.GetFromJsonAsync<JsonElement>($"/api/sales/invoices/{id}", Ct);

    private static async Task<Guid> OrderAsync(SalesHarness company, Guid customer, Guid product)
    {
        var response = await company.PostJsonAsync(
            "/api/sales/orders",
            new
            {
                customerId = customer,
                orderDate = Text(Open),
                lines = new[] { new { productId = product, quantity = "1", unitPrice = "20.00", discountPercent = "0" } },
            });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();
    }

    private static Task<HttpResponseMessage> CreditNoteAsync(SalesHarness company, Guid invoice, Guid line, DateOnly? date) =>
        company.PostJsonAsync(
            $"/api/sales/invoices/{invoice}/credit-notes",
            new { issueDate = date is { } chosen ? Text(chosen) : null, lines = new[] { new { invoiceLineId = line, quantity = "1" } } });

    private static Task<HttpResponseMessage> PaymentAsync(SalesHarness company, Guid invoice, DateOnly date) =>
        company.PostJsonAsync(
            "/api/payments/payments",
            new { invoiceId = invoice, amount = "1.00", method = "bank", paymentDate = Text(date) });

    /// <summary>An invoice with 1.00 paid and, unless <paramref name="credited"/> is false, returned in full, all dated before the closing.</summary>
    private static async Task<(Guid Invoice, Guid Payment)> OwedAsync(SalesHarness company, bool credited = true)
    {
        var (warehouse, customer, product) = await StockedAsync(company);
        var invoice = await DraftAsync(company, customer, warehouse, product, Before);
        var line = (await company.PostAndReadAsync(invoice)).GetProperty("lines").EnumerateArray().Single().GetProperty("id").GetGuid();
        var payment = await CreatedAsync(PaymentAsync(company, invoice, Before));
        if (credited)
        {
            var note = await CreatedAsync(CreditNoteAsync(company, invoice, line, Before));
            await company.PostAndReadAsync(note);
        }

        return (invoice, payment);
    }

    /// <summary>1.00 given back: by bank on the date, or in cash when there is none.</summary>
    private static Task<HttpResponseMessage> RefundAsync(SalesHarness company, Guid invoice, DateOnly? date) =>
        BffHarness.PostJsonAsync(
            company.Client,
            "/api/payments/refunds",
            new { invoiceId = invoice, amount = "1.00", method = date is null ? "cash" : "bank", refundDate = date is { } day ? Text(day) : null },
            Key());

    private static Task<HttpResponseMessage> UndoAsync(SalesHarness company, string kind, Guid id, DateOnly date) =>
        BffHarness.PostJsonAsync(company.Client, $"/api/payments/{kind}/{id}/reverse", new { date = Text(date), reason = "Typed twice" }, Key());

    private static Dictionary<string, string> Key() => new() { ["Idempotency-Key"] = Guid.NewGuid().ToString("N") };

    private static async Task<Guid> CreatedAsync(Task<HttpResponseMessage> request)
    {
        var response = await request;
        Assert.True(response.StatusCode == HttpStatusCode.Created, await response.Content.ReadAsStringAsync(Ct));
        return (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();
    }

    /// <summary>The refusal says which day is closed and, when the request carried the date, which field to change.</summary>
    private static async Task AssertClosedAsync(HttpResponseMessage response, string? field, DateOnly? until = null)
    {
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("identity.period_closed", await SalesHarness.CodeOf(response));
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
        Assert.Equal(Text(until ?? Closed), problem.GetProperty("closedUntil").GetString());
        Assert.Equal(field, problem.TryGetProperty("errors", out var errors) ? Assert.Single(errors.EnumerateObject()).Name : null);
    }

    private async Task<(int Refunds, int Entries)> RefundsAndEntriesAsync(SalesHarness company)
    {
        await using var owner = await OwnerAsync();
        return (
            (int)await TestDatabase.CountAsync(owner, $"SELECT count(*) FROM payments.refunds WHERE tenant_id = '{company.Tenant.Value}'", Ct),
            (int)await TestDatabase.CountAsync(owner, $"SELECT count(*) FROM ledger.journal_entries WHERE tenant_id = '{company.Tenant.Value}' AND source_type = 'payments.refund'", Ct));
    }

    /// <summary>How many undo rows the company has in <c>payments.payments</c> or <c>payments.refunds</c>.</summary>
    private async Task<int> UndoneAsync(SalesHarness company, string table)
    {
        await using var owner = await OwnerAsync();
        return (int)await TestDatabase.CountAsync(owner, $"SELECT count(*) FROM payments.{table} WHERE tenant_id = '{company.Tenant.Value}' AND reverses_{table.TrimEnd('s')}_id IS NOT NULL", Ct);
    }

    private async Task<int> ExpenseRowsAsync(SalesHarness company)
    {
        await using var owner = await OwnerAsync();
        return (int)await TestDatabase.CountAsync(owner, $"SELECT count(*) FROM payments.money_out WHERE tenant_id = '{company.Tenant.Value}'", Ct);
    }

    private Task<NpgsqlConnection> OwnerAsync() => TestDatabase.OpenOwnerConnectionAsync(_harness.OwnerConnectionString, Ct);
}
