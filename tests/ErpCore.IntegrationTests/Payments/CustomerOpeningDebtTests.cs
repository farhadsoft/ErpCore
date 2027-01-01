using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ErpCore.Infrastructure.Tenancy;
using ErpCore.IntegrationTests.Auth;
using ErpCore.IntegrationTests.Reporting;
using ErpCore.IntegrationTests.Sales;
using ErpCore.Modules.Ledger.Contracts;
using ErpCore.Modules.Payments.Contracts;
using ErpCore.Modules.Sales.Contracts;
using Microsoft.Extensions.DependencyInjection;
using static ErpCore.IntegrationTests.Payments.RefundCompany;

namespace ErpCore.IntegrationTests.Payments;

/// <summary>What customers already owed on the day a company starts: typed, booked, reported and taken back (ERPCO-683, old debts 4a).</summary>
public sealed class CustomerOpeningDebtTests(PostgresFixture postgres, RefundHost host) : IAsyncLifetime, IClassFixture<RefundHost>, IClassFixture<PostgresFixture>
{
    private const string Debts = "/api/payments/opening-debts";

    private const string Duplicate = "payments.opening_debt_duplicate";

    private static readonly DateOnly Start = Today.AddDays(-9);

    private static readonly DateOnly Old = Start.AddDays(-30);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync() => await host.EnsureStartedAsync(postgres);

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    [Fact]
    public async Task Debts_are_booked_on_the_start_date_and_the_receivables_report_counts_them()
    {
        await using var company = await CompanyAsync("debt-books");
        var customer = await company.CreateCustomerAsync();

        var ids = await SavedAsync(
            company,
            Line(customer, "INV-17", "120.50", dueDate: Old.AddDays(14)),
            Line(customer, "  INV-9  ", "30.00", Old.AddDays(-1)));

        Assert.Equal([$"211 120.50 {Text(Start)}", $"000 -120.50 {Text(Start)}"], await BookedAsync(company, "payments.opening_receivable", ids[0]));
        Assert.Equal(
            [("INV-9", Text(Old.AddDays(-1)), null, Text(Start), "30.00", "0.00", "30.00", "posted"),
                ("INV-17", Text(Old), Text(Old.AddDays(14)), Text(Start), "120.50", "0.00", "120.50", "posted")],
            (await RowsAsync(company)).Select(row => (
                Field(row, "number")!, Field(row, "documentDate")!, Field(row, "dueDate"), Field(row, "entryDate")!,
                Field(row, "amount")!, Field(row, "paid")!, Field(row, "remaining")!, Field(row, "books")!)));
        Assert.Empty(await RowsAsync(company, $"?customerId={Guid.CreateVersion7()}"));

        await AssertReportAsync(company, Start.AddDays(-1), "0.00");
        await AssertReportAsync(company, Start, "150.50");
        // A day later each debt stands in the column its own dates give it.
        var dayLater = await ReadAsync(company, $"/api/reporting/receivables?asOf={Text(Start.AddDays(1))}");
        await HomeDebts.AssertAgreeAsync(company.Client, Text(Start.AddDays(1)), dayLater);
        var aged = dayLater.GetProperty("totals");
        Assert.Equal(("120.50", "30.00"), (aged.GetProperty("days1To30").GetString(), aged.GetProperty("days31To60").GetString()));
        var dashboard = await ReadAsync(company, "/api/reporting/dashboard");
        Assert.Equal("150.50", dashboard.GetProperty("receivables").GetProperty("open").GetString());
        var sales = await ReadAsync(company, $"/api/reporting/sales?from={Text(Old.AddDays(-1))}&to={Text(Today)}");
        Assert.Equal("0.00", sales.GetProperty("totals").GetProperty("gross").GetString());

        // What the month-end check of unbooked documents is told.
        Assert.Equal(
            ids.Order(),
            (await DueAsync(company)).Where(due => due.SourceType == "payments.opening_receivable").Select(due => due.SourceId).Order());
    }

