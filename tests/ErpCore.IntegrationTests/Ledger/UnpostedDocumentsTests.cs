using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using ErpCore.IntegrationTests.Auth;
using ErpCore.IntegrationTests.Payments;
using ErpCore.IntegrationTests.Sales;
using ErpCore.Modules.Ledger.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace ErpCore.IntegrationTests.Ledger;

/// <summary>
/// A document without a journal entry is warned about 15 minutes after it was recorded (ERPCO-651): on <c>/health</c> as one number over
/// all companies, and to the company's own admin as a list. An entry is made to be missing by taking it out of the journal as the
/// owner with triggers off, which nothing in the app can do. Every Fact opens companies of its own; the class shares one host, whose
/// clock only goes forward.
/// </summary>
public sealed class UnpostedDocumentsTests(PostgresFixture postgres, SharedHost host)
    : IAsyncLifetime, IClassFixture<SharedHost>, IClassFixture<PostgresFixture>
{
    private const string Opening = "/api/inventory/opening-stock";

    private BffHarness _harness = null!;

    private SalesHarness _company = null!;

    private Guid _shop;

    private Guid _product;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _harness = await host.EnsureStartedAsync(postgres);
        _company = await OpenAsync("unposted");
        _shop = await _company.CreateWarehouseAsync();
        _product = await _company.CreateProductAsync("P-1", vatRate: "18");
    }

    public async ValueTask DisposeAsync() => await _company.DisposeAsync();

    [Fact]
    public async Task What_the_journal_would_have_is_what_is_warned_about_and_nothing_else()
    {
        // Everything a company can record today: the days chosen lie in the past, the clock time does not. An expense, a payment and a
        // refund are undone only once they are in the books: an undo the journal reads first is refused there and waits for a retry.
        var expense = default(JsonElement);
        await _company.TrackedAsync(async () =>
            expense = await (await _company.ExpenseAsync(_company.TodayPlus(-5))).Content.ReadFromJsonAsync<JsonElement>(Ct));
        await _company.MoveUndoneAsync(MoneyMoveCalls.Transfers, await _company.MovedAsync(Place.Till(), Place.Bank));
        await _company.MoveUndoneAsync(MoneyMoveCalls.OwnerMoney, await _company.OwnerMovedAsync("out"));
        var (customer, paid, refund) = (Guid.Empty, default(JsonElement), default(JsonElement));
        await _company.TrackedAsync(async () =>
        {
            await _company.ReceiveAsync(_shop, _product, 100m, 10.00m);
            await SentAsync("/api/inventory/issues", Lines(_product, "1"));
            await OpenByFileAsync("P-FILE");
            await SentAsync($"{Opening}/{await OpenByHandAsync("P-HAND")}/cancel", new { });

            customer = await _company.CreateCustomerAsync();
            var draft = await _company.DraftAsync(customer, _shop, _product, 4m, 25.00m, _company.TodayPlus(-10));
            var invoice = await _company.PostAndReadAsync(draft);
            var gross = invoice.GetProperty("gross").GetString();
            paid = await SentAsync("/api/payments/payments", new { invoiceId = draft, amount = gross, method = "bank", paymentDate = _company.TodayPlus(-9) });
            var note = await SentAsync(
                $"/api/sales/invoices/{draft}/credit-notes",
                new { issueDate = _company.TodayPlus(-8), lines = new[] { new { invoiceLineId = invoice.GetProperty("lines")[0].GetProperty("id").GetGuid(), quantity = "4" } } });
            await _company.PostAndReadAsync(note.GetProperty("id").GetGuid());
            refund = await SentAsync("/api/payments/refunds", new { invoiceId = draft, amount = gross, method = "bank", refundDate = _company.TodayPlus(-7) });
        });
        await _company.TrackedAsync(async () =>
        {
            await SentAsync($"/api/payments/refunds/{refund.GetProperty("id").GetGuid()}/reverse", new { date = _company.TodayPlus(-6), reason = "Typed twice" });
            await SentAsync($"/api/payments/payments/{paid.GetProperty("id").GetGuid()}/reverse", new { date = _company.TodayPlus(-6), reason = "Typed twice" });
            await SentAsync($"/api/payments/expenses/{expense.GetProperty("id").GetGuid()}/reverse", new { date = _company.TodayPlus(-4), reason = "Typed twice" });

            // These rightly have no entry: a transfer of goods or of cash between two shops, goods that cost nothing, and an invoice for a service given for nothing.
            var second = await _company.CreateWarehouseAsync("SECOND");
            var between = await SentAsync(MoneyMoveCalls.Transfers, MoneyMoveCalls.TransferBody(Place.Till(_shop), Place.Till(second), "1.00", _company.Today));
            await SentAsync($"{MoneyMoveCalls.Transfers}/{between.GetProperty("id").GetGuid()}/reverse", new { date = _company.Today, reason = "Typed twice" });
            await SentAsync("/api/inventory/transfers", new { warehouseId = _shop, targetWarehouseId = second, lines = new[] { new { productId = _product, quantity = "1" } } });
            var free = await _company.CreateProductAsync("P-FREE", vatRate: "18");
            await _company.ReceiveAsync(_shop, free, 5m, 0m);
            await SentAsync("/api/inventory/issues", Lines(free, "1"));
            var service = await _company.CreateProductAsync("S-FREE", kind: "service", vatRate: "18");
            await _company.PostAndReadAsync(await _company.DraftAsync(customer, _shop, service, 1m, 0m, _company.Today));
        });
        _harness.Clock.Advance(TimeSpan.FromMinutes(16));
        await AssertListedAsync([]);

        await using var owner = await OwnerAsync();
        var booked = await TestDatabase.StringsAsync(
            owner, $"SELECT source_type || ' ' || source_event_id FROM ledger.journal_entries WHERE tenant_id = '{_company.Tenant.Value}'", Ct);
        Assert.Equal(
            [
                "inventory.movement", "inventory.opening", "payments.expense", "payments.expense_reversal", "payments.owner_money",
                "payments.owner_money_reversal", "payments.payment",
                "payments.payment_reversal", "payments.refund", "payments.refund_reversal", "payments.transfer",
                "payments.transfer_reversal", "sales.credit_note", "sales.invoice",
            ],
            booked.Select(entry => entry.Split(' ')[0]).Distinct().Order(StringComparer.Ordinal));

        await LoseEntriesAsync(owner);
        await AssertListedAsync(booked);
    }

    [Fact]
    public async Task A_cancelled_receipt_that_never_reached_the_journal_is_warned_about_under_its_receipts_number()
    {
        var product = await _company.CreateProductAsync("P-CANCEL", vatRate: "18");
        var receipt = Guid.Empty;
        await _company.TrackedAsync(async () =>
        {
            receipt = (await SentAsync("/api/inventory/receipts", new { warehouseId = _shop, lines = new[] { new { productId = product, quantity = "5", unitCost = "10" } } })).GetProperty("documentId").GetGuid();
            await SentAsync($"/api/inventory/receipts/{receipt}/cancel", new { reason = "Mistake" });
        });
        _harness.Clock.Advance(TimeSpan.FromMinutes(16));
        await using var owner = await OwnerAsync();
        var number = Assert.Single(await TestDatabase.StringsAsync(owner, $"SELECT number FROM inventory.stock_documents WHERE id = '{receipt}'", Ct));
        var lost = await LoseEntriesAsync(owner, keep: "source_event_id IN (SELECT id FROM inventory.stock_movements WHERE quantity > 0)");
        Assert.Single(lost);

        var documents = (await ReadAsync(_company, "/api/ledger/unposted")).GetProperty("documents").EnumerateArray().ToList();

        Assert.Contains(documents, document => document.GetProperty("number").GetString() == number);
    }

    [Fact]
    public async Task Money_of_an_order_its_use_and_their_undos_are_warned_about()
    {
        await _company.StopVatAsync("2026-01-01");
        var order = await _company.AdvanceOrderAsync(await _company.CreateCustomerAsync(), _shop, _product, "4", "25.00");
        // An undo the journal reads before its original is refused there and waits for a retry, so it comes once the money is booked.
        var taken = Guid.Empty;
        await _company.TrackedAsync(async () =>
        {
            taken = await _company.TakenAsync(order, "60.00");
            await _company.TakenAsync(order, "5.00", "cash");
            await _company.GivenBackAsync(order, "5.00");
        });
        await _company.TrackedAsync(() => RefundCompany.CreatedAsync(_company.UndoAdvanceAsync(taken)));
        await _company.TrackedAsync(() => _company.ReceiveAsync(_shop, _product, 4m, 10.00m));
        await _company.TrackedAsync(() => _company.TakenAsync(order, "100.00"));
        var (_, application) = await _company.UsedAsync(order, "4");
        await _company.TrackedAsync(() => RefundCompany.CreatedAsync(_company.TakeBackAsync(application)));
        _harness.Clock.Advance(TimeSpan.FromMinutes(16));
        await AssertListedAsync([]);

        await using var owner = await OwnerAsync();
        var lost = await LoseEntriesAsync(owner, keep: "source_type NOT LIKE 'payments.%'");
        Assert.Equal(
            [
                "payments.advance", "payments.advance", "payments.advance", "payments.advance_application", "payments.advance_refund",
                "payments.advance_reversal", "payments.advance_unapply",
            ],
            lost.Select(entry => entry.Split(' ')[0]).Order(StringComparer.Ordinal));
        await AssertListedAsync(lost);
    }

    [Fact]
    public async Task Opening_money_and_its_undo_are_warned_about_but_not_a_figure_of_zero()
    {
        var today = DateOnly.Parse(_company.Today, System.Globalization.CultureInfo.InvariantCulture);
        await _company.StartedAsync(today);
        await _company.OpeningUndoneAsync(await _company.OpenedAsync("120.50", shop: _shop, date: today));
        await _company.OpeningUndoneAsync(await _company.OpenedAsync("0.00", shop: _shop, date: today));
        _harness.Clock.Advance(TimeSpan.FromMinutes(16));
        await AssertListedAsync([]);

        await using var owner = await OwnerAsync();
        var lost = await LoseEntriesAsync(owner);
        Assert.Equal(["payments.opening", "payments.opening_reversal"], lost.Select(entry => entry.Split(' ')[0]).Order(StringComparer.Ordinal));
        await AssertListedAsync(lost);
    }

    [Fact]
    public async Task What_a_supplier_was_owed_and_paid_is_warned_about_until_it_is_booked()
    {
        await _company.StopVatAsync("2026-01-01");
        await _company.StartedAsync(DateOnly.Parse(_company.Today, System.Globalization.CultureInfo.InvariantCulture));
        var supplier = await _company.SupplierAsync();
        var debt = await _company.OwedBeforeAsync(supplier, "100.00");
        await _company.MoveUndoneAsync(SupplierPaymentCalls.SupplierPayments, await _company.PaidSupplierAsync(supplier, "10.00", "100.00"));
        await _company.OwedUndoneAsync(debt);
        _harness.Clock.Advance(TimeSpan.FromMinutes(16));
        await AssertListedAsync([]);

        await using var owner = await OwnerAsync();
        var lost = await LoseEntriesAsync(owner, keep: "source_type NOT LIKE 'payments.%'");
        Assert.Equal(
            ["payments.opening_payable", "payments.opening_payable_reversal", "payments.supplier_payment", "payments.supplier_payment_reversal"],
            lost.Select(entry => entry.Split(' ')[0]).Order(StringComparer.Ordinal));
        await AssertListedAsync(lost);
    }

    [Fact]
    public async Task A_back_dated_opening_and_its_cancellation_are_warned_about_by_when_they_were_recorded()
    {
        await _company.TrackedAsync(async () =>
        {
            await OpenByHandAsync("P-KEPT");
            await OpenByFileAsync("P-FILE");
        });
        var cancelled = Guid.Empty;
        await _company.TrackedAsync(async () => cancelled = await OpenByHandAsync("P-GONE"));
        await using var owner = await OwnerAsync();
        var openings = await LoseEntriesAsync(owner, keep: $"source_event_id IN (SELECT id FROM inventory.stock_movements WHERE document_id = '{cancelled}')");
        Assert.Equal(2, openings.Count);

        _harness.Clock.Advance(TimeSpan.FromMinutes(14));
        await AssertListedAsync([]);
        await _company.TrackedAsync(() => SentAsync($"{Opening}/{cancelled}/cancel", new { }));
        var cancellation = await LoseEntriesAsync(
            owner, keep: $"source_event_id IN (SELECT id FROM inventory.stock_movements WHERE document_id = '{cancelled}')");
        Assert.Single(cancellation);
        await AssertListedAsync([]);

        _harness.Clock.Advance(TimeSpan.FromMinutes(2));
        await AssertListedAsync(openings);
        _harness.Clock.Advance(TimeSpan.FromMinutes(12));
        await AssertListedAsync(openings);
        _harness.Clock.Advance(TimeSpan.FromMinutes(2));
        await AssertListedAsync([.. openings, .. cancellation]);
    }

    [Fact]
    public async Task A_count_is_warned_about_only_from_the_oldest_one_in_the_journal_on()
    {
        await _company.TrackedAsync(() => _company.ReceiveAsync(_shop, _product, 10m, 2.50m));
        var free = await _company.CreateProductAsync("P-FREE", vatRate: "18");
        await _company.TrackedAsync(() => _company.ReceiveAsync(_shop, free, 5m, 0m));
        await using var owner = await OwnerAsync();
        const string OnlyCounts = "source_event_id NOT IN (SELECT id FROM inventory.stock_movements WHERE kind = 'count_adjustment')";

        await CountAsync(_product, "11");
        Assert.Single(await LoseEntriesAsync(owner, keep: OnlyCounts));
        _harness.Clock.Advance(TimeSpan.FromMinutes(16));
        await AssertListedAsync([]);

        // The journal has its first count now. The one before it stays silent, and so does one of goods that cost nothing.
        await CountAsync(_product, "12");
        await CountAsync(free, "6");
        _harness.Clock.Advance(TimeSpan.FromMinutes(16));
        await AssertListedAsync([]);

        var first = await TestDatabase.StringsAsync(
            owner,
            $"SELECT e.source_event_id::text FROM ledger.journal_entries e JOIN inventory.stock_movements m ON m.id = e.source_event_id WHERE e.tenant_id = '{_company.Tenant.Value}' AND m.kind = 'count_adjustment'",
            Ct);
        await CountAsync(_product, "13");
        var lost = await LoseEntriesAsync(owner, keep: $"{OnlyCounts} OR source_event_id = '{Assert.Single(first)}'");
        Assert.Single(lost);
        _harness.Clock.Advance(TimeSpan.FromMinutes(14));
        await AssertListedAsync([]);
        _harness.Clock.Advance(TimeSpan.FromMinutes(2));
        await AssertListedAsync(lost);
    }

    [Fact]
    public async Task Health_counts_every_company_and_a_company_sees_only_its_own()
    {
        await using var other = await OpenAsync("unposted-other");
        var otherShop = await other.CreateWarehouseAsync();
        var otherProduct = await other.CreateProductAsync("P-1", vatRate: "18");
        await _company.TrackedAsync(() => _company.ReceiveAsync(_shop, _product, 1m, 10.00m));
        await other.TrackedAsync(() => other.ReceiveAsync(otherShop, otherProduct, 1m, 10.00m));
        _harness.Clock.Advance(TimeSpan.FromMinutes(16));
        var check = _harness.Factory.Services.GetRequiredService<UnpostedCheck>();
        await check.RunAsync(Ct);
        var before = (await HealthAsync()).Count;

        // One lost here, one refused there: neither is in the journal, so the number has both.
        await using var owner = await OwnerAsync();
        await _company.TrackedAsync(() => _company.ReceiveAsync(_shop, _product, 1m, 10.00m));
        var lost = await LoseEntriesAsync(owner, keep: $"source_event_id IN (SELECT id FROM inventory.stock_movements WHERE occurred_at < '{_harness.Clock.UtcNow.AddMinutes(-1):O}')");
        Assert.Single(lost);
        await TestDatabase.ExecuteAsync(owner, $"DELETE FROM ledger.account_roles WHERE tenant_id = '{other.Tenant.Value}'", Ct);
        await other.TrackedAsync(() => other.ReceiveAsync(otherShop, otherProduct, 1m, 10.00m));
        Assert.Equal(1, (await ReadAsync(other, "/api/ledger/posting-failures")).GetArrayLength());

        _harness.Clock.Advance(TimeSpan.FromMinutes(14));
        await check.RunAsync(Ct);
        Assert.Equal(before, (await HealthAsync()).Count);
        _harness.Clock.Advance(TimeSpan.FromMinutes(2));
        await check.RunAsync(Ct);
        var health = await HealthAsync();
        Assert.Equal((before + 2, "Degraded"), (health.Count, health.Status));
        Assert.DoesNotContain(_company.Tenant.Value.ToString(), health.Body, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Acme", health.Body, StringComparison.OrdinalIgnoreCase);

        await AssertListedAsync(lost);
        Assert.Equal(0, (await ReadAsync(other, "/api/ledger/unposted")).GetProperty("total").GetInt32());

        // Hours later the check no longer reads what is booked, but still counts what is not.
        _harness.Clock.Advance(TimeSpan.FromHours(3));
        await check.RunAsync(Ct);
        await check.RunAsync(Ct);
        Assert.Equal(before + 2, (await HealthAsync()).Count);
    }

    private async Task<SalesHarness> OpenAsync(string prefix)
    {
        var company = SalesHarness.OnHost(_harness, prefix, "AZ", "AZN", taxId: "1400057421");
        await company.InitializeAsync();
        return company;
    }

    private object Lines(Guid product, string quantity) => new { warehouseId = _shop, lines = new[] { new { productId = product, quantity } } };

    private async Task<Guid> OpenByHandAsync(string code)
    {
        var product = await _company.CreateProductAsync(code, vatRate: "18");
        var opened = await SentAsync(
            Opening, new { warehouseId = _shop, asOf = _company.TodayPlus(-10), lines = new[] { new { productId = product, quantity = "5", unitCost = "10.00" } } });
        return opened.GetProperty("documentId").GetGuid();
    }

    private async Task OpenByFileAsync(string code)
    {
        await _company.CreateProductAsync(code, vatRate: "18");
        using var request = new HttpRequestMessage(HttpMethod.Post, $"{Opening}/import/apply?asOf={_company.TodayPlus(-10)}")
        {
            Content = new ByteArrayContent(Encoding.UTF8.GetBytes($"warehouse,code,quantity,unitCost\nMAIN,{code},5,10.00\n")),
        };
        request.Headers.Add("X-XSRF-TOKEN", await BffHarness.XsrfTokenAsync(_company.Client));
        request.Content.Headers.ContentType = MediaTypeHeaderValue.Parse("text/csv");
        await SuccessAsync(await _company.Client.SendAsync(request, Ct));
    }

    private async Task CountAsync(Guid product, string counted) =>
        await _company.TrackedAsync(async () =>
        {
            var count = await SentAsync("/api/inventory/counts", new { warehouseId = _shop, lines = new[] { new { productId = product, countedQuantity = counted } } });
            await SentAsync($"/api/inventory/counts/{count.GetProperty("id").GetGuid()}/post", new { });
        });

    private async Task<JsonElement> SentAsync(string path, object body) =>
        await SuccessAsync(await BffHarness.PostJsonAsync(
            _company.Client, path, body, new Dictionary<string, string> { ["Idempotency-Key"] = Guid.NewGuid().ToString("N") }));

    private static async Task<JsonElement> SuccessAsync(HttpResponseMessage response)
    {
        var body = await response.Content.ReadAsStringAsync(Ct);
        Assert.True(response.IsSuccessStatusCode, $"{response.RequestMessage?.RequestUri}: {(int)response.StatusCode} {body}");
        return JsonDocument.Parse(body).RootElement.Clone();
    }

    private static async Task<JsonElement> ReadAsync(SalesHarness company, string path) => await SuccessAsync(await company.Client.GetAsync(path, Ct));

    /// <summary>The admin's list has exactly these, each as its source type and id.</summary>
    private async Task AssertListedAsync(List<string> expected)
    {
        var list = await ReadAsync(_company, "/api/ledger/unposted");
        Assert.Equal(
            expected.Order(StringComparer.Ordinal),
            list.GetProperty("documents").EnumerateArray()
                .Select(document => $"{document.GetProperty("sourceType").GetString()} {document.GetProperty("sourceEventId").GetGuid()}")
                .Order(StringComparer.Ordinal));
        Assert.Equal(expected.Count, list.GetProperty("total").GetInt32());
    }

    private async Task<(string? Status, long Count, string Body)> HealthAsync()
    {
        using var response = await _harness.Client.GetAsync("/health", Ct);
        var body = await response.Content.ReadAsStringAsync(Ct);
        Assert.True(response.StatusCode == HttpStatusCode.OK, $"{(int)response.StatusCode} {body}");
        var check = JsonDocument.Parse(body).RootElement.GetProperty("checks").EnumerateArray()
            .Single(entry => entry.GetProperty("name").GetString() == "unposted_documents");
        return (check.GetProperty("status").GetString(), check.GetProperty("data").GetProperty("count").GetInt64(), body);
    }

    private Task<Npgsql.NpgsqlConnection> OwnerAsync() => TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);

    /// <summary>Takes the company's entries out of the journal, but for those to keep, and answers which they were.</summary>
    private Task<List<string>> LoseEntriesAsync(Npgsql.NpgsqlConnection owner, string keep = "false") =>
        TestDatabase.StringsAsync(
            owner,
            $"""
            SET session_replication_role = replica;
            DELETE FROM ledger.journal_entries WHERE tenant_id = '{_company.Tenant.Value}' AND NOT ({keep})
            RETURNING source_type || ' ' || source_event_id;
            """,
            Ct);
}
