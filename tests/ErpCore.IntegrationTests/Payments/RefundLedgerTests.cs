using System.Globalization;
using System.Net;
using System.Text.Json;
using ErpCore.IntegrationTests.Reporting;
using ErpCore.IntegrationTests.Sales;
using static ErpCore.IntegrationTests.Payments.RefundCompany;

namespace ErpCore.IntegrationTests.Payments;

/// <summary>
/// A refund, and an undone payment or refund, in the books: the payment's entry with the sides swapped, the receivables report and its comparison with the ledger, a
/// posting the ledger refused and later took, and the entries nobody reverses by hand. The Polish chart: 100 cash, 120 bank, 200 receivables.
/// </summary>
public sealed class RefundLedgerTests(PostgresFixture postgres, RefundHost host) : IAsyncLifetime, IClassFixture<RefundHost>, IClassFixture<PostgresFixture>
{
    private RefundCompany _company = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        await host.EnsureStartedAsync(postgres);
        _company = await OpenAsync(host, "refund-ledger");
    }

    public async ValueTask DisposeAsync() => await _company.DisposeAsync();

    [Theory]
    [InlineData("cash", "100")]
    [InlineData("card", "120")]
    [InlineData("bank", "120")]
    public async Task The_money_leaves_the_account_it_came_to_and_the_receivable_goes_up(string method, string account)
    {
        var invoice = await _company.InvoiceAsync();
        var payment = await TrackedAsync(() => _company.PayAsync(invoice, "100.00", method, Today.AddDays(-5)));
        await _company.Sales.TrackedAsync(() => _company.CreditAsync(invoice, 4, Today.AddDays(-5)));
        var refund = await TrackedAsync(() => _company.RefundAsync(invoice, "40.00", method, method == "cash" ? null : Today));

        Assert.Equal(method, payment.GetProperty("method").GetString());
        Assert.Equal(method, refund.GetProperty("method").GetString());
        Assert.All(await _company.RowsAsync($"?invoiceId={invoice.Id}"), row => Assert.Equal(method, row.GetProperty("method").GetString()));

        Assert.Equal(
            new Dictionary<string, decimal> { [account] = 100.00m, ["200"] = -100.00m },
            await LinesAsync("payments.payment", Id(payment)));
        Assert.Equal(
            new Dictionary<string, decimal> { ["200"] = 40.00m, [account] = -40.00m },
            await LinesAsync("payments.refund", Id(refund)));
    }

    [Fact]
    public async Task A_method_other_than_cash_card_and_bank_is_refused()
    {
        var invoice = await _company.OwedInvoiceAsync();

        await RefusedAsync(_company.PayAsync(invoice, "10.00", "cheque", Today), HttpStatusCode.BadRequest, "payments.method_invalid");
        await RefusedAsync(_company.RefundAsync(invoice, "10.00", "cheque", Today), HttpStatusCode.BadRequest, "payments.method_invalid");
    }

    [Fact]
    public async Task The_receivables_report_owes_the_buyer_until_the_refund_and_agrees_with_the_ledger()
    {
        var invoice = await TrackedOwedInvoiceAsync();
        await TrackedAsync(() => _company.RefundAsync(invoice, "40.00", "bank", Today.AddDays(-1)));

        await AssertOwedAsync(Today.AddDays(-2), 100.00m);
        await AssertOwedAsync(Today.AddDays(-1), 60.00m);

        await TrackedAsync(() => _company.RefundAsync(invoice, "60.00", "cash"));
        await AssertOwedAsync(Today.AddDays(-1), 60.00m);
        var settled = await ReportAsync(Today);
        Assert.Empty(settled.GetProperty("rows").EnumerateArray());
        AssertAgrees(settled, 0m);
    }

    [Fact]
    public async Task A_refund_the_ledger_refused_is_a_failure_and_not_pending_and_a_retry_posts_it()
    {
        var invoice = await TrackedOwedInvoiceAsync();
        Assert.Equal(
            HttpStatusCode.Created,
            (await _company.Sales.PostJsonAsync(
                "/api/ledger/accounts",
                new { code = "999", name = "Closed till", type = "asset", parentCode = (string?)null })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await _company.Sales.PutJsonAsync("/api/ledger/roles/cash", new { accountCode = "999" })).StatusCode);
        Assert.Equal(
            HttpStatusCode.OK,
            (await _company.Sales.PutJsonAsync("/api/ledger/accounts/999", new { name = "Closed till", isActive = false })).StatusCode);

        var refund = await TrackedAsync(() => _company.RefundAsync(invoice, "100.00", "cash"));

        Assert.Empty(await LinesAsync("payments.refund", Id(refund)));
        var refused = (await ReportAsync(Today)).GetProperty("reconciliation");
        Assert.Equal(1, refused.GetProperty("unresolvedFailures").GetInt32());
        Assert.Equal(0, refused.GetProperty("pendingPostings").GetInt32());

        Assert.Equal(HttpStatusCode.OK, (await _company.Sales.PutJsonAsync("/api/ledger/roles/cash", new { accountCode = "100" })).StatusCode);
        var failure = Assert.Single((await _company.ReadAsync("/api/ledger/posting-failures")).EnumerateArray());
        var retried = await _company.Sales.PostJsonAsync($"/api/ledger/posting-failures/{Id(failure)}/retry", new { });
        Assert.True(retried.StatusCode == HttpStatusCode.OK, await retried.Content.ReadAsStringAsync(Ct));

        Assert.Equal(
            new Dictionary<string, decimal> { ["200"] = 100.00m, ["100"] = -100.00m },
            await LinesAsync("payments.refund", Id(refund)));
        AssertAgrees(await ReportAsync(Today), 0m);
    }

    [Fact]
    public async Task An_undone_payment_leaves_the_account_it_came_to_and_the_report_counts_it_until_the_undo()
    {
        var invoice = await TrackedAsync(() => _company.InvoiceAsync());
        await _company.Sales.TrackedAsync(async () => await _company.PaidAsync(invoice, "60.00", Today.AddDays(-5), "cash"));
        var payment = await TrackedAsync(() => _company.PayAsync(invoice, "40.00", "bank", Today.AddDays(-5)));
        var undo = await TrackedAsync(() => _company.UndoAsync(Id(payment), Today.AddDays(-1)));

        Assert.Equal(
            new Dictionary<string, decimal> { ["200"] = 40.00m, ["120"] = -40.00m },
            await LinesAsync("payments.payment_reversal", Id(undo)));

        // Two days ago the invoice was still settled; from the day of the undo it owes the 40.00 again.
        Assert.Empty((await ReportAsync(Today.AddDays(-2))).GetProperty("rows").EnumerateArray());
        AssertAgrees(await ReportAsync(Today.AddDays(-2)), 0m);
        Assert.Single((await ReportAsync(Today.AddDays(-1))).GetProperty("rows").EnumerateArray());
        AssertAgrees(await ReportAsync(Today.AddDays(-1)), 40.00m);
    }

    [Fact]
    public async Task An_undone_refund_puts_the_money_back_and_the_report_counts_it_until_the_undo()
    {
        var invoice = await TrackedOwedInvoiceAsync();
        var refund = await TrackedAsync(() => _company.RefundAsync(invoice, "100.00", "bank", Today.AddDays(-2)));
        var undo = await TrackedAsync(() => _company.UndoRefundAsync(Id(refund), Today.AddDays(-1)));

        Assert.Equal(
            new Dictionary<string, decimal> { ["120"] = 100.00m, ["200"] = -100.00m },
            await LinesAsync("payments.refund_reversal", Id(undo)));

        // The texts name the invoice and never an internal id, and the undo says what it takes back.
        var number = (await _company.ReadAsync($"/api/sales/invoices/{invoice.Id}")).GetProperty("number").GetString();
        Assert.Equal($"Money returned, invoice {number} (bank)", await TextAsync("payments.refund", Id(refund)));
        Assert.Equal($"Reversal: Money returned, invoice {number} (bank)", await TextAsync("payments.refund_reversal", Id(undo)));

        // Two days ago nothing was owed any more; from the day of the undo the buyer is owed the 100.00 again.
        AssertAgrees(await ReportAsync(Today.AddDays(-2)), 0m);
        await AssertOwedAsync(Today.AddDays(-1), 100.00m);
    }

    [Fact]
    public async Task Money_given_back_beyond_what_was_owed_is_a_debt_in_the_report_and_on_the_home_page()
    {
        var invoice = await _company.InvoiceAsync();
        var payment = await _company.PaidAsync(invoice, "100.00", Today.AddDays(-5));

        // The API refuses such a refund, so the row is written as the owner: should one ever exist, the two pages still agree.
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        Assert.Equal(1, await TestDatabase.ExecuteAsync(
            owner,
            $"""
             INSERT INTO payments.refunds (id, tenant_id, invoice_id, refund_date, method, amount, currency, warehouse_id, created_at, created_by)
             SELECT gen_random_uuid(), tenant_id, invoice_id, '{Text(Today.AddDays(-2))}', method, 30.00, currency, warehouse_id, now(), created_by FROM payments.payments WHERE id = '{payment}'
             """,
            Ct));

        Assert.Empty((await ReportAsync(Today.AddDays(-3))).GetProperty("rows").EnumerateArray());
        var row = Assert.Single((await ReportAsync(Today)).GetProperty("rows").EnumerateArray());
        Assert.Equal(30.00m, SalesHarness.Amount(row.GetProperty("total")));
    }

    [Fact]
    public async Task No_entry_of_a_payment_a_refund_or_an_undo_is_reversed_by_hand_and_an_invoices_entry_still_is()
    {
        var invoice = await TrackedAsync(() => _company.InvoiceAsync());
        var payment = await TrackedAsync(() => _company.PayAsync(invoice, "100.00", "bank", Today.AddDays(-5)));
        await _company.Sales.TrackedAsync(() => _company.CreditAsync(invoice, 4, Today.AddDays(-5)));
        var refund = await TrackedAsync(() => _company.RefundAsync(invoice, "10.00", "bank", Today));
        var other = await _company.InvoiceAsync();
        var wrong = await TrackedAsync(() => _company.PayAsync(other, "100.00", "bank", Today.AddDays(-5)));
        var undo = await TrackedAsync(() => _company.UndoAsync(Id(wrong), Today));
        var refundUndo = await TrackedAsync(() => _company.UndoRefundAsync(Id(refund), Today));

        foreach (var (source, id) in new[]
                 {
                     ("payments.payment", Id(payment)),
                     ("payments.refund", Id(refund)),
                     ("payments.payment", Id(wrong)),
                     ("payments.payment_reversal", Id(undo)),
                     ("payments.refund_reversal", Id(refundUndo)),
                 })
        {
            var entry = await EntryAsync(source, id);
            var before = await EntryCountAsync();
            await RefusedAsync(ReverseAsync(entry), HttpStatusCode.Conflict, "ledger.reverse_payment_instead");
            Assert.Equal(before, await EntryCountAsync());
        }

        var reversed = await ReverseAsync(await EntryAsync("sales.invoice", invoice.Id));
        Assert.True(reversed.StatusCode == HttpStatusCode.OK, await reversed.Content.ReadAsStringAsync(Ct));
    }

    private async Task<long> EntryCountAsync()
    {
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        return await TestDatabase.CountAsync(
            owner,
            $"SELECT count(*) FROM ledger.journal_entries WHERE tenant_id = '{_company.Sales.Tenant.Value}'",
            Ct);
    }

    private Task<HttpResponseMessage> ReverseAsync(Guid entry) =>
        _company.Sales.PostJsonAsync($"/api/ledger/entries/{entry}/reverse", new { date = Text(Today) });

    private Task<PostedInvoice> TrackedOwedInvoiceAsync() => TrackedAsync(() => _company.OwedInvoiceAsync());

    private async Task<PostedInvoice> TrackedAsync(Func<Task<PostedInvoice>> open)
    {
        PostedInvoice? invoice = null;
        await _company.Sales.TrackedAsync(async () => invoice = await open());
        return invoice!;
    }

    /// <summary>The created row, read once every message it caused has been handled.</summary>
    private async Task<JsonElement> TrackedAsync(Func<Task<HttpResponseMessage>> call)
    {
        JsonElement row = default;
        await _company.Sales.TrackedAsync(async () => row = await CreatedAsync(call()));
        return row;
    }

    private async Task<JsonElement> ReportAsync(DateOnly asOf)
    {
        var report = await _company.ReadAsync($"/api/reporting/receivables?asOf={Text(asOf)}");
        await HomeDebts.AssertAgreeAsync(_company.Sales.Client, Text(asOf), report);
        return report;
    }

    private async Task AssertOwedAsync(DateOnly asOf, decimal owed)
    {
        var report = await ReportAsync(asOf);
        Assert.Equal(-owed, SalesHarness.Amount(Assert.Single(report.GetProperty("rows").EnumerateArray()).GetProperty("creditBalance")));
        AssertAgrees(report, -owed);
    }

    private static void AssertAgrees(JsonElement report, decimal balance)
    {
        var reconciliation = report.GetProperty("reconciliation");
        Assert.Equal(balance, SalesHarness.Amount(reconciliation.GetProperty("subLedger")));
        Assert.Equal(balance, SalesHarness.Amount(reconciliation.GetProperty("ledger")));
        Assert.Equal(0m, SalesHarness.Amount(reconciliation.GetProperty("difference")));
        Assert.Equal(0, reconciliation.GetProperty("pendingPostings").GetInt32());
        Assert.Equal(0, reconciliation.GetProperty("unresolvedFailures").GetInt32());
    }

    /// <summary>The one entry a source posted; the ledger's own list answers for sales documents only.</summary>
    private async Task<Guid> EntryAsync(string sourceType, Guid source) => Guid.Parse(await EntryColumnAsync("id::text", sourceType, source));

    private Task<string> TextAsync(string sourceType, Guid source) => EntryColumnAsync("description", sourceType, source);

    private async Task<string> EntryColumnAsync(string column, string sourceType, Guid source)
    {
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        return Assert.Single(await TestDatabase.StringsAsync(
            owner,
            $"""
             SELECT {column} FROM ledger.journal_entries
              WHERE tenant_id = '{_company.Sales.Tenant.Value}' AND source_type = '{sourceType}' AND source_event_id = '{source}'
             """,
            Ct));
    }

    /// <summary>The lines of what a source posted, as account and debit less credit; empty when it posted nothing.</summary>
    private async Task<Dictionary<string, decimal>> LinesAsync(string sourceType, Guid source)
    {
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        var rows = await TestDatabase.StringsAsync(
            owner,
            $"""
             SELECT l.account_code || '=' || (l.debit - l.credit)::text
               FROM ledger.journal_lines l JOIN ledger.journal_entries e ON e.id = l.entry_id
              WHERE e.tenant_id = '{_company.Sales.Tenant.Value}' AND e.source_type = '{sourceType}' AND e.source_event_id = '{source}'
             """,
            Ct);
        return rows.Select(row => row.Split('=')).ToDictionary(row => row[0], row => decimal.Parse(row[1], CultureInfo.InvariantCulture));
    }

    private static Guid Id(JsonElement row) => row.GetProperty("id").GetGuid();
}