    [Fact]
    public async Task A_debt_is_taken_back_once_on_its_own_date_from_the_accounts_it_was_booked_on()
    {
        await using var company = await CompanyAsync("debt-undo");
        var customer = await company.CreateCustomerAsync();
        var debt = (await SavedAsync(company, Line(customer, "INV-17", "75.00")))[0];
        await CreateAccountAsync(company, "001", "Other opening balances");
        Assert.Equal(HttpStatusCode.OK, (await company.PutJsonAsync("/api/ledger/roles/opening_balance", new { accountCode = "001" })).StatusCode);

        await RefusedAsync(ReverseAsync(company.Client, debt, null), HttpStatusCode.BadRequest, "payments.reason_invalid");
        await RefusedAsync(ReverseAsync(company.Client, debt, "Typed\nwrong"), HttpStatusCode.BadRequest, "payments.reason_invalid");

        JsonElement undo = default;
        await company.TrackedAsync(async () => undo = await CreatedAsync(ReverseAsync(company.Client, debt)));

        Assert.Equal(
            ("-75.00", Text(Start), debt),
            (Field(undo, "amount"), Field(undo, "entryDate"), undo.GetProperty("reversesId").GetGuid()));
        var undoId = undo.GetProperty("id").GetGuid();
        Assert.Equal(
            [$"000 75.00 {Text(Start)}", $"211 -75.00 {Text(Start)}"],
            await BookedAsync(company, "payments.opening_receivable_reversal", undoId));
        Assert.Empty(await RowsAsync(company));
        await AssertReportAsync(company, Start, "0.00");
        Assert.Contains(await DueAsync(company), due => due.SourceType == "payments.opening_receivable_reversal" && due.SourceId == undoId);

        await RefusedAsync(ReverseAsync(company.Client, debt), HttpStatusCode.Conflict, "payments.opening_debt_reversed");
        await RefusedAsync(ReverseAsync(company.Client, undoId), HttpStatusCode.Conflict, "payments.opening_debt_reversed");
        await RefusedAsync(ReverseAsync(company.Client, Guid.CreateVersion7()), HttpStatusCode.NotFound, "payments.opening_debt_not_found");

        // The number is free again.
        await SavedAsync(company, Line(customer, "INV-17", "57.00"));
    }

