using System.Net;
using ErpCore.IntegrationTests.Auth;
using ErpCore.Modules.Sales.Contracts;
using ErpCore.SharedKernel;
using Npgsql;
using static ErpCore.IntegrationTests.Payments.RefundCompany;

namespace ErpCore.IntegrationTests.Payments;

/// <summary>
/// Money back to the buyer: never more than the company owes and never more than was paid, never dated before the document it gives
/// back, once per key, and only by who may.
/// </summary>
public sealed class RefundTests(PostgresFixture postgres, RefundHost host) : IAsyncLifetime, IClassFixture<RefundHost>, IClassFixture<PostgresFixture>
{
    private RefundCompany _company = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        await host.EnsureStartedAsync(postgres);
        host.Reads.Change = null;
        _company = await OpenAsync(host, "refund");
    }

    public async ValueTask DisposeAsync()
    {
        host.Reads.Change = null;
        await _company.DisposeAsync();
    }

    [Fact]
    public async Task A_refund_gives_back_what_the_company_owes_and_not_a_cent_more()
    {
        var invoice = await _company.OwedInvoiceAsync();
        var owed = await _company.ReceivableAsync(invoice);
        Assert.Equal("-100.00", owed.GetProperty("outstanding").GetString());
        Assert.Equal("100.00", owed.GetProperty("refundable").GetString());
        Assert.Equal(Text(Today.AddDays(-5)), owed.GetProperty("latestDocumentDate").GetString());

        await RefusedAsync(_company.RefundAsync(invoice, "100.01", "bank", Today), HttpStatusCode.Conflict, "payments.exceeds_overpaid");
        await RefusedAsync(_company.RefundAsync(invoice, "10000000000000000.00", "bank", Today), HttpStatusCode.BadRequest, "payments.amount_invalid");
        await CreatedAsync(_company.RefundAsync(invoice, "100.00", "bank", Today));

        var settled = await _company.ReceivableAsync(invoice);
        Assert.Equal("0.00", settled.GetProperty("outstanding").GetString());
        Assert.Equal("0.00", settled.GetProperty("paid").GetString());
        Assert.Equal("0.00", settled.GetProperty("refundable").GetString());
        await RefusedAsync(_company.RefundAsync(invoice, "0.01", "bank", Today), HttpStatusCode.Conflict, "payments.exceeds_overpaid");
    }

    [Fact]
    public async Task An_invoice_that_owes_the_buyer_nothing_gives_nothing_back()
    {
        var invoice = await _company.InvoiceAsync();
        await CreatedAsync(_company.PayAsync(invoice, "100.00", "bank", Today.AddDays(-5)));

        Assert.Equal("0.00", (await _company.ReceivableAsync(invoice)).GetProperty("refundable").GetString());
        await RefusedAsync(_company.RefundAsync(invoice, "1.00", "bank", Today), HttpStatusCode.Conflict, "payments.exceeds_overpaid");
    }

    [Fact]
    public async Task A_credited_total_above_the_invoice_still_gives_back_only_what_was_paid()
    {
        var invoice = await _company.InvoiceAsync();
        await CreatedAsync(_company.PayAsync(invoice, "50.00", "bank", Today.AddDays(-5)));

        // Sales refuses to credit more than the invoice, so only a changed read can show what would happen if it once did not.
        host.Reads.Change = (info, _) => info with { Credited = new Money(250.00m, info.Gross.Currency) };

        await RefusedAsync(_company.RefundAsync(invoice, "50.01", "bank", Today), HttpStatusCode.Conflict, "payments.exceeds_overpaid");
        await CreatedAsync(_company.RefundAsync(invoice, "50.00", "bank", Today));
    }

    [Fact]
    public async Task A_refund_waits_for_the_receivable_lock()
    {
        var invoice = await _company.OwedInvoiceAsync();

        await using var owner = new NpgsqlConnection(postgres.MigrationsConnectionString);
        await owner.OpenAsync(Ct);
        await using var held = await owner.BeginTransactionAsync(Ct);
        await TestDatabase.ExecuteAsync(owner, $"SELECT pg_advisory_xact_lock(hashtext('{ReceivableLock.Key(invoice.Id)}'))", Ct);

        // A refund that did not take the key would answer in milliseconds; this one can only be waiting on it.
        var refund = _company.RefundAsync(invoice, "100.00", "bank", Today);
        await Assert.ThrowsAsync<TimeoutException>(() => refund.WaitAsync(TimeSpan.FromSeconds(2), Ct));

        await held.RollbackAsync(Ct);
        await CreatedAsync(refund);
    }

    [Fact]
    public async Task The_dates_come_from_the_read_under_the_lock_not_from_the_one_before_it()
    {
        var invoice = await _company.InvoiceAsync();
        await CreatedAsync(_company.PayAsync(invoice, "100.00", "bank", Today.AddDays(-5)));
        await _company.CreditAsync(invoice, 4, Today);

        // The first read of the request is the one before the lock: it has not seen the credit note yet.
        host.Reads.Change = (info, call) => call == 1
            ? info with { Credited = new Money(0m, info.Gross.Currency), LatestCreditNoteDate = null }
            : info;

        await RefusedAsync(_company.RefundAsync(invoice, "100.00", "bank", Today.AddDays(-1)), HttpStatusCode.Conflict, "payments.refund_date_early");
        await CreatedAsync(_company.RefundAsync(invoice, "100.00", "bank", Today));
    }

    [Fact]
    public async Task A_refund_needs_a_key_and_a_repeat_of_the_key_gives_the_money_back_once()
    {
        var invoice = await _company.OwedInvoiceAsync();

        await RefusedAsync(
            _company.Sales.PostJsonAsync("/api/payments/refunds", new { invoiceId = invoice.Id, amount = "40.00", method = "cash" }),
            HttpStatusCode.BadRequest,
            "payments.key_required");
        Assert.Equal(0, await _company.RefundCountAsync(invoice));

        // 40 of 100: a second row would still be inside the limit, so only the key can stop it.
        var first = await CreatedAsync(_company.RefundAsync(invoice, "40.00", "cash", key: "refund-once"));
        var second = await CreatedAsync(_company.RefundAsync(invoice, "40.00", "cash", key: "refund-once"));

        Assert.Equal(first.GetProperty("id").GetGuid(), second.GetProperty("id").GetGuid());
        Assert.Equal(1, await _company.RefundCountAsync(invoice));
        Assert.Equal("60.00", (await _company.ReceivableAsync(invoice)).GetProperty("paid").GetString());
    }

    [Fact]
    public async Task Cash_is_dated_by_the_server_and_a_request_that_dates_it_is_refused()
    {
        var invoice = await _company.OwedInvoiceAsync();

        foreach (var date in new[] { Today.AddDays(-1), Today, Today.AddDays(1) })
        {
            await RefusedAsync(_company.RefundAsync(invoice, "10.00", "cash", date), HttpStatusCode.BadRequest, "payments.refund_cash_date");
        }

        var refund = await CreatedAsync(_company.RefundAsync(invoice, "10.00", "cash"));
        Assert.Equal(Text(Today), refund.GetProperty("paymentDate").GetString());
    }

    [Theory]
    [InlineData("card")]
    [InlineData("bank")]
    public async Task A_card_or_bank_refund_is_not_dated_before_the_last_credit_note(string method)
    {
        var invoice = await _company.InvoiceAsync();
        await CreatedAsync(_company.PayAsync(invoice, "100.00", "bank", Today.AddDays(-5)));
        await _company.CreditAsync(invoice, 4, Today.AddDays(-2));

        await RefusedAsync(_company.RefundAsync(invoice, "10.00", method, Today.AddDays(-3)), HttpStatusCode.Conflict, "payments.refund_date_early");
        await CreatedAsync(_company.RefundAsync(invoice, "10.00", method, Today.AddDays(-2)));
    }

    [Theory]
    [InlineData("card")]
    [InlineData("bank")]
    public async Task A_card_or_bank_refund_is_not_dated_before_the_last_payment(string method)
    {
        var invoice = await _company.InvoiceAsync();
        await CreatedAsync(_company.PayAsync(invoice, "100.00", "bank", Today.AddDays(-2)));
        await _company.CreditAsync(invoice, 4, Today.AddDays(-5));

        await RefusedAsync(_company.RefundAsync(invoice, "10.00", method, Today.AddDays(-3)), HttpStatusCode.Conflict, "payments.refund_date_early");
        await CreatedAsync(_company.RefundAsync(invoice, "10.00", method, Today.AddDays(-2)));
    }

    [Theory]
    [InlineData("card")]
    [InlineData("bank")]
    public async Task A_card_or_bank_refund_carries_a_date_and_not_one_after_today(string method)
    {
        var invoice = await _company.OwedInvoiceAsync();

        await RefusedAsync(_company.RefundAsync(invoice, "10.00", method), HttpStatusCode.BadRequest, "payments.date_invalid");
        await RefusedAsync(_company.RefundAsync(invoice, "10.00", method, Today.AddDays(1)), HttpStatusCode.BadRequest, "payments.refund_date_future");
        await CreatedAsync(_company.RefundAsync(invoice, "10.00", method, Today));
    }

    [Fact]
    public async Task Cash_is_not_given_back_while_a_payment_is_dated_after_today()
    {
        var invoice = await _company.InvoiceAsync();

        // Payments refuses a date after the company's today, so the payment is made while the company is in Baku, where it is tomorrow.
        await _company.SetTimeZoneAsync("Asia/Baku");
        await CreatedAsync(_company.PayAsync(invoice, "100.00", "bank", Today.AddDays(1)));
        await _company.SetTimeZoneAsync("UTC");
        await _company.CreditAsync(invoice, 4, Today.AddDays(-5));

        await RefusedAsync(_company.RefundAsync(invoice, "10.00", "cash"), HttpStatusCode.Conflict, "payments.refund_later_document");
    }

    [Fact]
    public async Task Cash_is_not_given_back_while_a_credit_note_is_dated_after_today()
    {
        var invoice = await _company.InvoiceAsync();
        await CreatedAsync(_company.PayAsync(invoice, "100.00", "bank", Today.AddDays(-5)));

        // Sales refuses a note dated after the company's today, so the note is made while the company is in Baku, where it is tomorrow.
        await _company.SetTimeZoneAsync("Asia/Baku");
        await _company.CreditAsync(invoice, 4, Today.AddDays(1));
        await _company.SetTimeZoneAsync("UTC");

        await RefusedAsync(_company.RefundAsync(invoice, "10.00", "cash"), HttpStatusCode.Conflict, "payments.refund_later_document");
    }

    [Fact]
    public async Task Today_is_the_companys_day_and_not_the_day_in_utc()
    {
        var invoice = await _company.OwedInvoiceAsync();
        await _company.SetTimeZoneAsync("Asia/Baku");
        var tomorrowInUtc = Today.AddDays(1);

        var cash = await CreatedAsync(_company.RefundAsync(invoice, "10.00", "cash"));
        Assert.Equal(Text(tomorrowInUtc), cash.GetProperty("paymentDate").GetString());
        await CreatedAsync(_company.RefundAsync(invoice, "10.00", "bank", tomorrowInUtc));
        await RefusedAsync(
            _company.RefundAsync(invoice, "10.00", "bank", tomorrowInUtc.AddDays(1)),
            HttpStatusCode.BadRequest,
            "payments.refund_date_future");
    }

    [Fact]
    public async Task The_list_and_the_file_show_a_refund_as_money_out()
    {
        var other = await _company.InvoiceAsync();
        await CreatedAsync(_company.PayAsync(other, "30.00", "bank", Today));
        var invoice = await _company.OwedInvoiceAsync();
        var refund = await CreatedAsync(_company.RefundAsync(invoice, "100.00", "bank", Today));
        Assert.Equal("-100.00", refund.GetProperty("amount").GetString());
        var refundId = refund.GetProperty("id").GetGuid();

        // Of this invoice, newest first: the refund, then the payment it gives back.
        var rows = await _company.RowsAsync($"?invoiceId={invoice.Id}");
        Assert.Equal(["refund", "payment"], rows.Select(row => row.GetProperty("kind").GetString()));
        Assert.Equal(["-100.00", "100.00"], rows.Select(row => row.GetProperty("amount").GetString()));
        Assert.Equal(refundId, rows[0].GetProperty("id").GetGuid());
        Assert.Equal(Text(Today), rows[0].GetProperty("paymentDate").GetString());
        Assert.NotEqual(Guid.Empty, rows[0].GetProperty("createdBy").GetGuid());

        // The filters reach refunds too: neither another invoice's list nor earlier days show it.
        Assert.Equal(["payment"], (await _company.RowsAsync($"?invoiceId={other.Id}")).Select(row => row.GetProperty("kind").GetString()));
        Assert.DoesNotContain(refundId, (await _company.RowsAsync($"?to={Text(Today.AddDays(-1))}")).Select(row => row.GetProperty("id").GetGuid()));
        Assert.DoesNotContain(refundId, (await _company.RowsAsync($"?from={Text(Today.AddDays(1))}")).Select(row => row.GetProperty("id").GetGuid()));
        Assert.Contains(refundId, (await _company.RowsAsync($"?from={Text(Today)}&to={Text(Today)}")).Select(row => row.GetProperty("id").GetGuid()));

        var file = await _company.FileAsync($"invoiceId={invoice.Id}");
        Assert.StartsWith("Id,Kind,", file[0], StringComparison.Ordinal);
        Assert.Equal(3, file.Length);
        Assert.StartsWith($"{refundId},refund,", file[1], StringComparison.Ordinal);
        Assert.Contains(",-100.00,", file[1], StringComparison.Ordinal);
        Assert.Contains(",payment,", file[2], StringComparison.Ordinal);
        Assert.Contains(",100.00,", file[2], StringComparison.Ordinal);
        Assert.DoesNotContain(refundId.ToString(), string.Concat(await _company.FileAsync($"invoiceId={other.Id}")), StringComparison.Ordinal);
        Assert.DoesNotContain(refundId.ToString(), string.Concat(await _company.FileAsync($"to={Text(Today.AddDays(-1))}")), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Another_company_neither_sees_a_refund_nor_gives_this_ones_money_back()
    {
        var invoice = await _company.OwedInvoiceAsync();
        await CreatedAsync(_company.RefundAsync(invoice, "10.00", "bank", Today));

        await using var stranger = await OpenAsync(host, "refund-stranger");
        Assert.Empty(await stranger.RowsAsync());
        Assert.Empty(await stranger.RowsAsync($"?invoiceId={invoice.Id}"));
        await RefusedAsync(stranger.RefundAsync(invoice, "10.00", "bank", Today), HttpStatusCode.NotFound, "payments.invoice_not_found");

        // The list above is also filtered by the query; this is the table's own policy, asked without any filter.
        await using var app = await TestDatabase.OpenAppConnectionAsync(postgres.AppConnectionString, stranger.Sales.Tenant, Ct);
        Assert.Equal(0, await TestDatabase.CountAsync(app, "SELECT count(*) FROM payments.refunds", Ct));
    }

    [Fact]
    public async Task A_seller_takes_the_money_credits_the_return_and_gives_the_money_back()
    {
        var (browser, user) = await _company.MemberAsync("seller", "Sales");
        var invoice = await _company.InvoiceAsync();
        await CreatedAsync(BffHarness.PostJsonAsync(
            browser,
            "/api/payments/payments",
            new { invoiceId = invoice.Id, amount = "100.00", method = "cash", paymentDate = Text(Today) }));

        await RefusedAsync(
            BffHarness.PostJsonAsync(
                browser,
                $"/api/sales/invoices/{invoice.Id}/credit-notes",
                new { kind = "price", issueDate = Text(Today), lines = new[] { new { invoiceLineId = invoice.Line, newUnitPrice = "20.00" } } }),
            HttpStatusCode.Forbidden,
            "sales.credit_price_required");

        var note = await CreatedAsync(BffHarness.PostJsonAsync(
            browser,
            $"/api/sales/invoices/{invoice.Id}/credit-notes",
            new { issueDate = Text(Today), lines = new[] { new { invoiceLineId = invoice.Line, quantity = "1" } } }));
        var posted = await BffHarness.PostJsonAsync(browser, $"/api/sales/invoices/{note.GetProperty("id").GetGuid()}/post", new { });
        Assert.Equal(HttpStatusCode.OK, posted.StatusCode);

        var refund = await CreatedAsync(RefundAsync(browser, invoice, "25.00", "cash"));
        Assert.Equal(user, refund.GetProperty("createdBy").GetGuid());
    }

    [Fact]
    public async Task A_member_who_only_takes_money_may_not_give_it_back()
    {
        var invoice = await _company.OwedInvoiceAsync();
        var role = await CreateRoleAsync("payments.read", "payments.write");
        var (browser, _) = await _company.MemberAsync("cashier", role);
        Assert.Equal(HttpStatusCode.OK, (await browser.GetAsync($"/api/payments/receivables/{invoice.Id}", Ct)).StatusCode);

        Assert.Equal(HttpStatusCode.Forbidden, (await RefundAsync(browser, invoice, "10.00", "cash")).StatusCode);
        Assert.Equal(0, await _company.RefundCountAsync(invoice));
    }

    /// <summary>A role with exactly these permissions; no route creates one.</summary>
    private async Task<string> CreateRoleAsync(params string[] permissions)
    {
        var name = $"r-{Guid.NewGuid():N}";
        var tenant = _company.Sales.Tenant.Value;
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        await TestDatabase.ExecuteAsync(
            owner,
            $"INSERT INTO identity.tenant_roles (id, tenant_id, name) VALUES (gen_random_uuid(), '{tenant}', '{name}')",
            Ct);
        foreach (var permission in permissions)
        {
            await TestDatabase.ExecuteAsync(
                owner,
                $"INSERT INTO identity.tenant_role_permissions (role_id, permission, tenant_id) SELECT id, '{permission}', tenant_id FROM identity.tenant_roles WHERE name = '{name}'",
                Ct);
        }

        return name;
    }
}
