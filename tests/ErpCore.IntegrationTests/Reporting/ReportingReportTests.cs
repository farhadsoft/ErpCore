using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ClosedXML.Excel;
using ErpCore.Infrastructure.Authorization;
using ErpCore.IntegrationTests.Auth;
using ErpCore.IntegrationTests.Sales;
using ErpCore.Modules.Reporting.Contracts;
using ErpCore.SharedKernel;
using Microsoft.Extensions.DependencyInjection;

namespace ErpCore.IntegrationTests.Reporting;

/// <summary>
/// The three reports and their exports over <see cref="GoldenCompany"/>: the figures the seed promises, the receivables aged by due
/// date, the reconciliation equal to the ledger, the export byte-for-byte equal to the API, and one company that sees none of it.
/// </summary>
public sealed class ReportingReportTests(PostgresFixture postgres, GoldenCompany golden)
    : IAsyncLifetime, IClassFixture<GoldenCompany>, IClassFixture<PostgresFixture>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static readonly string[] SalesRole = ["Sales"];

    public ValueTask InitializeAsync() => golden.EnsureAsync(postgres);

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    [Fact]
    public async Task Sales_by_customer_sums_the_credit_note_and_reads_the_name_in_one_batch()
    {
        var report = await JsonAsync("/api/reporting/sales?from=2026-01-01&to=2026-02-28&groupBy=customer");

        var row = Assert.Single(report.GetProperty("rows").EnumerateArray());
        Assert.Equal("=cmd Sp. z o.o.", row.GetProperty("label").GetString());
        Assert.Equal(50.00m, Amount(row, "net"));
        Assert.Equal(10.00m, Amount(row, "vat"));
        Assert.Equal(60.00m, Amount(row, "gross"));
        Assert.Equal(50.00m, Amount(report.GetProperty("totals"), "net"));
        Assert.Equal("PLN", report.GetProperty("currency").GetString());
    }

    [Fact]
    public async Task Sales_by_product_keeps_quantity_and_names_the_product_at_posting()
    {
        var report = await JsonAsync("/api/reporting/sales?from=2026-01-01&to=2026-02-28&groupBy=product");

        var rows = report.GetProperty("rows").EnumerateArray().ToList();
        Assert.Equal(2, rows.Count);
        var goods = rows.Single(row => Amount(row, "net") == 40.00m);
        Assert.Equal("Widget", goods.GetProperty("label").GetString());
        Assert.Equal(2m, Amount(goods, "quantity"));
        Assert.Equal("C62", goods.GetProperty("unit").GetString());

        var service = rows.Single(row => Amount(row, "net") == 10.00m);
        Assert.Equal(1m, Amount(service, "quantity"));
    }

    [Fact]
    public async Task With_all_the_whole_report_is_one_answer()
    {
        const string report = "/api/reporting/sales?from=2026-01-01&to=2026-02-28&groupBy=product";
        var paged = await JsonAsync(report);
        var rows = paged.GetProperty("rows").GetArrayLength();
        var first = await JsonAsync($"{report}&limit=1");
        Assert.Single(first.GetProperty("rows").EnumerateArray());

        var whole = await JsonAsync($"{report}&limit=1&all=true");

        Assert.Equal(rows, whole.GetProperty("rows").GetArrayLength());
        Assert.Equal(JsonValueKind.Null, whole.GetProperty("nextCursor").ValueKind);
    }

    [Fact]
    public async Task Sales_by_period_puts_the_credit_note_in_its_own_month()
    {
        var january = await JsonAsync("/api/reporting/sales?from=2026-01-01&to=2026-01-31&groupBy=period");
        var januaryRow = Assert.Single(january.GetProperty("rows").EnumerateArray());
        Assert.Equal("2026-01", januaryRow.GetProperty("key").GetString());
        Assert.Equal(70.00m, Amount(januaryRow, "net"));

        var february = await JsonAsync("/api/reporting/sales?from=2026-02-01&to=2026-02-28&groupBy=period");
        var februaryRow = Assert.Single(february.GetProperty("rows").EnumerateArray());
        Assert.Equal(-20.00m, Amount(februaryRow, "net"));
        Assert.Equal(-4.60m, Amount(februaryRow, "vat"));
        Assert.Equal(-24.60m, Amount(februaryRow, "gross"));
    }

    [Fact]
    public async Task The_sales_report_reconciles_with_the_ledger_on_posted_documents()
    {
        var report = await JsonAsync("/api/reporting/sales?from=2026-01-01&to=2026-02-28&groupBy=period");

        var reconciliation = report.GetProperty("reconciliation");
        Assert.True(reconciliation.GetProperty("matches").GetBoolean());
        Assert.Equal(50.00m, Amount(reconciliation, "subLedger"));
        Assert.Equal(50.00m, Amount(reconciliation, "ledger"));
        Assert.Equal(0m, Amount(reconciliation, "difference"));
        Assert.Equal(0, reconciliation.GetProperty("pendingPostings").GetInt32());
        Assert.Equal(0, reconciliation.GetProperty("unresolvedFailures").GetInt32());
    }

    [Fact]
    public async Task A_customer_filtered_sales_report_reconciles_the_whole_period_and_says_so()
    {
        // Journal lines carry account codes, not customers, so a filtered report reconciles the unfiltered period: the rows and the
        // totals narrow, the comparison does not, and the note tells the reader why. Passing the filtered lines to the reconciliation
        // (the mutation) makes subLedger 0 against the ledger's 50 and turns this red.
        var filtered = await JsonAsync(
            $"/api/reporting/sales?from=2026-01-01&to=2026-02-28&groupBy=customer&customerId={golden.Data.OtherCustomer}");

        Assert.Empty(filtered.GetProperty("rows").EnumerateArray());
        var reconciliation = filtered.GetProperty("reconciliation");
        Assert.True(reconciliation.GetProperty("matches").GetBoolean());
        Assert.Equal(0m, Amount(reconciliation, "difference"));
        Assert.Equal(50.00m, Amount(reconciliation, "subLedger"));
        Assert.Equal("reconciliation.unfiltered_only", reconciliation.GetProperty("note").GetString());

        var unfiltered = await JsonAsync("/api/reporting/sales?from=2026-01-01&to=2026-02-28&groupBy=customer");
        Assert.Equal(JsonValueKind.Null, unfiltered.GetProperty("reconciliation").GetProperty("note").ValueKind);
    }

    [Fact]
    public async Task Receivables_age_the_invoice_by_its_due_date_at_a_past_date()
    {
        var report = await JsonAsync("/api/reporting/receivables?asOf=2026-02-20");

        var row = Assert.Single(report.GetProperty("rows").EnumerateArray());
        Assert.Equal(30.00m, Amount(row, "days1To30"));
        Assert.Equal(0m, Amount(row, "current"));
        Assert.Equal(30.00m, Amount(row, "total"));
        Assert.Equal(30.00m, Amount(report.GetProperty("totals"), "total"));

        var reconciliation = report.GetProperty("reconciliation");
        Assert.True(reconciliation.GetProperty("matches").GetBoolean());
        Assert.Equal(30.00m, Amount(reconciliation, "subLedger"));
        Assert.Equal(30.00m, Amount(reconciliation, "ledger"));
    }

    [Theory]
    [InlineData("2025-12-31")]
    [InlineData("2026-01-31")]
    [InlineData("2026-02-14")]
    [InlineData("2026-02-20")]
    [InlineData("2026-12-31")]
    [InlineData("2027-01-15")]
    public async Task The_home_page_says_the_same_as_the_receivables_and_the_sales_by_month(string asOf)
    {
        await HomeDebts.AssertAgreeAsync(golden.Sales.Client, asOf, await JsonAsync($"/api/reporting/receivables?asOf={asOf}"));

        var day = DateOnly.Parse(asOf, System.Globalization.CultureInfo.InvariantCulture);
        var month = new DateOnly(day.Year, day.Month, 1);
        var report = await JsonAsync(
            $"/api/reporting/sales?from={month.AddMonths(-11):yyyy-MM-dd}&to={month.AddMonths(1).AddDays(-1):yyyy-MM-dd}&groupBy=period");
        var sold = report.GetProperty("rows").EnumerateArray().ToDictionary(row => row.GetProperty("key").GetString()!, row => Amount(row, "net"));

        var sales = (await JsonAsync($"/api/reporting/dashboard?asOf={asOf}")).GetProperty("sales");
        var expected = Enumerable.Range(-11, 12)
            .Select(offset => $"{month.AddMonths(offset):yyyy-MM}")
            .Select(key => (key, sold.GetValueOrDefault(key)))
            .ToList();
        Assert.Equal(
            expected,
            sales.GetProperty("trend").EnumerateArray().Select(point => (point.GetProperty("month").GetString()!, Amount(point, "amount"))));
        Assert.Equal(expected[^1].Item2, Amount(sales, "thisMonth"));
        Assert.Equal(expected[^2].Item2, Amount(sales, "lastMonth"));
    }

    [Fact]
    public async Task Receivables_before_the_credit_and_the_payment_show_the_gross_as_current()
    {
        var report = await JsonAsync("/api/reporting/receivables?asOf=2026-01-31");

        var row = Assert.Single(report.GetProperty("rows").EnumerateArray());
        Assert.Equal(84.60m, Amount(row, "current"));
        Assert.Equal(84.60m, Amount(row, "total"));
        Assert.Equal(0m, Amount(row, "creditBalance"));
    }

    [Fact]
    public async Task The_stock_report_shows_the_movements_up_to_the_utc_day_of_the_query()
    {
        var today = await JsonAsync($"/api/reporting/stock?asOf={golden.Data.SeededOn:yyyy-MM-dd}");
        var rows = today.GetProperty("rows").EnumerateArray().ToList();

        // The product that holds only a zero-cost unit is on hand and worth nothing: it must be a row, not be filtered out.
        var free = rows.Single(row => row.GetProperty("productId").GetGuid() == golden.Data.FreeProduct);
        Assert.Equal(1m, Amount(free, "quantity"));
        Assert.Equal(0m, Amount(free, "value"));

        var goods = rows.Single(row => row.GetProperty("productId").GetGuid() == golden.Data.Goods);
        // 10 + 5 - 7 received/issued, then 3 issued by the invoice and 1 returned by the credit note.
        Assert.Equal(6m, Amount(goods, "quantity"));
        Assert.Equal(6.60m, Amount(goods, "value"));

        Assert.Equal(7m, Amount(today, "totalQuantity"));
        Assert.Equal(6.60m, Amount(today, "totalValue"));

        var reconciliation = today.GetProperty("reconciliation");
        Assert.True(reconciliation.GetProperty("matches").GetBoolean());
        Assert.Equal(6.60m, Amount(reconciliation, "ledger"));
        Assert.Equal(0m, Amount(reconciliation, "notPostedToLedger"));
        // The zero-cost receipt has no journal entry by design and must not read as a posting in flight.
        Assert.Equal(0, reconciliation.GetProperty("pendingPostings").GetInt32());

        // A receipt and a sale stand on their document's date (GH #889); the hand issue of 7 is dated the day it posted.
        var yesterday = await JsonAsync($"/api/reporting/stock?asOf={golden.Data.SeededOn.AddDays(-1):yyyy-MM-dd}");
        var earlier = yesterday.GetProperty("rows").EnumerateArray().Single(row => row.GetProperty("productId").GetGuid() == golden.Data.Goods);
        Assert.Equal(13m, Amount(earlier, "quantity"));
        Assert.Equal(14.30m, Amount(earlier, "value"));

        var before = await JsonAsync("/api/reporting/stock?asOf=2025-12-31");
        Assert.Empty(before.GetProperty("rows").EnumerateArray());
        Assert.Equal(0m, Amount(before, "totalValue"));
    }

    [Fact]
    public async Task The_xlsx_export_carries_the_same_rows_as_the_api_and_a_formula_name_as_text()
    {
        var api = await JsonAsync("/api/reporting/sales?from=2026-01-01&to=2026-02-28&groupBy=customer");
        var expected = Assert.Single(api.GetProperty("rows").EnumerateArray());

        var response = await golden.Sales.Client.GetAsync(
            "/api/reporting/sales/export?from=2026-01-01&to=2026-02-28&groupBy=customer&format=xlsx",
            Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        using var stream = new MemoryStream(await response.Content.ReadAsByteArrayAsync(Ct));
        using var workbook = new XLWorkbook(stream);
        var sheet = workbook.Worksheet(1);

        // The API keeps the name as entered; the file carries it with the spreadsheet guard's apostrophe, as the CSV does.
        Assert.Equal("'" + expected.GetProperty("label").GetString(), sheet.Cell(2, 1).GetString());
        Assert.Equal(XLDataType.Text, sheet.Cell(2, 1).DataType);
        Assert.False(sheet.Cell(2, 1).HasFormula);
        Assert.Equal((double) Amount(expected, "net"), sheet.Cell(2, 2).GetDouble(), 10);
        Assert.Equal("#,##0.00", sheet.Cell(2, 2).Style.NumberFormat.Format);
        Assert.Equal("Total", sheet.Cell(3, 1).GetString());
        Assert.Equal((double) Amount(api.GetProperty("totals"), "gross"), sheet.Cell(3, 4).GetDouble(), 10);
    }

    [Fact]
    public async Task The_csv_export_is_bom_prefixed_and_quotes_a_formula_like_name()
    {
        var response = await golden.Sales.Client.GetAsync(
            "/api/reporting/sales/export?from=2026-01-01&to=2026-02-28&groupBy=customer&format=csv",
            Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var bytes = await response.Content.ReadAsByteArrayAsync(Ct);
        Assert.Equal(new byte[] { 0xEF, 0xBB, 0xBF }, bytes[..3]);
        var text = System.Text.Encoding.UTF8.GetString(bytes[3..]);
        Assert.Contains("'=cmd Sp. z o.o.", text, StringComparison.Ordinal);
        // The API's own figure, in the row the API returned.
        Assert.Contains(",50.00,10.00,60.00,", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_member_holding_only_the_export_permission_cannot_download_a_report()
    {
        // The other leg of the export route: reporting.export alone is not enough, the report's own permission is required too.
        var company = await golden.OpenCompanyAsync(postgres, "reports-export-only");
        HttpClient? browser = null;
        try
        {
            var role = await CreateRoleAsync(postgres, company.Tenant, ReportingPermissions.Export);
            var email = $"reports-{Guid.NewGuid():N}@example.com";
            Assert.Equal(HttpStatusCode.Created, (await BffHarness.InviteAsync(company.Client, email, new[] { role })).StatusCode);
            await company.Handler.AcceptInvitationAsync(company.Client, email);

            browser = company.Handler.NewBrowser();
            await BffHarness.LoginAsync(browser, email);
            var user = await browser.GetFromJsonAsync<JsonElement>("/bff/user", Ct);
            Assert.Equal(email, user.GetProperty("email").GetString());

            var export = await browser.GetAsync("/api/reporting/sales/export?from=2026-01-01&to=2026-01-31&format=csv", Ct);
            Assert.Equal(HttpStatusCode.Forbidden, export.StatusCode);

            // The same member may not read the report itself either, so the refusal is not only the export's.
            Assert.Equal(HttpStatusCode.Forbidden, (await browser.GetAsync("/api/reporting/sales", Ct)).StatusCode);
        }
        finally
        {
            browser?.Dispose();
            await company.DisposeAsync();
        }
    }

    /// <summary>A role of the company holding exactly one permission; there is no route that creates one (see PermissionMatrixTests).</summary>
    private static async Task<string> CreateRoleAsync(PostgresFixture postgres, TenantId tenant, string permission)
    {
        var name = $"r-{Guid.NewGuid():N}";
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        Assert.Equal(
            1,
            await TestDatabase.ExecuteAsync(
                owner,
                $"INSERT INTO identity.tenant_roles (id, tenant_id, name) VALUES (gen_random_uuid(), '{tenant.Value}', '{name}')",
                Ct));
        Assert.Equal(
            1,
            await TestDatabase.ExecuteAsync(
                owner,
                $"INSERT INTO identity.tenant_role_permissions (role_id, permission, tenant_id) SELECT id, '{permission}', tenant_id FROM identity.tenant_roles WHERE name = '{name}'",
                Ct));
        return name;
    }

    [Fact]
    public async Task A_member_of_the_sales_role_reads_the_sales_report_but_its_export_is_refused()
    {
        // A company of its own: the invitation is accepted in the admin's browser (a fresh browser has no company, so the trail's
        // row-level policy refuses its audit row), which signs the member in there and leaves the admin's BFF session in place.
        var company = await golden.OpenCompanyAsync(postgres, "reports-role");
        HttpClient? browser = null;
        try
        {
            var email = $"reports-{Guid.NewGuid():N}@example.com";
            Assert.Equal(HttpStatusCode.Created, (await BffHarness.InviteAsync(company.Client, email, SalesRole)).StatusCode);
            await company.Handler.AcceptInvitationAsync(company.Client, email);

            // The admin's BFF cookie is still what the company browser sends, so the member signs in in a browser of its own.
            browser = company.Handler.NewBrowser();
            await BffHarness.LoginAsync(browser, email);

            // Prove who acts before asserting what they may do: a session mix-up must fail here, not look like a permission bug.
            var user = await browser.GetFromJsonAsync<JsonElement>("/bff/user", Ct);
            Assert.Equal(email, user.GetProperty("email").GetString());

            Assert.Equal(HttpStatusCode.OK, (await browser.GetAsync("/api/reporting/sales?from=2026-01-01&to=2026-02-28", Ct)).StatusCode);
            // The home page holds the sales tile only: what is owed to the company and what is out of stock are other reports' rights.
            var dashboard = await browser.GetFromJsonAsync<JsonElement>("/api/reporting/dashboard", Ct);
            Assert.Equal(JsonValueKind.Object, dashboard.GetProperty("sales").ValueKind);
            Assert.Equal(JsonValueKind.Null, dashboard.GetProperty("receivables").ValueKind);
            Assert.Equal(JsonValueKind.Null, dashboard.GetProperty("stock").ValueKind);

            // The export needs reporting.export as well, which the Sales starter role does not hold.
            var export = await browser.GetAsync("/api/reporting/sales/export?from=2026-01-01&to=2026-02-28&format=csv", Ct);
            Assert.Equal(HttpStatusCode.Forbidden, export.StatusCode);

            // And a report of another module is refused outright.
            Assert.Equal(HttpStatusCode.Forbidden, (await browser.GetAsync("/api/reporting/receivables", Ct)).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await browser.GetAsync("/api/reporting/stock", Ct)).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await browser.GetAsync("/api/reporting/stock?groupBy=warehouse", Ct)).StatusCode);
        }
        finally
        {
            browser?.Dispose();
            await company.DisposeAsync();
        }
    }

    [Fact]
    public async Task Another_company_sees_none_of_the_golden_company()
    {
        var other = await golden.OpenCompanyAsync(postgres, "reports-other");
        try
        {
            var sales = await ReadAsync(other.Client, "/api/reporting/sales?from=2026-01-01&to=2026-02-28&groupBy=customer");
            Assert.Empty(sales.GetProperty("rows").EnumerateArray());
            Assert.Equal(0m, Amount(sales.GetProperty("totals"), "net"));
            Assert.True(sales.GetProperty("reconciliation").GetProperty("matches").GetBoolean());

            var receivables = await ReadAsync(other.Client, "/api/reporting/receivables?asOf=2026-02-20");
            Assert.Empty(receivables.GetProperty("rows").EnumerateArray());

            var stock = await ReadAsync(other.Client, $"/api/reporting/stock?asOf={golden.Data.SeededOn:yyyy-MM-dd}");
            Assert.Empty(stock.GetProperty("rows").EnumerateArray());
            Assert.Equal(0m, Amount(stock, "totalValue"));
        }
        finally
        {
            await other.DisposeAsync();
        }
    }

    [Fact]
    public async Task Another_company_exports_and_dashboard_hold_none_of_the_golden_company()
    {
        // The export files and the dashboard ride the same queries, so they ride the same row-level security: a second company
        // must get header + Total only, never the golden rows, and zeros everywhere. The asOf dates straddle the golden seed
        // (Jan–Feb 2026), so a leaked figure is visible, not merely absent.
        var other = await golden.OpenCompanyAsync(postgres, "reports-other-exports");
        try
        {
            var queries = new Dictionary<string, string>
            {
                ["sales"] = "from=2026-01-01&to=2026-02-28&groupBy=customer",
                ["stock"] = $"asOf={golden.Data.SeededOn:yyyy-MM-dd}",
                ["receivables"] = "asOf=2026-02-20",
            };

            foreach (var (report, query) in queries)
            {
                var csv = await other.Client.GetAsync($"/api/reporting/{report}/export?{query}&format=csv", Ct);
                Assert.Equal(HttpStatusCode.OK, csv.StatusCode);
                var text = System.Text.Encoding.UTF8.GetString((await csv.Content.ReadAsByteArrayAsync(Ct))[3..]);
                Assert.True(!text.Contains("=cmd Sp. z o.o.", StringComparison.Ordinal), $"{report} csv leaked the golden name:\n{text}");
                Assert.True(text.Trim().Split('\n').Length == 2, $"{report} csv holds more than header + Total:\n{text}");

                var xlsx = await other.Client.GetAsync($"/api/reporting/{report}/export?{query}&format=xlsx", Ct);
                Assert.Equal(HttpStatusCode.OK, xlsx.StatusCode);
                using var stream = new MemoryStream(await xlsx.Content.ReadAsByteArrayAsync(Ct));
                using var workbook = new XLWorkbook(stream);
                var sheet = workbook.Worksheet(1);
                Assert.True(sheet.LastRowUsed()!.RowNumber() == 2,
                    $"{report} xlsx leaked rows: {string.Join(" | ", sheet.RowsUsed().Select(row => string.Join(",", row.Cells().Select(cell => cell.GetString()))))}");
                Assert.Equal("Total", sheet.Cell(2, 1).GetString());
                for (var column = 2; column <= sheet.LastColumnUsed()!.ColumnNumber(); column++)
                {
                    var cell = sheet.Cell(2, column);
                    if (cell.DataType == XLDataType.Number)
                    {
                        Assert.Equal(0.0, cell.GetDouble(), 10);
                    }
                }
            }

            var dashboard = await ReadAsync(other.Client, "/api/reporting/dashboard?asOf=2026-02-20");
            Assert.Equal("0.00", dashboard.GetProperty("sales").GetProperty("thisMonth").GetString());
            Assert.All(
                dashboard.GetProperty("sales").GetProperty("trend").EnumerateArray(),
                point => Assert.Equal("0.00", point.GetProperty("amount").GetString()));
            Assert.Equal("0.00", dashboard.GetProperty("receivables").GetProperty("open").GetString());
            Assert.Equal("0.00", dashboard.GetProperty("stock").GetProperty("value").GetString());
        }
        finally
        {
            await other.DisposeAsync();
        }
    }

    [Fact]
    public async Task A_credit_note_after_full_payment_is_a_negative_balance_in_its_own_column()
    {
        var company = await golden.OpenCompanyAsync(postgres, "reports-credit");
        try
        {
            var warehouse = await company.CreateWarehouseAsync();
            var goods = await company.CreateProductAsync("P-C");
            var customer = await company.CreateCustomerAsync("Credit Co", "1111111111");
            await company.TrackedAsync(() => company.ReceiveAsync(warehouse, goods, 10m, 1.00m));

            var invoice = await company.DraftAsync(customer, warehouse, goods, 3m, 20.00m, issueDate: "2026-02-01");
            await company.TrackedAsync(async () =>
                Assert.Equal(HttpStatusCode.OK, (await company.PostAsync(invoice)).StatusCode));

            // Paid in full, then a unit comes back: the customer now holds a credit balance.
            await company.TrackedAsync(async () =>
            {
                var paid = await BffHarness.PostJsonAsync(
                    company.Client,
                    "/api/payments/payments",
                    new { invoiceId = invoice, paymentDate = "2026-02-02", method = "bank", amount = "73.80" });
                Assert.True(paid.StatusCode == HttpStatusCode.Created, await paid.Content.ReadAsStringAsync(Ct));
            });

            var credit = await BffHarness.PostJsonAsync(
                company.Client,
                $"/api/sales/invoices/{invoice}/credit-notes",
                new { issueDate = "2026-02-03", lines = new[] { new { invoiceLineId = await FirstLineAsync(company, invoice), quantity = "1" } } });
            Assert.Equal(HttpStatusCode.Created, credit.StatusCode);
            var creditId = (await credit.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();
            await company.TrackedAsync(async () =>
                Assert.Equal(HttpStatusCode.OK, (await company.PostAsync(creditId)).StatusCode));

            var report = await ReadAsync(company.Client, "/api/reporting/receivables?asOf=2026-02-28");
            var row = Assert.Single(report.GetProperty("rows").EnumerateArray());
            Assert.Equal(-24.60m, Amount(row, "creditBalance"));
            Assert.Equal(-24.60m, Amount(row, "total"));
            Assert.Equal(-24.60m, Amount(report.GetProperty("totals"), "creditBalance"));
        }
        finally
        {
            await company.DisposeAsync();
        }
    }

    [Fact]
    public async Task A_payment_dated_before_the_report_date_counts_even_when_it_was_entered_after_it()
    {
        var company = await golden.OpenCompanyAsync(postgres, "reports-late");
        try
        {
            var warehouse = await company.CreateWarehouseAsync();
            var goods = await company.CreateProductAsync("P-L");
            var customer = await company.CreateCustomerAsync("Late Co", "1111111111");
            await company.TrackedAsync(() => company.ReceiveAsync(warehouse, goods, 10m, 1.00m));

            var invoice = await company.DraftAsync(customer, warehouse, goods, 1m, 100.00m, issueDate: "2026-02-01");
            await company.TrackedAsync(async () =>
                Assert.Equal(HttpStatusCode.OK, (await company.PostAsync(invoice)).StatusCode));

            Assert.Equal(123.00m, await OutstandingAsync(company, "2026-02-10"));

            // Entered now, dated the ninth: the report for the tenth changes, because the payment date is the allocation date.
            await company.TrackedAsync(async () =>
            {
                var partial = await BffHarness.PostJsonAsync(
                    company.Client,
                    "/api/payments/payments",
                    new { invoiceId = invoice, paymentDate = "2026-02-09", method = "cash", amount = "23.00" });
                Assert.True(partial.StatusCode == HttpStatusCode.Created, await partial.Content.ReadAsStringAsync(Ct));
            });

            Assert.Equal(100.00m, await OutstandingAsync(company, "2026-02-10"));
            Assert.Equal(100.00m, await OutstandingAsync(company, "2026-02-09"));
            Assert.Equal(123.00m, await OutstandingAsync(company, "2026-02-08"));
        }
        finally
        {
            await company.DisposeAsync();
        }
    }

    [Fact]
    public async Task A_posted_zero_value_invoice_is_not_pending_in_receivables()
    {
        // A 0.00 invoice is allowed (only a negative price is refused). On a service product there is no cost leg either, so the
        // ledger's posting is empty and no journal entry is written (PostingRules merges away zero lines); counting the document
        // as pending anyway would read "Posting in progress (1 document)" forever (removing the Gross != 0 exemption turns this red).
        var company = await golden.OpenCompanyAsync(postgres, "reports-zero");
        try
        {
            var customer = await company.CreateCustomerAsync("Zero Co", "1111111111");
            var warehouse = await company.CreateWarehouseAsync();
            var service = await company.CreateProductAsync("S-Z", kind: "service", vatRate: "23");

            var invoice = await company.DraftAsync(customer, warehouse, service, 1m, 0.00m, issueDate: "2026-02-01");
            await company.TrackedAsync(async () =>
                Assert.Equal(HttpStatusCode.OK, (await company.PostAsync(invoice)).StatusCode));

            var report = await ReadAsync(company.Client, "/api/reporting/receivables?asOf=2026-02-20");
            var reconciliation = report.GetProperty("reconciliation");
            Assert.Equal(0, reconciliation.GetProperty("pendingPostings").GetInt32());
            Assert.True(reconciliation.GetProperty("matches").GetBoolean());
        }
        finally
        {
            await company.DisposeAsync();
        }
    }

    [Fact]
    public async Task The_dashboard_holds_no_sales_tile_for_a_member_without_the_sales_report_right()
    {
        var company = await golden.OpenCompanyAsync(postgres, "reports-no-sales-tile");
        HttpClient? browser = null;
        try
        {
            var email = $"reports-{Guid.NewGuid():N}@example.com";
            Assert.Equal(HttpStatusCode.Created, (await BffHarness.InviteAsync(company.Client, email, SalesRole)).StatusCode);
            await company.Handler.AcceptInvitationAsync(company.Client, email);

            // Every right but reporting.sales, the dashboard among them. No starter role is made so; a role made by hand can be.
            var every = company.Handler.Factory.Services.GetRequiredService<PermissionSet>().All;
            await LocationScopeSetup.GrantAsync(
                company.Handler, company.Client, email, [.. every.Where(permission => permission != ReportingPermissions.SalesReport)]);

            browser = company.Handler.NewBrowser();
            await BffHarness.LoginAsync(browser, email);
            var user = await browser.GetFromJsonAsync<JsonElement>("/bff/user", Ct);
            Assert.Equal(email, user.GetProperty("email").GetString());

            var dashboard = await browser.GetFromJsonAsync<JsonElement>("/api/reporting/dashboard", Ct);
            Assert.Equal(JsonValueKind.Null, dashboard.GetProperty("sales").ValueKind);
            // The other tiles are there, so the missing one is the sales right's doing and not an empty page.
            Assert.Equal(JsonValueKind.Object, dashboard.GetProperty("receivables").ValueKind);
            Assert.Equal(JsonValueKind.Object, dashboard.GetProperty("stock").ValueKind);
            Assert.Equal(HttpStatusCode.Forbidden, (await browser.GetAsync("/api/reporting/sales", Ct)).StatusCode);
        }
        finally
        {
            browser?.Dispose();
            await company.DisposeAsync();
        }
    }

    private static async Task<decimal> OutstandingAsync(SalesHarness company, string asOf)
    {
        var report = await ReadAsync(company.Client, $"/api/reporting/receivables?asOf={asOf}");
        await HomeDebts.AssertAgreeAsync(company.Client, asOf, report);
        var rows = report.GetProperty("rows").EnumerateArray().ToList();
        return rows.Count == 0 ? 0m : Amount(rows[0], "total");
    }

    private static async Task<Guid> FirstLineAsync(SalesHarness company, Guid invoice)
    {
        var document = await company.Client.GetFromJsonAsync<JsonElement>($"/api/sales/invoices/{invoice}", Ct);
        return document.GetProperty("lines").EnumerateArray().First().GetProperty("id").GetGuid();
    }

    [Fact]
    public async Task A_payment_or_credit_note_dated_before_its_invoice_shows_on_the_receivables_banner()
    {
        // The banner compares the table's own total with 211. An invoice not yet issued on the chosen day is not in the table, so
        // money or a credit note already in the ledger for it is a difference the reader has to see.
        await using var company = await golden.OpenCompanyAsync(postgres, "reports-early");
        var customer = await company.CreateCustomerAsync();
        var service = await company.CreateProductAsync("S-EARLY", kind: "service", vatRate: "23");

        var invoice = await company.DraftAsync(customer, await company.CreateWarehouseAsync(), service, 1m, 100.00m, issueDate: "2026-02-10");
        await company.TrackedAsync(async () => Assert.Equal(HttpStatusCode.OK, (await company.PostAsync(invoice)).StatusCode));
        await company.TrackedAsync(async () => Assert.Equal(
            HttpStatusCode.Created,
            (await company.PostJsonAsync(
                "/api/payments/payments",
                new { invoiceId = invoice, paymentDate = "2026-02-09", method = "bank", amount = "10.00" })).StatusCode));

        var early = await ReadAsync(company.Client, "/api/reporting/receivables?asOf=2026-02-09");
        await HomeDebts.AssertAgreeAsync(company.Client, "2026-02-09", early);
        Assert.Empty(early.GetProperty("rows").EnumerateArray());
        var reconciliation = early.GetProperty("reconciliation");
        Assert.False(reconciliation.GetProperty("matches").GetBoolean());
        Assert.Equal(0m, Amount(reconciliation, "subLedger"));
        Assert.Equal(-10.00m, Amount(reconciliation, "ledger"));

        var issued = await ReadAsync(company.Client, "/api/reporting/receivables?asOf=2026-02-10");
        Assert.True(issued.GetProperty("reconciliation").GetProperty("matches").GetBoolean());

        // A note dated before its invoice can no longer be written; one posted before the rule is made by moving its dates.
        var posted = await ReadAsync(company.Client, $"/api/sales/invoices/{invoice}");
        var line = posted.GetProperty("lines").EnumerateArray().Single().GetProperty("id").GetGuid();
        var created = await company.PostJsonAsync(
            $"/api/sales/invoices/{invoice}/credit-notes",
            new { issueDate = "2026-02-10", kind = "price", lines = new[] { new { invoiceLineId = line, newUnitPrice = "50" } } });
        Assert.True(created.StatusCode == HttpStatusCode.Created, await created.Content.ReadAsStringAsync(Ct));
        var note = (await created.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();
        await company.TrackedAsync(async () => Assert.Equal(HttpStatusCode.OK, (await company.PostAsync(note)).StatusCode));
        await using (var owner = await TestDatabase.OpenOwnerConnectionAsync(company.Handler.OwnerConnectionString, Ct))
        {
            await TestDatabase.ExecuteAsync(owner, $"SELECT set_config('app.tenant_id', '{company.Tenant.Value}', false)", Ct);
            foreach (var (table, column, key) in new[] { ("sales.invoices", "issue_date", "id"), ("ledger.journal_entries", "date", "source_event_id") })
            {
                await TestDatabase.ExecuteAsync(owner, $"ALTER TABLE {table} DISABLE TRIGGER USER", Ct);
                await TestDatabase.ExecuteAsync(owner, $"UPDATE {table} SET {column} = DATE '2026-02-09' WHERE {key} = '{note}'", Ct);
                await TestDatabase.ExecuteAsync(owner, $"ALTER TABLE {table} ENABLE TRIGGER USER", Ct);
            }
        }

        var noted = (await ReadAsync(company.Client, "/api/reporting/receivables?asOf=2026-02-09")).GetProperty("reconciliation");
        Assert.False(noted.GetProperty("matches").GetBoolean());
        Assert.Equal(0m, Amount(noted, "subLedger"));
        Assert.Equal(-71.50m, Amount(noted, "ledger"));
    }

    private async Task<JsonElement> JsonAsync(string path) => await ReadAsync(golden.Sales.Client, path);

    private static async Task<JsonElement> ReadAsync(HttpClient client, string path)
    {
        var response = await client.GetAsync(path, Ct);
        Assert.True(response.IsSuccessStatusCode, $"{path} answered {(int) response.StatusCode}: {await response.Content.ReadAsStringAsync(Ct)}");
        return await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
    }

    private static decimal Amount(JsonElement element, string name) =>
        decimal.Parse(element.GetProperty(name).GetString()!, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture);
}