    [Fact]
    public async Task A_line_that_cannot_be_a_debt_refuses_the_whole_saving_and_names_itself()
    {
        await using var company = await CompanyAsync("debt-lines");
        var customer = await company.CreateCustomerAsync();
        var gone = await company.CreateCustomerAsync("Gone MMC", "2222222222");
        await OwnerAsync($"UPDATE parties.parties SET is_active = false WHERE id = '{gone}'");
        var supplier = (await CreatedAsync(company.PostJsonAsync(
            "/api/metadata/records/supplier",
            new { data = new Dictionary<string, object?> { ["name"] = "Supply", ["kind"] = "legal", ["country"] = "PL", ["taxId"] = "1234563218" } })))
            .GetProperty("id").GetGuid();
        var good = Line(customer, "OK-1", "1.00");

        (object Line, string Code, string Field)[] refused =
        [
            (Line(customer, "  ", "1.00"), "payments.opening_debt_number_invalid", "number"),
            (Line(customer, new string('7', 65), "1.00"), "payments.opening_debt_number_invalid", "number"),
            (Line(customer, "A\nB", "1.00"), "payments.opening_debt_number_invalid", "number"),
            (Line(customer, "A\u202EB", "1.00"), "payments.opening_debt_number_invalid", "number"),
            (Line(customer, "A\U000E0020B", "1.00"), "payments.opening_debt_number_invalid", "number"),
            (new { customerId = customer, number = "N", amount = "1.00" }, "payments.opening_debt_date_invalid", "documentDate"),
            (Line(customer, "N", "1.00", Start), "payments.opening_debt_date_invalid", "documentDate"),
            (Line(customer, "N", "1.00", new DateOnly(1999, 12, 31)), "payments.opening_debt_date_invalid", "documentDate"),
            (Line(customer, "N", "1.00", dueDate: Old.AddDays(-1)), "payments.opening_debt_due_date_invalid", "dueDate"),
            (Line(customer, "N", "0.00"), "payments.amount_invalid", "amount"),
            (Line(customer, "N", "-1.00"), "payments.amount_invalid", "amount"),
            (Line(customer, "N", "1.001"), "payments.amount_format", "amount"),
            (Line(Guid.CreateVersion7(), "N", "1.00"), "payments.customer_not_found", "customerId"),
            (Line(gone, "N", "1.00"), "payments.customer_not_allowed", "customerId"),
            (Line(supplier, "N", "1.00"), "payments.customer_not_allowed", "customerId"),
            (Line(customer, "ok-1", "1.00"), Duplicate, "number"),
        ];
        foreach (var (line, code, field) in refused)
        {
            using var response = await SaveAsync(company.Client, good, line);
            var problem = await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
            Assert.Equal((code, 2), (problem.GetProperty("code").GetString(), problem.GetProperty("line").GetInt32()));
            Assert.True(problem.GetProperty("errors").TryGetProperty($"/lines/1/{field}", out _), $"{code} names {field}");
        }

        await RefusedAsync(SaveAsync(company.Client), HttpStatusCode.BadRequest, "payments.opening_debt_lines_invalid");
        await RefusedAsync(
            SaveAsync(company.Client, [.. Enumerable.Range(1, 101).Select(index => Line(customer, $"N-{index}", "1.00"))]),
            HttpStatusCode.BadRequest,
            "payments.opening_debt_lines_invalid");
        Assert.Empty(await RowsAsync(company));

        // Written once for a customer in any case of the letters; another customer may have the same old number.
        await SavedAsync(company, Line(customer, "İnv-1", "1.00"), Line(await company.CreateCustomerAsync("Other", "3333333333"), "İnv-1", "1.00"));
        await RefusedAsync(SaveAsync(company.Client, Line(customer, "INV-1", "2.00")), HttpStatusCode.Conflict, Duplicate);
        Assert.Equal(2, (await RowsAsync(company)).Count);
    }

    [Fact]
    public async Task Every_wrong_line_is_named_in_one_answer()
    {
        await using var company = await CompanyAsync("debt-many");
        var customer = await company.CreateCustomerAsync();
        var unknown = Guid.CreateVersion7();
        await SavedAsync(company, Line(customer, "OLD-1", "1.00"));

        // Faults read from the line itself, and faults only the company's rows show, all in the same answer.
        using var refused = await SaveAsync(
            company.Client,
            Line(customer, " ", "0.00"),
            Line(customer, "OK-1", "1.00"),
            Line(unknown, "N-1", "1.00"),
            Line(customer, "old-1", "1.00"),
            Line(customer, "N-2", "1.00", Start),
            Line(unknown, "N-3", "1.00"));

        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        var problem = await refused.Content.ReadFromJsonAsync<JsonElement>(Ct);
        Assert.Equal(
            ("payments.opening_debt_number_invalid", 1), (problem.GetProperty("code").GetString(), problem.GetProperty("line").GetInt32()));
        (int Line, string Field, string Code)[] expected =
        [
            (1, "number", "payments.opening_debt_number_invalid"),
            (1, "amount", "payments.amount_invalid"),
            (3, "customerId", "payments.customer_not_found"),
            (4, "number", Duplicate),
            (5, "documentDate", "payments.opening_debt_date_invalid"),
            (6, "customerId", "payments.customer_not_found"),
        ];
        Assert.Equal(
            expected,
            problem.GetProperty("lineFaults").EnumerateArray().Select(fault =>
                (fault.GetProperty("line").GetInt32(), fault.GetProperty("field").GetString()!, fault.GetProperty("code").GetString()!)));
        Assert.Equal(
            expected.Select(fault => $"/lines/{fault.Line - 1}/{fault.Field}"),
            problem.GetProperty("errors").EnumerateObject().Select(pointer => pointer.Name));
        Assert.Single(await RowsAsync(company));

        // Amounts that cannot be read at all are named together too.
        using var unread = await SaveAsync(company.Client, Line(customer, "N-4", "1.001"), Line(customer, "N-5", "x"));
        var second = await unread.Content.ReadFromJsonAsync<JsonElement>(Ct);
        Assert.Equal("payments.amount_format", second.GetProperty("code").GetString());
        Assert.Equal(["/lines/0/amount", "/lines/1/amount"], second.GetProperty("errors").EnumerateObject().Select(pointer => pointer.Name));
    }

