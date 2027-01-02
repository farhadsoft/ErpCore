using System.Net;
using System.Text.Json;
using ErpCore.Modules.Payments.Contracts;
using ErpCore.Modules.Sales.Contracts;
using ErpCore.SharedKernel;
using Npgsql;
using static ErpCore.IntegrationTests.Payments.RefundCompany;

namespace ErpCore.IntegrationTests.Payments;

/// <summary>
/// A payment recorded by mistake is taken back by a second row: once, on a date the payment allows, with a reason, by who may, and never
/// while money given back to the buyer would lose its cover.
/// </summary>
public sealed class PaymentUndoTests(PostgresFixture postgres, RefundHost host) : IAsyncLifetime, IClassFixture<RefundHost>, IClassFixture<PostgresFixture>
{
    private RefundCompany _company = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        await host.EnsureStartedAsync(postgres);
        host.Reads.Change = null;
        _company = await OpenAsync(host, "undo");
    }

    public async ValueTask DisposeAsync()
    {
        host.Reads.Change = null;
        await _company.DisposeAsync();
    }

    [Fact]
    public async Task An_undo_is_a_second_row_that_mirrors_the_payment_and_the_invoice_owes_again()
    {
        var till = await _company.Sales.CreateWarehouseAsync("SECOND");
        var invoice = await _company.InvoiceAsync();
        var payment = await CreatedAsync(_company.PayAsync(invoice, "100.00", "card", Today.AddDays(-5), till));

        var undo = await CreatedAsync(_company.UndoAsync(Id(payment), Today.AddDays(-1)));

        Assert.Equal("-100.00", undo.GetProperty("amount").GetString());
        Assert.Equal(Id(payment), undo.GetProperty("reversesId").GetGuid());
        Assert.Equal("Typed twice", undo.GetProperty("reason").GetString());
        Assert.Equal("payment_undo", undo.GetProperty("kind").GetString());
        Assert.Equal(invoice.Id, undo.GetProperty("invoiceId").GetGuid());
        Assert.Equal("card", undo.GetProperty("method").GetString());
        Assert.Equal(payment.GetProperty("currency").GetString(), undo.GetProperty("currency").GetString());
        Assert.Equal(till, undo.GetProperty("warehouseId").GetGuid());
        Assert.Equal(Text(Today.AddDays(-1)), undo.GetProperty("paymentDate").GetString());

        var original = (await RowsAsync(invoice)).Single(row => Id(row) == Id(payment));
        Assert.Equal("100.00", original.GetProperty("amount").GetString());
        Assert.Equal(Text(Today.AddDays(-5)), original.GetProperty("paymentDate").GetString());
        Assert.Equal(JsonValueKind.Null, original.GetProperty("reason").ValueKind);

        var owed = await _company.ReceivableAsync(invoice);
        Assert.Equal("100.00", owed.GetProperty("outstanding").GetString());
        Assert.Equal("0.00", owed.GetProperty("paid").GetString());
        await _company.PaidAsync(invoice, "100.00", Today);
    }

    [Fact]
    public async Task An_undo_is_dated_from_the_payment_to_the_companys_today()
    {
        await _company.SetTimeZoneAsync("Asia/Baku");
        var companyToday = Today.AddDays(1);
        var payment = await _company.PaidAsync(await _company.InvoiceAsync(), "100.00", Today.AddDays(-5));

        await RefusedAsync(_company.UndoAsync(payment, Today.AddDays(-6)), HttpStatusCode.Conflict, "payments.reverse_date_early");
        await RefusedAsync(_company.UndoAsync(payment, companyToday.AddDays(1)), HttpStatusCode.BadRequest, "payments.reverse_date_future");
        await CreatedAsync(_company.UndoAsync(payment, companyToday));
    }

    [Fact]
    public async Task A_payment_dated_after_today_is_undone_on_its_own_date_and_no_other()
    {
        // Payments refuses a date after the company's today, so the payment is made while the company is in Baku, where it is tomorrow.
        var date = Today.AddDays(1);
        await _company.SetTimeZoneAsync("Asia/Baku");
        var payment = await _company.PaidAsync(await _company.InvoiceAsync(), "100.00", date);
        await _company.SetTimeZoneAsync("UTC");

        await RefusedAsync(_company.UndoAsync(payment, date.AddDays(-1)), HttpStatusCode.Conflict, "payments.reverse_date_early");
        await RefusedAsync(_company.UndoAsync(payment, date.AddDays(1)), HttpStatusCode.BadRequest, "payments.reverse_date_future");
        await CreatedAsync(_company.UndoAsync(payment, date));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("23.12.2026")]
    [InlineData("2026-02-30")]
    public async Task An_undo_without_a_readable_date_is_refused(string? date)
    {
        var payment = await _company.PaidAsync(await _company.InvoiceAsync(), "100.00", Today.AddDays(-5));

        await RefusedAsync(
            _company.Sales.PostJsonAsync($"/api/payments/payments/{payment}/reverse", new { date, reason = "Typed twice" }),
            HttpStatusCode.BadRequest,
            "payments.date_invalid");
    }

    [Fact]
    public async Task A_payment_is_undone_once()
    {
        var invoice = await _company.InvoiceAsync();
        var payment = await _company.PaidAsync(invoice, "100.00", Today.AddDays(-5));
        await CreatedAsync(_company.UndoAsync(payment, Today, key: "first"));

        await RefusedAsync(_company.UndoAsync(payment, Today, key: "second"), HttpStatusCode.Conflict, "payments.already_reversed");
        Assert.Equal(2, (await RowsAsync(invoice)).Count);
    }

    [Fact]
    public async Task An_undo_is_not_undone()
    {
        var invoice = await _company.InvoiceAsync();
        var undo = Id(await CreatedAsync(_company.UndoAsync(await _company.PaidAsync(invoice, "100.00", Today.AddDays(-5)), Today)));

        await RefusedAsync(_company.UndoAsync(undo, Today), HttpStatusCode.UnprocessableEntity, "payments.not_reversible");
        Assert.Equal(2, (await RowsAsync(invoice)).Count);
    }

    [Fact]
    public async Task An_undo_is_not_dated_before_the_last_undo_of_a_refund()
    {
        var other = await _company.OwedInvoiceAsync();
        await CreatedAsync(_company.UndoRefundAsync(Id(await CreatedAsync(_company.RefundAsync(other, "100.00", "bank", Today))), Today));

        var invoice = await _company.InvoiceAsync();
        var payment = await _company.PaidAsync(invoice, "60.00", Today.AddDays(-5));
        await _company.PaidAsync(invoice, "40.00", Today.AddDays(-5));
        await _company.CreditAsync(invoice, 4, Today.AddDays(-5));
        var first = Id(await CreatedAsync(_company.RefundAsync(invoice, "50.00", "bank", Today.AddDays(-4))));
        var second = Id(await CreatedAsync(_company.RefundAsync(invoice, "10.00", "bank", Today.AddDays(-4))));
        await CreatedAsync(_company.RefundAsync(invoice, "20.00", "bank", Today));
        await CreatedAsync(_company.UndoRefundAsync(first, Today.AddDays(-1)));
        await CreatedAsync(_company.UndoRefundAsync(second, Today.AddDays(-3)));

        // Reports of the days before the undo still count the first refund, so the payment has to count there too.
        await RefusedAsync(_company.UndoAsync(payment, Today.AddDays(-2)), HttpStatusCode.Conflict, "payments.reverse_date_early");

        // Neither another invoice's undo nor the refund that stands, both dated later, moves the date.
        await CreatedAsync(_company.UndoAsync(payment, Today.AddDays(-1)));
    }

    [Fact]
    public async Task An_undo_sees_a_refund_undone_while_it_waited_for_the_lock()
    {
        var invoice = await _company.OwedInvoiceAsync();
        var payment = Id((await RowsAsync(invoice)).Single());
        var refund = Id(await CreatedAsync(_company.RefundAsync(invoice, "100.00", "bank", Today.AddDays(-4))));

        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        await using var held = await owner.BeginTransactionAsync(Ct);
        await TestDatabase.ExecuteAsync(owner, $"SELECT pg_advisory_xact_lock(hashtext('{ReceivableLock.Key(invoice.Id)}'))", Ct);
        var undo = _company.UndoAsync(payment, Today.AddDays(-1));
        await Assert.ThrowsAsync<TimeoutException>(() => undo.WaitAsync(TimeSpan.FromSeconds(2), Ct));

        Assert.Equal(1, await TestDatabase.ExecuteAsync(
            owner,
            $"""
             INSERT INTO payments.refunds (id, tenant_id, invoice_id, refund_date, method, amount, currency, warehouse_id, created_at, created_by, reverses_refund_id, reason)
             SELECT gen_random_uuid(), tenant_id, invoice_id, '{Text(Today)}', method, -amount, currency, warehouse_id, now(), created_by, id, 'Typed twice' FROM payments.refunds WHERE id = '{refund}'
             """,
            Ct));
        await held.CommitAsync(Ct);

        await RefusedAsync(undo, HttpStatusCode.Conflict, "payments.reverse_date_early");
    }

    [Fact]
    public async Task An_undo_waits_for_the_receivable_lock()
    {
        var invoice = await _company.InvoiceAsync();
        var payment = await _company.PaidAsync(invoice, "100.00", Today.AddDays(-5));

        await using var owner = new NpgsqlConnection(postgres.MigrationsConnectionString);
        await owner.OpenAsync(Ct);
        await using var held = await owner.BeginTransactionAsync(Ct);
        await TestDatabase.ExecuteAsync(owner, $"SELECT pg_advisory_xact_lock(hashtext('{ReceivableLock.Key(invoice.Id)}'))", Ct);

        // An undo that did not take the key would answer in milliseconds; this one can only be waiting on it.
        var undo = _company.UndoAsync(payment, Today);
        await Assert.ThrowsAsync<TimeoutException>(() => undo.WaitAsync(TimeSpan.FromSeconds(2), Ct));

        await held.RollbackAsync(Ct);
        await CreatedAsync(undo);
    }

    [Fact]
    public async Task A_key_repeats_its_answer_and_a_corrected_undo_needs_a_new_one()
    {
        var invoice = await _company.InvoiceAsync();
        var payment = await _company.PaidAsync(invoice, "100.00", Today.AddDays(-5));
        await RefusedAsync(_company.UndoAsync(payment, Today.AddDays(1), key: "wrong"), HttpStatusCode.BadRequest, "payments.reverse_date_future");

        // The date is right now, but the key still answers with what it answered first.
        await RefusedAsync(_company.UndoAsync(payment, Today, key: "wrong"), HttpStatusCode.BadRequest, "payments.reverse_date_future");
        Assert.Single(await RowsAsync(invoice));

        var first = await CreatedAsync(_company.UndoAsync(payment, Today, key: "right"));
        var second = await CreatedAsync(_company.UndoAsync(payment, Today, key: "right"));
        Assert.Equal(Id(first), Id(second));
        Assert.Equal("Typed twice", second.GetProperty("reason").GetString());
        Assert.Equal(2, (await RowsAsync(invoice)).Count);
    }

    [Fact]
    public async Task A_seller_who_takes_money_may_not_undo_a_payment()
    {
        var invoice = await _company.InvoiceAsync();
        var payment = await _company.PaidAsync(invoice, "100.00", Today.AddDays(-5));
        var (seller, _) = await _company.MemberAsync("seller", "Sales");
        var (accountant, _) = await _company.MemberAsync("accountant", "Accountant");

        Assert.Equal(HttpStatusCode.Forbidden, (await UndoAsync(seller, payment, Today)).StatusCode);
        Assert.Single(await RowsAsync(invoice));
        await CreatedAsync(UndoAsync(accountant, payment, Today));
    }

    [Fact]
    public async Task Another_companys_payment_is_not_found()
    {
        var invoice = await _company.InvoiceAsync();
        var payment = await _company.PaidAsync(invoice, "100.00", Today.AddDays(-5));
        await using var stranger = await OpenAsync(host, "undo-stranger");

        await RefusedAsync(stranger.UndoAsync(payment, Today), HttpStatusCode.NotFound, "payments.payment_not_found");
        Assert.Empty(await stranger.RowsAsync());
        Assert.Single(await RowsAsync(invoice));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" \t\n ")]
    [InlineData("two\nlines")]
    [InlineData("a\ttab")]
    [InlineData("a\u0001control")]
    [InlineData("a\u007fdelete")]
    [InlineData("a\u0085next line")]
    public async Task A_reason_is_one_line_of_text(string? reason)
    {
        var invoice = await _company.InvoiceAsync();
        var payment = await _company.PaidAsync(invoice, "100.00", Today.AddDays(-5));

        await RefusedAsync(_company.UndoAsync(payment, Today, reason), HttpStatusCode.BadRequest, "payments.reason_invalid");
        Assert.Single(await RowsAsync(invoice));
    }

    [Fact]
    public async Task A_reason_has_at_most_500_characters_and_is_stored_trimmed()
    {
        var payment = await _company.PaidAsync(await _company.InvoiceAsync(), "100.00", Today.AddDays(-5));

        await RefusedAsync(_company.UndoAsync(payment, Today, new string('x', 501)), HttpStatusCode.BadRequest, "payments.reason_invalid");
        var undo = await CreatedAsync(_company.UndoAsync(payment, Today, $"  {new string('x', 500)}\n"));
        Assert.Equal(new string('x', 500), undo.GetProperty("reason").GetString());
    }

    [Fact]
    public void The_message_to_the_ledger_has_no_room_for_the_reason() =>
        Assert.Equal(
            ["Method"],
            typeof(PaymentReversed).GetProperties().Where(property => property.PropertyType == typeof(string)).Select(property => property.Name));

    [Fact]
    public async Task The_audit_trail_says_who_undid_what_and_not_why()
    {
        var payment = await _company.PaidAsync(await _company.InvoiceAsync(), "100.00", Today.AddDays(-5));
        var undo = Id(await CreatedAsync(_company.UndoAsync(payment, Today, "Aysel typed it twice")));

        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        var written = await TestDatabase.StringsAsync(
            owner,
            $"SELECT changes::text FROM audit.entries WHERE tenant_id = '{_company.Sales.Tenant.Value}' AND entity_type = 'Payment' AND entity_id = '{undo}'",
            Ct);
        Assert.Contains(payment.ToString(), Assert.Single(written), StringComparison.Ordinal);
        Assert.Equal(
            0,
            await TestDatabase.CountAsync(
                owner,
                $"SELECT count(*) FROM audit.entries e WHERE e.tenant_id = '{_company.Sales.Tenant.Value}' AND e::text LIKE '%Aysel%'",
                Ct));
    }

    [Fact]
    public async Task The_list_and_the_file_show_both_rows_the_link_and_the_reason()
    {
        var invoice = await _company.InvoiceAsync();
        var payment = await _company.PaidAsync(invoice, "100.00", Today.AddDays(-5));
        var undo = Id(await CreatedAsync(_company.UndoAsync(payment, Today, "=1+1")));

        var rows = await RowsAsync(invoice);
        Assert.Equal([undo, payment], rows.Select(Id));
        Assert.Equal(["-100.00", "100.00"], rows.Select(row => row.GetProperty("amount").GetString()));
        Assert.Equal(["payment_undo", "payment"], rows.Select(row => row.GetProperty("kind").GetString()));
        Assert.Equal(payment, rows[0].GetProperty("reversesId").GetGuid());
        Assert.Equal("=1+1", rows[0].GetProperty("reason").GetString());
        Assert.Equal(JsonValueKind.Null, rows[0].GetProperty("reversedById").ValueKind);
        Assert.Equal(undo, rows[1].GetProperty("reversedById").GetGuid());
        Assert.Equal(JsonValueKind.Null, rows[1].GetProperty("reversesId").ValueKind);

        // The undo is dated after the period, and the payment is marked all the same.
        var earlier = Assert.Single(await _company.RowsAsync($"?invoiceId={invoice.Id}&to={Text(Today.AddDays(-1))}"));
        Assert.Equal(payment, Id(earlier));
        Assert.Equal(undo, earlier.GetProperty("reversedById").GetGuid());

        var file = await _company.FileAsync($"invoiceId={invoice.Id}");
        Assert.EndsWith(",Reverses id,Reason,Order id,Order number,Opening debt id,Old document number,Customer,Opening advance id", file[0], StringComparison.Ordinal);
        Assert.Contains(",-100.00,", file[1], StringComparison.Ordinal);
        Assert.EndsWith($",{payment},'=1+1,,,,,,", file[1], StringComparison.Ordinal);
        Assert.StartsWith($"{undo},payment_undo,", file[1], StringComparison.Ordinal);
        Assert.StartsWith($"{payment},payment,", file[2], StringComparison.Ordinal);
        Assert.EndsWith(",,,,,,,,", file[2], StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_payment_whose_money_went_back_to_the_buyer_is_not_undone()
    {
        var invoice = await _company.InvoiceAsync();
        var payment = await _company.PaidAsync(invoice, "100.00", Today.AddDays(-5));
        await _company.CreditAsync(invoice, 4, Today.AddDays(-5));
        await CreatedAsync(_company.RefundAsync(invoice, "100.00", "bank", Today));

        await RefusedAsync(_company.UndoAsync(payment, Today), HttpStatusCode.Conflict, "payments.undo_refund_first");
        Assert.Equal(2, (await RowsAsync(invoice)).Count);
    }

    [Fact]
    public async Task A_payment_is_undone_when_the_others_still_cover_the_refund_and_not_when_they_do_not()
    {
        var invoice = await _company.InvoiceAsync();
        var sixty = await _company.PaidAsync(invoice, "60.00", Today.AddDays(-5));
        var forty = await _company.PaidAsync(invoice, "40.00", Today.AddDays(-5));
        await _company.CreditAsync(invoice, 4, Today.AddDays(-5));
        await CreatedAsync(_company.RefundAsync(invoice, "50.00", "bank", Today));

        // Without the 60.00 only 40.00 was ever paid, and 50.00 went back. Without the 40.00 it is 60.00.
        await RefusedAsync(_company.UndoAsync(sixty, Today), HttpStatusCode.Conflict, "payments.undo_refund_first");
        await CreatedAsync(_company.UndoAsync(forty, Today));
        Assert.Equal("10.00", (await _company.ReceivableAsync(invoice)).GetProperty("refundable").GetString());
    }

    [Fact]
    public async Task A_credited_total_above_the_invoice_does_not_stretch_the_cover_of_a_refund()
    {
        var invoice = await _company.InvoiceAsync();

        // Sales never answers this: an invoice of 200.00 that is 100.00 later, with 150.00 credited.
        host.Reads.Change = (info, _) => info with { Gross = new Money(200.00m, info.Gross.Currency) };
        await _company.PaidAsync(invoice, "100.00", Today.AddDays(-5));
        var fifty = await _company.PaidAsync(invoice, "50.00", Today.AddDays(-5));
        host.Reads.Change = (info, _) => info with { Credited = new Money(150.00m, info.Gross.Currency) };
        await CreatedAsync(_company.RefundAsync(invoice, "120.00", "bank", Today));

        // The other payment is 100.00. Counting the credit above it as money paid would call the 120.00 covered.
        await RefusedAsync(_company.UndoAsync(fifty, Today), HttpStatusCode.Conflict, "payments.undo_refund_first");
    }

    [Fact]
    public async Task A_payment_dated_after_today_no_longer_blocks_a_cash_refund_once_undone()
    {
        var invoice = await _company.InvoiceAsync();
        var tomorrow = Today.AddDays(1);
        await _company.PaidAsync(invoice, "60.00", Today.AddDays(-5));

        // Made while the company is in Baku, where it is tomorrow: Payments refuses a date after the company's today.
        await _company.SetTimeZoneAsync("Asia/Baku");
        var mistyped = await _company.PaidAsync(invoice, "40.00", tomorrow);
        await _company.SetTimeZoneAsync("UTC");
        await _company.CreditAsync(invoice, 4, Today.AddDays(-4));
        await RefusedAsync(_company.RefundAsync(invoice, "60.00", "cash"), HttpStatusCode.Conflict, "payments.refund_later_document");

        await CreatedAsync(_company.UndoAsync(mistyped, tomorrow));

        Assert.Equal(Text(Today.AddDays(-4)), (await _company.ReceivableAsync(invoice)).GetProperty("latestDocumentDate").GetString());
        await CreatedAsync(_company.RefundAsync(invoice, "60.00", "cash"));
    }

    private Task<List<JsonElement>> RowsAsync(PostedInvoice invoice) => _company.RowsAsync($"?invoiceId={invoice.Id}");

    private static Guid Id(JsonElement row) => row.GetProperty("id").GetGuid();
}
