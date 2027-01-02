using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ErpCore.Infrastructure.Tenancy;
using ErpCore.IntegrationTests.Auth;
using ErpCore.IntegrationTests.Sales;
using ErpCore.Modules.Ledger.Contracts;
using Microsoft.Extensions.DependencyInjection;
using static ErpCore.IntegrationTests.Payments.RefundCompany;

namespace ErpCore.IntegrationTests.Payments;

/// <summary>What customers had paid in advance on the day a company starts: typed, booked, held and taken back (ERPCO-1076, stage S1).</summary>
public sealed class CustomerOpeningAdvanceTests(PostgresFixture postgres, RefundHost host)
    : IAsyncLifetime, IClassFixture<RefundHost>, IClassFixture<PostgresFixture>
{
    private const string Advances = "/api/payments/opening-advances";

    private const string Booked = "payments.opening_advance";

    private const string Duplicate = "payments.opening_advance_duplicate";

    private const string NoAccount = "payments.opening_advance_no_account";

    private const string VatPayer = "payments.opening_advance_vat_payer";

    private static readonly DateOnly Start = Today.AddDays(-9);

    private static readonly DateOnly Old = Start.AddDays(-30);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync() => await host.EnsureStartedAsync(postgres);

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    [Fact]
    public async Task Advances_are_booked_on_the_start_date_and_held_without_touching_a_till_the_bank_or_a_day()
    {
        await using var company = await CompanyAsync("advance-books");
        var customer = await company.CreateCustomerAsync();

        var ids = await SavedAsync(company, Line(customer, "120.50", "  AV-17  ", Old), Line(customer, "30.00"));

        Assert.Equal([$"000 120.50 {Text(Start)}", $"543 -120.50 {Text(Start)}"], await BookedAsync(company, Booked, ids[0]));
        Assert.Equal([$"000 30.00 {Text(Start)}", $"543 -30.00 {Text(Start)}"], await BookedAsync(company, Booked, ids[1]));
        // An advance the old books give no number and no date for has words and the day before the start date instead.
        Assert.Equal(
            [("AV-17", Text(Old), Text(Start), "120.50", "posted"), ("Köhnə avans", Text(Start.AddDays(-1)), Text(Start), "30.00", "posted")],
            (await RowsAsync(company)).Select(row => (
                Field(row, "number")!, Field(row, "documentDate")!, Field(row, "entryDate")!, Field(row, "amount")!, Field(row, "books")!)));
        Assert.Empty(await RowsAsync(company, $"?customerId={Guid.CreateVersion7()}"));

        var held = await ReadAsync(company, "/api/payments/advances/held");
        Assert.Equal("150.50", Field(held, "total"));
        Assert.Empty(held.GetProperty("orders").EnumerateArray());
        Assert.Equal(
            [(ids[0], "AV-17", customer, "120.50"), (ids[1], "Köhnə avans", customer, "30.00")],
            held.GetProperty("openingAdvances").EnumerateArray().Select(row => (
                row.GetProperty("id").GetGuid(), Field(row, "number")!, row.GetProperty("customerId").GetGuid(), Field(row, "amount")!)));
        var before = await ReadAsync(company, $"/api/payments/advances/held?date={Text(Start.AddDays(-1))}");
        Assert.Equal(("0.00", 0), (Field(before, "total"), before.GetProperty("openingAdvances").GetArrayLength()));

        await AssertMonthAsync(company, Start, "150.50");
        await AssertMonthAsync(company, Start.AddMonths(-1), "0.00");
        var day = await ReadAsync(company, $"/api/payments/day-totals?date={Text(Start)}");
        Assert.Equal(0, day.GetProperty("rows").GetArrayLength());

        // What the month-end check of unbooked documents is told.
        Assert.Equal(ids.Order(), (await DueAsync(company)).Where(due => due.SourceType == Booked).Select(due => due.SourceId).Order());
    }

    [Fact]
    public async Task An_advance_is_taken_back_once_on_its_own_date_from_the_accounts_it_was_booked_on()
    {
        await using var company = await CompanyAsync("advance-undo");
        var customer = await company.CreateCustomerAsync();
        var advance = (await SavedAsync(company, Line(customer, "75.00", "AV-17")))[0];
        await CreateAccountAsync(company, "545", "Other advances");
        await MapAsync(company, "customer_advances", "545");

        await RefusedAsync(ReverseAsync(company.Client, advance, null), HttpStatusCode.BadRequest, "payments.reason_invalid");
        await RefusedAsync(ReverseAsync(company.Client, advance, "Typed\nwrong"), HttpStatusCode.BadRequest, "payments.reason_invalid");

        JsonElement undo = default;
        await company.TrackedAsync(async () => undo = await CreatedAsync(ReverseAsync(company.Client, advance)));

        Assert.Equal(
            ("-75.00", Text(Start), advance),
            (Field(undo, "amount"), Field(undo, "entryDate"), undo.GetProperty("reversesId").GetGuid()));
        var undoId = undo.GetProperty("id").GetGuid();
        Assert.Equal([$"543 75.00 {Text(Start)}", $"000 -75.00 {Text(Start)}"], await BookedAsync(company, $"{Booked}_reversal", undoId));
        Assert.Empty(await RowsAsync(company));
        Assert.Equal("0.00", Field(await ReadAsync(company, "/api/payments/advances/held"), "total"));
        Assert.Contains(await DueAsync(company), due => due.SourceType == $"{Booked}_reversal" && due.SourceId == undoId);

        await RefusedAsync(ReverseAsync(company.Client, advance), HttpStatusCode.Conflict, "payments.already_reversed");
        await RefusedAsync(ReverseAsync(company.Client, undoId), HttpStatusCode.UnprocessableEntity, "payments.not_reversible");
        await RefusedAsync(ReverseAsync(company.Client, Guid.CreateVersion7()), HttpStatusCode.NotFound, "payments.opening_advance_not_found");

        // The number is free again, and the new entry goes to the account the role names now.
        var again = (await SavedAsync(company, Line(customer, "57.00", "AV-17")))[0];
        Assert.Equal([$"000 57.00 {Text(Start)}", $"545 -57.00 {Text(Start)}"], await BookedAsync(company, Booked, again));
    }

    [Fact]
    public async Task A_line_that_cannot_be_an_advance_refuses_the_whole_saving_and_names_itself()
    {
        await using var company = await CompanyAsync("advance-lines");
        var customer = await company.CreateCustomerAsync();
        var gone = await company.CreateCustomerAsync("Gone MMC", "2222222222");
        await OwnerAsync($"UPDATE parties.parties SET is_active = false WHERE id = '{gone}'");
        var good = Line(customer, "1.00", "OK-1");

        (object Line, string Code, string Field)[] refused =
        [
            (Line(customer, "1.00", new string('7', 65)), "payments.opening_advance_number_invalid", "number"),
            (Line(customer, "1.00", "A\nB"), "payments.opening_advance_number_invalid", "number"),
            (Line(customer, "1.00", "A\u202EB"), "payments.opening_advance_number_invalid", "number"),
            (Line(customer, "1.00", "N", Start), "payments.opening_advance_date_invalid", "documentDate"),
            (Line(customer, "1.00", "N", new DateOnly(1999, 12, 31)), "payments.opening_advance_date_invalid", "documentDate"),
            (Line(customer, "0.00", "N"), "payments.amount_invalid", "amount"),
            (Line(customer, "-1.00", "N"), "payments.amount_invalid", "amount"),
            (Line(customer, "1.001", "N"), "payments.amount_format", "amount"),
            (Line(Guid.CreateVersion7(), "1.00", "N"), "payments.customer_not_found", "customerId"),
            (Line(gone, "1.00", "N"), "payments.opening_advance_customer_not_allowed", "customerId"),
            (Line(customer, "1.00", "ok-1"), Duplicate, "number"),
        ];
        foreach (var (line, code, field) in refused)
        {
            using var response = await SaveAsync(company.Client, good, line);
            var problem = await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
            Assert.Equal((code, 2), (problem.GetProperty("code").GetString(), problem.GetProperty("line").GetInt32()));
            Assert.True(problem.GetProperty("errors").TryGetProperty($"/lines/1/{field}", out _), $"{code} names {field}");
        }

        await RefusedAsync(SaveAsync(company.Client), HttpStatusCode.BadRequest, "payments.opening_advance_lines_invalid");
        await RefusedAsync(
            SaveAsync(company.Client, [.. Enumerable.Range(1, 101).Select(index => Line(customer, "1.00", $"N-{index}"))]),
            HttpStatusCode.BadRequest,
            "payments.opening_advance_lines_invalid");
        Assert.Empty(await RowsAsync(company));

        // Every wrong line in one answer: what the line itself shows and what only the company's rows show.
        await SavedAsync(company, Line(customer, "1.00", "OLD-1"));
        using var many = await SaveAsync(
            company.Client,
            Line(customer, "0.00", "A\nB"),
            good,
            Line(Guid.CreateVersion7(), "1.00"),
            Line(customer, "1.00", "old-1"),
            Line(customer, "1.00", "N-2", Start));
        Assert.Equal(
            [
                (1, "number", "payments.opening_advance_number_invalid"),
                (1, "amount", "payments.amount_invalid"),
                (3, "customerId", "payments.customer_not_found"),
                (4, "number", Duplicate),
                (5, "documentDate", "payments.opening_advance_date_invalid"),
            ],
            (await many.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("lineFaults").EnumerateArray().Select(fault =>
                (fault.GetProperty("line").GetInt32(), fault.GetProperty("field").GetString()!, fault.GetProperty("code").GetString()!)));
        Assert.Single(await RowsAsync(company));
    }

    [Fact]
    public async Task An_old_advance_is_not_written_on_the_retail_buyer_of_a_shop()
    {
        await using var company = await CompanyAsync("advance-retail");
        var shop = await company.CreateWarehouseAsync();
        using var offered = await company.PutJsonAsync($"/api/parties/retail-buyers/{shop}", new { offered = true });
        var retail = await offered.Content.ReadFromJsonAsync<JsonElement>(Ct);

        using var refused = await SaveAsync(company.Client, Line(retail.GetProperty("id").GetGuid(), "1.00"));

        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        var problem = await refused.Content.ReadFromJsonAsync<JsonElement>(Ct);
        Assert.Equal(
            ("payments.retail_buyer_no_advance", 1, Field(retail, "name")),
            (Field(problem, "code"), problem.GetProperty("line").GetInt32(), Field(problem, "customerName")));
        Assert.Empty(await RowsAsync(company));
    }

    [Theory]
    [InlineData("PL", "PLN")]
    [InlineData("DE", "EUR")]
    public async Task A_country_without_the_posting_is_refused(string country, string currency)
    {
        await using var company = await CompanyAsync("advance-country", country, currency);

        await RefusedAsync(
            SaveAsync(company.Client, Line(await company.CreateCustomerAsync(), "1.00")),
            HttpStatusCode.Conflict,
            "payments.opening_advance_country_unsupported");
        Assert.Empty(await RowsAsync(company));
    }

    [Fact]
    public async Task A_ukrainian_company_is_refused_until_its_chart_has_an_account_for_advances()
    {
        await using var company = await CompanyAsync("advance-ua", "UA", "UAH");
        var customer = await company.CreateCustomerAsync();

        await RefusedAsync(SaveAsync(company.Client, Line(customer, "40.00")), HttpStatusCode.Conflict, NoAccount);
        // A chart that is there already, with every account but this one.
        await CustomerOpeningDebtTests.SavedAsync(company, CustomerOpeningDebtTests.Line(customer, "N", "1.00", Old));
        await RefusedAsync(SaveAsync(company.Client, Line(customer, "40.00")), HttpStatusCode.Conflict, NoAccount);
        Assert.Empty(await RowsAsync(company));

        await CreateAccountAsync(company, "6819", "Advances received");
        await MapAsync(company, "customer_advances", "6819");
        var advance = (await SavedAsync(company, Line(customer, "40.00")))[0];

        Assert.Equal([$"000 40.00 {Text(Start)}", $"6819 -40.00 {Text(Start)}"], await BookedAsync(company, Booked, advance));
        Assert.Equal("Старий аванс", Field(Assert.Single(await RowsAsync(company)), "number"));
    }

    [Fact]
    public async Task A_vat_payer_on_either_day_and_a_company_without_a_start_date_are_refused()
    {
        await using var company = await CompanyAsync("advance-vat", nonPayer: false, start: false);
        var line = Line(await company.CreateCustomerAsync(), "1.00");

        await RefusedAsync(SaveAsync(company.Client, line), HttpStatusCode.Conflict, "payments.start_date_missing");
        await company.StartedAsync(Start);
        await RefusedAsync(SaveAsync(company.Client, line), HttpStatusCode.Conflict, VatPayer);

        // A payer on the start date only, then today only.
        await company.VatStatusAsync(Text(Start.AddDays(1)), isPayer: false);
        await RefusedAsync(SaveAsync(company.Client, line), HttpStatusCode.Conflict, VatPayer);
        await company.VatStatusAsync(Text(Start.AddDays(-1)), isPayer: false);
        await company.VatStatusAsync(Text(Start.AddDays(2)), isPayer: true);
        await RefusedAsync(SaveAsync(company.Client, line), HttpStatusCode.Conflict, VatPayer);
        Assert.Empty(await RowsAsync(company));

        await company.VatStatusAsync(Text(Start.AddDays(3)), isPayer: false);
        await SavedAsync(company, line);
    }

    [Fact]
    public async Task The_start_date_stays_while_an_advance_stands()
    {
        await using var company = await CompanyAsync("advance-start");
        var advance = (await SavedAsync(company, Line(await company.CreateCustomerAsync(), "1.00")))[0];

        await RefusedAsync(company.StartAsync(Start.AddDays(-1)), HttpStatusCode.Conflict, "payments.start_date_in_use");
        await RefusedAsync(company.StartAsync(Start.AddDays(1)), HttpStatusCode.Conflict, "payments.start_date_in_use");

        await company.TrackedAsync(() => CreatedAsync(ReverseAsync(company.Client, advance)));
        await company.StartedAsync(Start.AddDays(-1));
    }

    [Fact]
    public async Task In_the_closed_period_an_advance_is_neither_saved_nor_taken_back()
    {
        await using var company = await CompanyAsync("advance-closed");
        var customer = await company.CreateCustomerAsync();
        var advance = (await SavedAsync(company, Line(customer, "1.00", "N-1")))[0];
        await CloseAsync(Start);

        await RefusedAsync(SaveAsync(company.Client, Line(customer, "1.00", "N-2")), HttpStatusCode.BadRequest, "identity.period_closed");
        await RefusedAsync(ReverseAsync(company.Client, advance), HttpStatusCode.BadRequest, "identity.period_closed");

        await CloseAsync(Start.AddDays(-1));
        await SavedAsync(company, Line(customer, "1.00", "N-2"));
        await company.TrackedAsync(() => CreatedAsync(ReverseAsync(company.Client, advance)));

        async Task CloseAsync(DateOnly until) => Assert.Equal(
            HttpStatusCode.NoContent,
            (await company.PutJsonAsync("/api/identity/company/closed-until", new { closedUntil = Text(until) })).StatusCode);
    }

    [Fact]
    public async Task An_advance_that_is_not_in_the_books_yet_is_not_taken_back()
    {
        await using var company = await CompanyAsync("advance-unbooked");
        var advance = Guid.CreateVersion7();
        await OwnerAsync($"""
            INSERT INTO payments.customer_opening_advances
              (id, tenant_id, customer_id, old_number, document_date, amount, currency, entry_date, created_at, created_by)
            VALUES ('{advance}', '{company.Tenant.Value}', '{await company.CreateCustomerAsync()}', 'N', '{Text(Old)}', 5.00, 'AZN', '{Text(Start)}', now(), gen_random_uuid())
            """);

        Assert.Equal("pending", Field(Assert.Single(await RowsAsync(company)), "books"));
        await RefusedAsync(ReverseAsync(company.Client, advance), HttpStatusCode.Conflict, "payments.original_not_booked");

        await OwnerAsync(
            "INSERT INTO ledger.posting_failures (id, tenant_id, source_type, source_event_id, payload, error_code, error_message, occurred_at) "
            + $"VALUES (gen_random_uuid(), '{company.Tenant.Value}', '{Booked}', '{advance}', '{"{}"}', 'test.failed', 'test', now())");
        Assert.Equal("failed", Field(Assert.Single(await RowsAsync(company)), "books"));
        await RefusedAsync(ReverseAsync(company.Client, advance), HttpStatusCode.Conflict, "payments.original_not_booked");
    }

    [Fact]
    public async Task Of_two_savings_of_one_number_and_of_two_undos_at_once_one_is_written()
    {
        await using var company = await CompanyAsync("advance-race");
        var customer = await company.CreateCustomerAsync();
        var key = $"opening_advance:{company.Tenant.Value}:{customer}";

        await CustomerOpeningDebtTests.AssertOneOfTwoAsync(
            await CustomerOpeningDebtTests.QueuedAsync(
                company,
                key,
                () => SaveAsync(company.Client, Line(customer, "1.00", "N")),
                () => SaveAsync(company.Client, Line(customer, "2.00", "n"))),
            Duplicate);
        Assert.Single(await RowsAsync(company));

        var advance = (await SavedAsync(company, Line(customer, "3.00", "M")))[0];
        await CustomerOpeningDebtTests.AssertOneOfTwoAsync(
            await CustomerOpeningDebtTests.QueuedAsync(
                company, key, () => ReverseAsync(company.Client, advance), () => ReverseAsync(company.Client, advance)),
            "payments.already_reversed");
        Assert.Single(await RowsAsync(company));
    }

    [Fact]
    public async Task Only_an_administrator_types_advances_and_no_other_company_or_shop_limited_member_sees_them()
    {
        await using var company = await CompanyAsync("advance-rights");
        var customer = await company.CreateCustomerAsync();
        var shop = await company.CreateWarehouseAsync();
        var advance = (await SavedAsync(company, Line(customer, "1.00", "N")))[0];

        var member = await LocationScopeSetup.MemberAsync(host.Harness, company.Client, "Sales");
        Assert.Equal(HttpStatusCode.OK, (await member.Browser.GetAsync(Advances, Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await SaveAsync(member.Browser, Line(customer, "1.00", "M"))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await ReverseAsync(member.Browser, advance)).StatusCode);

        // An old advance belongs to no shop: a member limited to one gets neither its row nor its amount in the total.
        await LocationScopeSetup.RestrictAsync(host.Harness, member.Email, shop);
        Assert.Equal(HttpStatusCode.Forbidden, (await member.Browser.GetAsync(Advances, Ct)).StatusCode);
        using var own = await member.Browser.GetAsync("/api/payments/advances/held", Ct);
        Assert.Equal(HttpStatusCode.OK, own.StatusCode);
        var held = await own.Content.ReadFromJsonAsync<JsonElement>(Ct);
        Assert.Equal(("0.00", 0), (Field(held, "total"), held.GetProperty("openingAdvances").GetArrayLength()));

        await using var other = await CompanyAsync("advance-other");
        Assert.Empty(await RowsAsync(other));
        Assert.Equal("0.00", Field(await ReadAsync(other, "/api/payments/advances/held"), "total"));
        await RefusedAsync(ReverseAsync(other.Client, advance), HttpStatusCode.NotFound, "payments.opening_advance_not_found");
        await RefusedAsync(SaveAsync(other.Client, Line(customer, "1.00")), HttpStatusCode.BadRequest, "payments.customer_not_found");
        Assert.Single(await RowsAsync(company));
    }

    private static object Line(Guid customer, string amount, string? number = null, DateOnly? documentDate = null) => new
    {
        customerId = customer,
        amount,
        number,
        documentDate = documentDate is { } day ? Text(day) : null,
    };

    private static Task<HttpResponseMessage> SaveAsync(HttpClient browser, params object[] lines) =>
        BffHarness.PostJsonAsync(browser, Advances, new { lines }, Key());

    private static Task<HttpResponseMessage> ReverseAsync(HttpClient browser, Guid advance, string? reason = "Typed wrong") =>
        BffHarness.PostJsonAsync(browser, $"{Advances}/{advance}/reverse", new { reason }, Key());

    private static Dictionary<string, string> Key() => new() { ["Idempotency-Key"] = Guid.NewGuid().ToString("N") };

    /// <summary>The ids of the saved advances, in the order of the lines, once the ledger has handled them.</summary>
    private static async Task<List<Guid>> SavedAsync(SalesHarness company, params object[] lines)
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
        [.. (await ReadAsync(company, Advances + query)).GetProperty("rows").EnumerateArray()];

    private static string? Field(JsonElement row, string name) => row.GetProperty(name).GetString();

    /// <summary>The month of <paramref name="day"/>: no till or bank money, and <paramref name="held"/> in the documents and in the journal.</summary>
    private static async Task AssertMonthAsync(SalesHarness company, DateOnly day, string held)
    {
        var month = await ReadAsync(company, $"/api/payments/month-end?month={Text(day)[..7]}");
        Assert.Equal(
            [("cash", "0.00", "0.00", true), ("bank", "0.00", "0.00", true), ("orderMoney", held, held, true)],
            month.GetProperty("checks").EnumerateArray().Select(check => (
                Field(check, "key")!, Field(check, "documents")!, Field(check, "journal")!, check.GetProperty("matches").GetBoolean())));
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

    private static async Task MapAsync(SalesHarness company, string role, string code) => Assert.Equal(
        HttpStatusCode.OK, (await company.PutJsonAsync($"/api/ledger/roles/{role}", new { accountCode = code })).StatusCode);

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