    [Fact]
    public async Task An_old_debt_is_not_written_on_the_retail_buyer_of_a_shop()
    {
        await using var company = await CompanyAsync("debt-retail");
        var customer = await company.CreateCustomerAsync();
        var shop = await company.CreateWarehouseAsync();

        // Refused while the shop offers its buyer, and with the same answer once it no longer does.
        foreach (var offered in new[] { true, false })
        {
            using var switched = await company.PutJsonAsync($"/api/parties/retail-buyers/{shop}", new { offered });
            var retail = await switched.Content.ReadFromJsonAsync<JsonElement>(Ct);
            var buyer = retail.GetProperty("id").GetGuid();

            using var refused = await SaveAsync(company.Client, Line(customer, "OK-1", "1.00"), Line(buyer, "N", "1.00"));

            Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
            var problem = await refused.Content.ReadFromJsonAsync<JsonElement>(Ct);
            Assert.Equal(
                ("payments.retail_buyer_no_debt", 2, retail.GetProperty("name").GetString()),
                (problem.GetProperty("code").GetString(), problem.GetProperty("line").GetInt32(), problem.GetProperty("customerName").GetString()));
            Assert.True(problem.GetProperty("errors").TryGetProperty("/lines/1/customerId", out _));
        }

        Assert.Empty(await RowsAsync(company));
        await SavedAsync(company, Line(customer, "OK-1", "1.00"));
    }

    [Theory]
    [InlineData("PL", "PLN", "payments.old_debts_country_unsupported")]
    [InlineData("DE", "EUR", "payments.old_debts_country_unsupported")]
    public async Task A_country_without_the_posting_is_refused_before_its_chart_is_asked(string country, string currency, string code)
    {
        await using var company = await CompanyAsync("debt-country", country, currency);

        await RefusedAsync(
            SaveAsync(company.Client, Line(await company.CreateCustomerAsync(), "N", "1.00")), HttpStatusCode.Conflict, code);
        Assert.Empty(await RowsAsync(company));
    }

    [Fact]
    public async Task A_vat_payer_on_either_day_and_a_company_without_a_start_date_are_refused()
    {
        await using var company = await CompanyAsync("debt-vat", nonPayer: false, start: false);
        var line = Line(await company.CreateCustomerAsync(), "N", "1.00");

        await RefusedAsync(SaveAsync(company.Client, line), HttpStatusCode.Conflict, "payments.start_date_missing");
        await company.StartedAsync(Start);

        // No status at all means a payer.
        await RefusedAsync(SaveAsync(company.Client, line), HttpStatusCode.Conflict, "payments.old_debts_vat_payer");
        await company.VatStatusAsync(Text(Start.AddDays(1)), isPayer: false);
        await RefusedAsync(SaveAsync(company.Client, line), HttpStatusCode.Conflict, "payments.old_debts_vat_payer");
        await company.VatStatusAsync(Text(Start.AddDays(-1)), isPayer: false);
        await company.VatStatusAsync(Text(Start.AddDays(2)), isPayer: true);
        await RefusedAsync(SaveAsync(company.Client, line), HttpStatusCode.Conflict, "payments.old_debts_vat_payer");
        await company.VatStatusAsync(Text(Start.AddDays(3)), isPayer: false);
        await SavedAsync(company, line);
    }

