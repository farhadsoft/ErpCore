using System.Net;
using System.Text.Json;
using ErpCore.IntegrationTests.Auth;
using ErpCore.Modules.Payments.Contracts;
using ErpCore.Modules.Sales.Contracts;
using Npgsql;
using static ErpCore.IntegrationTests.Payments.RefundCompany;

namespace ErpCore.IntegrationTests.Payments;

/// <summary>
/// A refund recorded by mistake is taken back by a second row: once, on a date the refund allows, with a reason and a key, by who may.
/// The buyer is owed the money again.
/// </summary>
public sealed class RefundUndoTests(PostgresFixture postgres, RefundHost host) : IAsyncLifetime, IClassFixture<RefundHost>, IClassFixture<PostgresFixture>
{
    private RefundCompany _company = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        await host.EnsureStartedAsync(postgres);
        _company = await OpenAsync(host, "unrefund");
    }

    public async ValueTask DisposeAsync() => await _company.DisposeAsync();

    [Fact]
    public async Task An_undo_is_a_second_row_that_mirrors_the_refund_and_the_buyer_is_owed_again()
    {
        var till = await _company.Sales.CreateWarehouseAsync("SECOND");
        var invoice = await _company.OwedInvoiceAsync();
        var refund = await CreatedAsync(_company.RefundAsync(invoice, "100.00", "card", Today.AddDays(-2), till));
        Assert.Equal("0.00", (await _company.ReceivableAsync(invoice)).GetProperty("refundable").GetString());

        var undo = await CreatedAsync(_company.UndoRefundAsync(Id(refund), Today.AddDays(-1)));

        Assert.Equal("100.00", undo.GetProperty("amount").GetString());
        Assert.Equal(Id(refund), undo.GetProperty("reversesId").GetGuid());
        Assert.Equal("Typed twice", undo.GetProperty("reason").GetString());
        Assert.Equal("refund_undo", undo.GetProperty("kind").GetString());
        Assert.Equal(invoice.Id, undo.GetProperty("invoiceId").GetGuid());
        Assert.Equal("card", undo.GetProperty("method").GetString());
        Assert.Equal(refund.GetProperty("currency").GetString(), undo.GetProperty("currency").GetString());
        Assert.Equal(till, undo.GetProperty("warehouseId").GetGuid());
        Assert.Equal(Text(Today.AddDays(-1)), undo.GetProperty("paymentDate").GetString());

        var original = (await RowsAsync(invoice)).Single(row => Id(row) == Id(refund));
        Assert.Equal("-100.00", original.GetProperty("amount").GetString());
        Assert.Equal(Text(Today.AddDays(-2)), original.GetProperty("paymentDate").GetString());
        Assert.Equal(JsonValueKind.Null, original.GetProperty("reason").ValueKind);

        var owed = await _company.ReceivableAsync(invoice);
        Assert.Equal("-100.00", owed.GetProperty("outstanding").GetString());
        Assert.Equal("100.00", owed.GetProperty("refundable").GetString());
        await CreatedAsync(_company.RefundAsync(invoice, "100.00", "cash"));
    }

    [Fact]
    public async Task A_payment_is_undone_once_the_refund_that_needed_it_is_undone()
    {
        var invoice = await _company.InvoiceAsync();
        var payment = await _company.PaidAsync(invoice, "100.00", Today.AddDays(-5));
        await _company.CreditAsync(invoice, 4, Today.AddDays(-5));
        var refund = Id(await CreatedAsync(_company.RefundAsync(invoice, "100.00", "cash")));
        await RefusedAsync(_company.UndoAsync(payment, Today), HttpStatusCode.Conflict, "payments.undo_refund_first");

        await CreatedAsync(_company.UndoRefundAsync(refund, Today));
        await CreatedAsync(_company.UndoAsync(payment, Today));

        var settled = await _company.ReceivableAsync(invoice);
        Assert.Equal("0.00", settled.GetProperty("outstanding").GetString());
        Assert.Equal("0.00", settled.GetProperty("refundable").GetString());
    }

    [Fact]
    public async Task An_undo_is_dated_from_the_refund_to_the_companys_today()
    {
        await _company.SetTimeZoneAsync("Asia/Baku");
        var companyToday = Today.AddDays(1);
        var refund = await RefundedAsync(await _company.OwedInvoiceAsync(), Today.AddDays(-2));

        await RefusedAsync(_company.UndoRefundAsync(refund, Today.AddDays(-3)), HttpStatusCode.Conflict, "payments.reverse_date_early");
        await RefusedAsync(_company.UndoRefundAsync(refund, companyToday.AddDays(1)), HttpStatusCode.BadRequest, "payments.reverse_date_future");
        await CreatedAsync(_company.UndoRefundAsync(refund, companyToday));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("2026-02-30")]
    public async Task An_undo_without_a_readable_date_is_refused(string? date)
    {
        var refund = await RefundedAsync(await _company.OwedInvoiceAsync(), Today);

        await RefusedAsync(PostAsync(refund, new { date, reason = "Typed twice" }, "unreadable"), HttpStatusCode.BadRequest, "payments.date_invalid");
    }

    [Fact]
    public async Task An_undo_needs_a_key_and_a_repeat_of_the_key_takes_the_refund_back_once()
    {
        var invoice = await _company.OwedInvoiceAsync();
        var refund = await RefundedAsync(invoice, Today);
        await RefusedAsync(PostAsync(refund, new { date = Text(Today), reason = "Typed twice" }, key: null), HttpStatusCode.BadRequest, "payments.key_required");
        Assert.Equal(1, await _company.RefundCountAsync(invoice));

        var first = await CreatedAsync(_company.UndoRefundAsync(refund, Today, key: "once"));
        var second = await CreatedAsync(_company.UndoRefundAsync(refund, Today, key: "once"));

        Assert.Equal(Id(first), Id(second));
        Assert.Equal(2, await _company.RefundCountAsync(invoice));
    }

    [Fact]
    public async Task The_next_refund_is_not_dated_before_the_last_undo_of_one()
    {
        var other = await _company.OwedInvoiceAsync();
        var elsewhere = Id(await CreatedAsync(_company.RefundAsync(other, "100.00", "bank", Today)));
        await CreatedAsync(_company.UndoRefundAsync(elsewhere, Today));

        var invoice = await _company.OwedInvoiceAsync();
        var first = Id(await CreatedAsync(_company.RefundAsync(invoice, "30.00", "bank", Today.AddDays(-4))));
        var second = Id(await CreatedAsync(_company.RefundAsync(invoice, "30.00", "bank", Today.AddDays(-4))));
        await CreatedAsync(_company.RefundAsync(invoice, "10.00", "bank", Today));

        // Neither another invoice's undo nor a refund that stands moves the date.
        Assert.Equal(Text(Today.AddDays(-5)), await LatestDateAsync(invoice));

        await CreatedAsync(_company.UndoRefundAsync(first, Today.AddDays(-1)));
        await CreatedAsync(_company.UndoRefundAsync(second, Today.AddDays(-3)));

        // Reports of the days before the undo still count the first refund.
        Assert.Equal(Text(Today.AddDays(-1)), await LatestDateAsync(invoice));
        await RefusedAsync(_company.RefundAsync(invoice, "90.00", "bank", Today.AddDays(-2)), HttpStatusCode.Conflict, "payments.refund_date_early");
        await CreatedAsync(_company.RefundAsync(invoice, "90.00", "bank", Today.AddDays(-1)));
    }

    [Fact]
    public async Task A_refund_is_undone_once_and_an_undo_is_not_undone()
    {
        var invoice = await _company.OwedInvoiceAsync();
        var refund = await RefundedAsync(invoice, Today);
        var undo = Id(await CreatedAsync(_company.UndoRefundAsync(refund, Today)));

        await RefusedAsync(_company.UndoRefundAsync(refund, Today), HttpStatusCode.Conflict, "payments.already_reversed");
        await RefusedAsync(_company.UndoRefundAsync(undo, Today), HttpStatusCode.UnprocessableEntity, "payments.not_reversible");
        Assert.Equal(2, await _company.RefundCountAsync(invoice));
    }

    [Fact]
    public async Task An_undo_waits_for_the_receivable_lock()
    {
        var invoice = await _company.OwedInvoiceAsync();
        var refund = await RefundedAsync(invoice, Today);

        await using var owner = new NpgsqlConnection(postgres.MigrationsConnectionString);
        await owner.OpenAsync(Ct);
        await using var held = await owner.BeginTransactionAsync(Ct);
        await TestDatabase.ExecuteAsync(owner, $"SELECT pg_advisory_xact_lock(hashtext('{ReceivableLock.Key(invoice.Id)}'))", Ct);

        // An undo that did not take the key would answer in milliseconds; this one can only be waiting on it.
        var undo = _company.UndoRefundAsync(refund, Today);
        await Assert.ThrowsAsync<TimeoutException>(() => undo.WaitAsync(TimeSpan.FromSeconds(2), Ct));

        await held.RollbackAsync(Ct);
        await CreatedAsync(undo);
    }

    [Fact]
    public async Task A_seller_who_gives_money_back_may_not_undo_a_refund()
    {
        var invoice = await _company.OwedInvoiceAsync();
        var refund = await RefundedAsync(invoice, Today);
        var (seller, _) = await _company.MemberAsync("seller", "Sales");
        var (accountant, _) = await _company.MemberAsync("accountant", "Accountant");

        Assert.Equal(HttpStatusCode.Forbidden, (await UndoRefundAsync(seller, refund, Today)).StatusCode);
        Assert.Equal(1, await _company.RefundCountAsync(invoice));
        await CreatedAsync(UndoRefundAsync(accountant, refund, Today));
    }

    [Fact]
    public async Task Another_companys_refund_and_a_payment_are_not_found()
    {
        var invoice = await _company.InvoiceAsync();
        var payment = await _company.PaidAsync(invoice, "100.00", Today.AddDays(-5));
        await _company.CreditAsync(invoice, 4, Today.AddDays(-5));
        var refund = await RefundedAsync(invoice, Today);
        await using var stranger = await OpenAsync(host, "unrefund-stranger");

        await RefusedAsync(stranger.UndoRefundAsync(refund, Today), HttpStatusCode.NotFound, "payments.refund_not_found");
        await RefusedAsync(_company.UndoRefundAsync(payment, Today), HttpStatusCode.NotFound, "payments.refund_not_found");
        Assert.Empty(await stranger.RowsAsync());
        Assert.Equal(1, await _company.RefundCountAsync(invoice));
    }

    [Theory]
    [InlineData(null)]
    [InlineData(" \t\n ")]
    [InlineData("two\nlines")]
    [InlineData("a\u0085next line")]
    public async Task A_reason_is_one_line_of_text(string? reason)
    {
        var invoice = await _company.OwedInvoiceAsync();
        var refund = await RefundedAsync(invoice, Today);

        await RefusedAsync(_company.UndoRefundAsync(refund, Today, reason), HttpStatusCode.BadRequest, "payments.reason_invalid");
        Assert.Equal(1, await _company.RefundCountAsync(invoice));
    }

    [Fact]
    public async Task A_reason_has_at_most_500_characters_and_is_stored_trimmed()
    {
        var refund = await RefundedAsync(await _company.OwedInvoiceAsync(), Today);

        await RefusedAsync(_company.UndoRefundAsync(refund, Today, new string('x', 501)), HttpStatusCode.BadRequest, "payments.reason_invalid");
        var undo = await CreatedAsync(_company.UndoRefundAsync(refund, Today, $"  {new string('x', 500)}\n"));
        Assert.Equal(new string('x', 500), undo.GetProperty("reason").GetString());
    }

    [Fact]
    public void The_message_to_the_ledger_has_no_room_for_the_reason() =>
        Assert.Equal(
            ["Method"],
            typeof(RefundReversed).GetProperties().Where(property => property.PropertyType == typeof(string)).Select(property => property.Name));

    [Fact]
    public async Task The_audit_trail_says_who_undid_what_and_not_why()
    {
        var refund = await RefundedAsync(await _company.OwedInvoiceAsync(), Today);
        var undo = Id(await CreatedAsync(_company.UndoRefundAsync(refund, Today, "Aysel typed it twice")));

        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        var written = await TestDatabase.StringsAsync(
            owner,
            $"SELECT changes::text FROM audit.entries WHERE tenant_id = '{_company.Sales.Tenant.Value}' AND entity_type = 'Refund' AND entity_id = '{undo}'",
            Ct);
        Assert.Contains(refund.ToString(), Assert.Single(written), StringComparison.Ordinal);
        Assert.Equal(
            0,
            await TestDatabase.CountAsync(
                owner,
                $"SELECT count(*) FROM audit.entries e WHERE e.tenant_id = '{_company.Sales.Tenant.Value}' AND e::text LIKE '%Aysel%'",
                Ct));
    }

    [Fact]
    public async Task The_list_and_the_file_show_the_refund_as_money_out_and_its_undo_as_money_in()
    {
        var invoice = await _company.OwedInvoiceAsync();
        var refund = await RefundedAsync(invoice, Today.AddDays(-1));
        var undo = Id(await CreatedAsync(_company.UndoRefundAsync(refund, Today, "=1+1")));

        var rows = await RowsAsync(invoice);
        Assert.Equal([undo, refund], rows.Take(2).Select(Id));
        Assert.Equal(["100.00", "-100.00", "100.00"], rows.Select(row => row.GetProperty("amount").GetString()));
        Assert.Equal(["refund_undo", "refund", "payment"], rows.Select(row => row.GetProperty("kind").GetString()));
        Assert.Equal(refund, rows[0].GetProperty("reversesId").GetGuid());
        Assert.Equal("=1+1", rows[0].GetProperty("reason").GetString());
        Assert.Equal(JsonValueKind.Null, rows[0].GetProperty("reversedById").ValueKind);
        Assert.Equal(undo, rows[1].GetProperty("reversedById").GetGuid());
        Assert.Equal(JsonValueKind.Null, rows[1].GetProperty("reversesId").ValueKind);
        Assert.Equal(JsonValueKind.Null, rows[2].GetProperty("reversedById").ValueKind);

        // The undo is dated after the period, and the refund is marked all the same.
        var earlier = await _company.RowsAsync($"?invoiceId={invoice.Id}&from={Text(Today.AddDays(-1))}&to={Text(Today.AddDays(-1))}");
        Assert.Equal(undo, Assert.Single(earlier).GetProperty("reversedById").GetGuid());

        var file = await _company.FileAsync($"invoiceId={invoice.Id}");
        Assert.Contains(",100.00,", file[1], StringComparison.Ordinal);
        Assert.EndsWith($",{refund},'=1+1,,,,,,", file[1], StringComparison.Ordinal);
        Assert.StartsWith($"{undo},refund_undo,", file[1], StringComparison.Ordinal);
        Assert.StartsWith($"{refund},refund,", file[2], StringComparison.Ordinal);
        Assert.Contains(",-100.00,", file[2], StringComparison.Ordinal);
        Assert.EndsWith(",,,,,,,,", file[2], StringComparison.Ordinal);
    }

    private Task<HttpResponseMessage> PostAsync(Guid refund, object body, string? key) =>
        BffHarness.PostJsonAsync(
            _company.Sales.Client,
            $"/api/payments/refunds/{refund}/reverse",
            body,
            key is null ? null : new Dictionary<string, string> { ["Idempotency-Key"] = key });

    /// <summary>The id of a bank refund of the whole 100.00 the buyer is owed.</summary>
    private async Task<Guid> RefundedAsync(PostedInvoice invoice, DateOnly date) =>
        Id(await CreatedAsync(_company.RefundAsync(invoice, "100.00", "bank", date)));

    private async Task<string?> LatestDateAsync(PostedInvoice invoice) =>
        (await _company.ReceivableAsync(invoice)).GetProperty("latestDocumentDate").GetString();

    private Task<List<JsonElement>> RowsAsync(PostedInvoice invoice) => _company.RowsAsync($"?invoiceId={invoice.Id}");

    private static Guid Id(JsonElement row) => row.GetProperty("id").GetGuid();
}