    [Fact]
    public async Task A_debt_the_journal_could_not_take_is_refused_before_it_is_saved()
    {
        await using var company = await CompanyAsync("debt-chart");
        await CreateAccountAsync(company, "000", "Own account");

        await RefusedAsync(
            SaveAsync(company.Client, Line(await company.CreateCustomerAsync(), "N", "1.00")), HttpStatusCode.Conflict, "ledger.role_unmapped");
        Assert.Empty(await RowsAsync(company));
    }

    [Fact]
    public async Task The_start_date_stays_while_a_debt_stands()
    {
        await using var company = await CompanyAsync("debt-start");
        var debt = (await SavedAsync(company, Line(await company.CreateCustomerAsync(), "N", "1.00")))[0];

        await RefusedAsync(company.StartAsync(Start.AddDays(-1)), HttpStatusCode.Conflict, "payments.start_date_in_use");
        await RefusedAsync(company.StartAsync(Start.AddDays(1)), HttpStatusCode.Conflict, "payments.start_date_in_use");
        await company.StartedAsync(Start);

        await company.TrackedAsync(() => CreatedAsync(ReverseAsync(company.Client, debt)));
        await company.StartedAsync(Start.AddDays(-1));
    }

    [Fact]
    public async Task In_the_closed_period_a_debt_is_neither_saved_nor_taken_back()
    {
        await using var company = await CompanyAsync("debt-closed");
        var customer = await company.CreateCustomerAsync();
        var debt = (await SavedAsync(company, Line(customer, "N-1", "1.00")))[0];
        await CloseAsync(Start);

        foreach (var request in new Func<Task<HttpResponseMessage>>[]
                 {
                     () => SaveAsync(company.Client, Line(customer, "N-2", "1.00")),
                     () => ReverseAsync(company.Client, debt),
                 })
        {
            using var response = await request();
            var problem = await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
            Assert.Equal(
                (HttpStatusCode.BadRequest, "identity.period_closed", Text(Start)),
                (response.StatusCode, problem.GetProperty("code").GetString(), problem.GetProperty("closedUntil").GetString()));
            Assert.Contains("Move the closing date back", problem.GetProperty("title").GetString(), StringComparison.Ordinal);
        }

        await CloseAsync(Start.AddDays(-1));
        await SavedAsync(company, Line(customer, "N-2", "1.00"));
        await company.TrackedAsync(() => CreatedAsync(ReverseAsync(company.Client, debt)));

        async Task CloseAsync(DateOnly until) => Assert.Equal(
            HttpStatusCode.NoContent,
            (await company.PutJsonAsync("/api/identity/company/closed-until", new { closedUntil = Text(until) })).StatusCode);
    }

    [Fact]
    public async Task A_debt_that_is_not_in_the_books_yet_waits_in_the_report_and_is_not_taken_back()
    {
        await using var company = await CompanyAsync("debt-unbooked");
        var debt = Guid.CreateVersion7();
        await OwnerAsync($"""
            INSERT INTO payments.customer_opening_debts
              (id, tenant_id, customer_id, old_number, document_date, amount, currency, entry_date, created_at, created_by)
            VALUES ('{debt}', '{company.Tenant.Value}', '{await company.CreateCustomerAsync()}', 'N', '{Text(Old)}', 5.00, 'AZN', '{Text(Start)}', now(), gen_random_uuid())
            """);

        Assert.Equal("pending", Field(Assert.Single(await RowsAsync(company)), "books"));
        var reconciliation = (await ReadAsync(company, $"/api/reporting/receivables?asOf={Text(Start)}")).GetProperty("reconciliation");
        Assert.Equal(
            (1, "0.00", "0.00"),
            (reconciliation.GetProperty("pendingPostings").GetInt32(), reconciliation.GetProperty("subLedger").GetString(), reconciliation.GetProperty("difference").GetString()));
        await RefusedAsync(ReverseAsync(company.Client, debt), HttpStatusCode.Conflict, "payments.opening_debt_not_booked");

        // A posting that failed is not one that is still on its way.
        await OwnerAsync(
            "INSERT INTO ledger.posting_failures (id, tenant_id, source_type, source_event_id, payload, error_code, error_message, occurred_at) "
            + $"VALUES (gen_random_uuid(), '{company.Tenant.Value}', 'payments.opening_receivable', '{debt}', '{"{}"}', 'test.failed', 'test', now())");
        Assert.Equal("failed", Field(Assert.Single(await RowsAsync(company)), "books"));
        await RefusedAsync(ReverseAsync(company.Client, debt), HttpStatusCode.Conflict, "payments.opening_debt_not_booked");
    }

    [Fact]
    public async Task A_repeated_request_is_answered_again_and_writes_nothing_new()
    {
        await using var company = await CompanyAsync("debt-key");
        var line = Line(await company.CreateCustomerAsync(), "N", "1.00");
        var key = new Dictionary<string, string> { ["Idempotency-Key"] = Guid.NewGuid().ToString("N") };

        JsonElement first = default, again = default;
        await company.TrackedAsync(async () => first = await CreatedAsync(BffHarness.PostJsonAsync(company.Client, Debts, new { lines = new[] { line } }, key)));
        again = await CreatedAsync(BffHarness.PostJsonAsync(company.Client, Debts, new { lines = new[] { line } }, key));

        Assert.Equal(first.GetRawText(), again.GetRawText());
        Assert.Single(await RowsAsync(company));
        await RefusedAsync(
            BffHarness.PostJsonAsync(company.Client, Debts, new { lines = new[] { line } }), HttpStatusCode.BadRequest, "payments.key_required");
    }

    [Fact]
    public async Task Of_two_savings_of_one_number_at_once_one_writes_it()
    {
        await using var company = await CompanyAsync("debt-race");
        var customer = await company.CreateCustomerAsync();

        var answers = await QueuedAsync(
            company,
            $"opening_debt:{company.Tenant.Value}:{customer}",
            () => SaveAsync(company.Client, Line(customer, "N", "1.00")),
            () => SaveAsync(company.Client, Line(customer, "n", "2.00")));

        await AssertOneOfTwoAsync(answers, Duplicate);
        Assert.Single(await RowsAsync(company));
    }

    [Fact]
    public async Task Of_two_reversals_at_once_one_takes_the_debt_back()
    {
        await using var company = await CompanyAsync("debt-undo-race");
        var debt = (await SavedAsync(company, Line(await company.CreateCustomerAsync(), "N", "1.00")))[0];

        var answers = await QueuedAsync(
            company,
            ReceivableLock.Key(debt),
            () => ReverseAsync(company.Client, debt),
            () => ReverseAsync(company.Client, debt));

        await AssertOneOfTwoAsync(answers, "payments.opening_debt_reversed");
    }

    [Theory]
    [InlineData("Accountant", HttpStatusCode.OK)]
    [InlineData("Sales", HttpStatusCode.OK)]
    [InlineData("Warehouse", HttpStatusCode.Forbidden)]
    public async Task Only_an_administrator_types_old_debts_and_another_company_sees_none(string role, HttpStatusCode reads)
    {
        await using var company = await CompanyAsync("debt-rights");
        var customer = await company.CreateCustomerAsync();
        var debt = (await SavedAsync(company, Line(customer, "N", "1.00")))[0];

        var email = $"debt-member-{Guid.NewGuid():N}@example.com";
        Assert.Equal(HttpStatusCode.Created, (await BffHarness.InviteAsync(company.Client, email, [role])).StatusCode);
        await company.Handler.AcceptInvitationAsync(email);
        var member = company.Handler.NewBrowser();
        await BffHarness.LoginAsync(member, email);

        Assert.Equal(reads, (await member.GetAsync(Debts, Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await SaveAsync(member, Line(customer, "M", "1.00"))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await ReverseAsync(member, debt)).StatusCode);

        await using var other = await CompanyAsync("debt-other");
        Assert.Empty(await RowsAsync(other));
        await RefusedAsync(ReverseAsync(other.Client, debt), HttpStatusCode.NotFound, "payments.opening_debt_not_found");
        await RefusedAsync(SaveAsync(other.Client, Line(customer, "M", "1.00")), HttpStatusCode.BadRequest, "payments.customer_not_found");
        Assert.Single(await RowsAsync(company));
    }

    internal static object Line(Guid customer, string number, string amount, DateOnly? documentDate = null, DateOnly? dueDate = null) => new
    {
        customerId = customer,
        number,
        documentDate = Text(documentDate ?? Old),
        dueDate = dueDate is { } due ? Text(due) : null,
        amount,
    };

    internal static Task<HttpResponseMessage> SaveAsync(HttpClient browser, params object[] lines) =>
        BffHarness.PostJsonAsync(browser, Debts, new { lines }, Key());

    internal static Task<HttpResponseMessage> ReverseAsync(HttpClient browser, Guid debt, string? reason = "Typed wrong") =>
        BffHarness.PostJsonAsync(browser, $"{Debts}/{debt}/reverse", new { reason }, Key());

    private static Dictionary<string, string> Key() => new() { ["Idempotency-Key"] = Guid.NewGuid().ToString("N") };

    /// <summary>The ids of the saved debts, in the order of the lines, once the ledger has handled them.</summary>
    internal static async Task<List<Guid>> SavedAsync(SalesHarness company, params object[] lines)
    {
        JsonElement saved = default;
        await company.TrackedAsync(async () => saved = await CreatedAsync(SaveAsync(company.Client, lines)));
        return [.. saved.GetProperty("rows").EnumerateArray().Select(row => row.GetProperty("id").GetGuid())];
    }

    private static async Task<JsonElement> ReadAsync(SalesHarness company, string path)
    {
        using var response = await company.Client.GetAsync(path, Ct);
        Assert.True(response.StatusCode == HttpStatusCode.OK, await response.Content.ReadAsStringAsync(Ct));
        return await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
    }

    private static async Task<List<JsonElement>> RowsAsync(SalesHarness company, string query = "") =>
        [.. (await ReadAsync(company, Debts + query)).GetProperty("rows").EnumerateArray()];

    private static string? Field(JsonElement row, string name) => row.GetProperty(name).GetString();

    private static async Task AssertReportAsync(SalesHarness company, DateOnly asOf, string total)
    {
        var report = await ReadAsync(company, $"/api/reporting/receivables?asOf={Text(asOf)}");
        await HomeDebts.AssertAgreeAsync(company.Client, Text(asOf), report);
        var reconciliation = report.GetProperty("reconciliation");
        Assert.Equal(
            (total, total, total, "0.00", 0),
            (report.GetProperty("totals").GetProperty("total").GetString(),
                reconciliation.GetProperty("subLedger").GetString(),
                reconciliation.GetProperty("ledger").GetString(),
                reconciliation.GetProperty("difference").GetString(),
                reconciliation.GetProperty("pendingPostings").GetInt32()));
    }

    private static async Task<List<JournalDue>> DueAsync(SalesHarness company)
    {
        await using var scope = company.Handler.Factory.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<TenantContext>().Current = company.Tenant;
        var due = new List<JournalDue>();
        foreach (var documents in scope.ServiceProvider.GetServices<IJournalDueQuery>())
        {
            due.AddRange(await documents.DueAsync(null, DateTimeOffset.MaxValue, Ct));
        }

        return due;
    }

    private static async Task CreateAccountAsync(SalesHarness company, string code, string name)
    {
        var response = await company.PostJsonAsync("/api/ledger/accounts", new { code, name, type = "liability" });
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync(Ct));
    }

    /// <summary>Sends requests that all wait for one lock, each behind the one before it, and then lets them go.</summary>
    internal static Task<HttpResponseMessage[]> QueuedAsync(SalesHarness company, string lockKey, params Func<Task<HttpResponseMessage>>[] requests) =>
        QueuedThenAsync(company, lockKey, () => Task.CompletedTask, requests);

    /// <summary>The same, with <paramref name="whileWaiting"/> run once every request waits for the lock and before any goes on.</summary>
    internal static async Task<HttpResponseMessage[]> QueuedThenAsync(
        SalesHarness company, string lockKey, Func<Task> whileWaiting, params Func<Task<HttpResponseMessage>>[] requests)
    {
        List<Task<HttpResponseMessage>> sent = [];
        var key = $"hashtext('{lockKey}')";
        await using (var holder = await TestDatabase.OpenOwnerConnectionAsync(company.Handler.OwnerConnectionString, Ct))
        {
            await TestDatabase.ExecuteAsync(holder, $"SELECT pg_advisory_lock({key})", Ct);
            foreach (var request in requests)
            {
                sent.Add(request());
                var waiting = await Eventually.UntilAsync(
                    token => TestDatabase.CountAsync(
                        holder,
                        $"SELECT count(*) FROM pg_locks WHERE locktype = 'advisory' AND objsubid = 1 AND objid = {key}::oid AND NOT granted AND {TestDatabase.InThisDatabase}",
                        token),
                    count => count >= sent.Count || sent[^1].IsCompleted,
                    "the request waiting for the lock",
                    Ct);
                Assert.True(waiting >= sent.Count, $"Request {sent.Count} did not take the lock.");
            }

            await whileWaiting();
            await TestDatabase.ExecuteAsync(holder, $"SELECT pg_advisory_unlock({key})", Ct);
        }

        return await Task.WhenAll(sent);
    }

    internal static async Task AssertOneOfTwoAsync(HttpResponseMessage[] answers, string refusal)
    {
        var refused = Assert.Single(answers, answer => answer.StatusCode != HttpStatusCode.Created);
        Assert.Equal((HttpStatusCode.Conflict, refusal), (refused.StatusCode, await SalesHarness.CodeOf(refused)));
    }

    private static async Task RefusedAsync(Task<HttpResponseMessage> request, HttpStatusCode status, string code)
    {
        using var response = await request;
        Assert.Equal((status, code), (response.StatusCode, await SalesHarness.CodeOf(response)));
    }

    private async Task<SalesHarness> CompanyAsync(
        string prefix, string country = "AZ", string currency = "AZN", bool nonPayer = true, bool start = true)
    {
        var company = SalesHarness.OnHost(host.Harness, prefix, country, currency, taxId: country == "AZ" ? "1400057421" : "1111111111");
        await company.InitializeAsync();
        if (nonPayer)
        {
            await company.StopVatAsync(Text(Old.AddDays(-365)));
        }

        if (start)
        {
            await company.StartedAsync(Start);
        }

        return company;
    }

    private async Task OwnerAsync(string sql)
    {
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        Assert.Equal(1, await TestDatabase.ExecuteAsync(owner, sql, Ct));
    }

    /// <summary>What a source posted: account, debit less credit and date of each line, debit first.</summary>
    private async Task<List<string>> BookedAsync(SalesHarness company, string sourceType, Guid source)
    {
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        return await TestDatabase.StringsAsync(
            owner,
            string.Create(CultureInfo.InvariantCulture, $"""
             SELECT l.account_code || ' ' || (l.debit - l.credit)::text || ' ' || e.date::text
               FROM ledger.journal_lines l JOIN ledger.journal_entries e ON e.id = l.entry_id
              WHERE e.tenant_id = '{company.Tenant.Value}' AND e.source_type = '{sourceType}' AND e.source_event_id = '{source}'
              ORDER BY l.debit DESC
             """),
            Ct);
    }
}
