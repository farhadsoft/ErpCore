using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using ErpCore.Infrastructure.Tenancy;
using ErpCore.IntegrationTests.Auth;
using ErpCore.IntegrationTests.Payments;
using ErpCore.IntegrationTests.Sales;
using ErpCore.Modules.Identity.Contracts;
using ErpCore.Modules.Inventory.Contracts;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace ErpCore.IntegrationTests.Identity;

/// <summary>
/// Closing the books and writing a dated document at the same moment (ERPCO-617). Every writer locks the company row before it reads
/// the closing date, so one of the two waits for the other: the writer sees the new date, or the closing comes after the document.
/// A wait is read from <c>pg_blocking_pids</c>, never assumed after a delay. Each case has a company of its own; the table locks below
/// touch nobody else, because the class has a database of its own.
/// </summary>
public sealed class ClosingDateLockTests(PostgresFixture postgres, SharedHost shared)
    : IAsyncLifetime, IClassFixture<PostgresFixture>, IClassFixture<SharedHost>
{
    private const string PeriodClosed = "identity.period_closed";

    private const string Movements = "inventory.stock_movements";

    private const string Openings = "payments.money_openings";

    private const string SupplierDebts = "payments.supplier_opening_debts";

    private const string Debts = "payments.customer_opening_debts";

    private const string OldAdvances = "payments.customer_opening_advances";

    // A real 1×1 PNG: the file is checked before the company is locked.
    private const string OnePixelPng =
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhKmMIQAAAABJRU5ErkJggg==";

    /// <summary>What a refused document must leave as it was: rows, balances and numbers.</summary>
    private static readonly string[] Watched =
    [
        "sales.orders", "sales.invoices", "sales.invoice_lines",
        "payments.payments", "payments.refunds", "payments.money_out", "payments.order_advances", "payments.advance_applications",
        "payments.money_openings", "payments.money_starts", "payments.supplier_opening_debts", "payments.customer_opening_debts",
        "payments.customer_opening_advances",
        "ledger.journal_entries",
        "inventory.stock_documents", "inventory.stock_movements", "inventory.stock_balances", "inventory.stock_counts",
        "numbering.number_series",
    ];

    private static readonly string[] KeyedModules = ["sales", "payments", "inventory"];

    private BffHarness _host = null!;

    private SalesHarness _company = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>The date of every document that takes one.</summary>
    private string Dated => _company.TodayPlus(-5);

    public static TheoryData<string> Writers =>
    [
        "invoice", "credit note", "order to invoice", "invoice draft", "invoice edit", "credit note draft", "payment", "ledger reversal",
        "refund", "payment undo", "refund undo", "expense", "expense undo", "money transfer", "money transfer undo", "owner money", "owner money undo", "advance", "advance refund", "advance undo",
        "supplier payment", "supplier payment undo", "supplier debt", "supplier debt undo", "supplier debt file", "old debt file",
        "opening money", "opening money undo", "old debt", "old debt undo", "old advance", "old advance undo", "old advance use", "old advance take-back", "old advance refund", "old advance refund undo",
        "advance take-back",
        "receipt", "issue", "transfer", "opening", "opening file", "stock posting", "stock posting on the caller", "count", "opening cancel",
    ];

    /// <summary>The writers that lock a document row of their own after the company's.</summary>
    public static TheoryData<string> WritersWithADocumentRow =>
        ["invoice", "credit note", "order to invoice", "invoice edit", "count", "opening cancel"];

    public async ValueTask InitializeAsync()
    {
        _host = await shared.EnsureStartedAsync(postgres);
        _company = SalesHarness.OnHost(_host, "closing-lock", "AZ", "AZN", taxId: "1400057421");
        await _company.InitializeAsync();
    }

    public async ValueTask DisposeAsync() => await _company.DisposeAsync();

    [Theory]
    [MemberData(nameof(Writers))]
    public async Task A_document_started_during_a_closing_waits_for_it_and_is_refused(string name)
    {
        var writer = await ArrangeAsync(name);
        var before = await SnapshotAsync();
        var remembered = await RememberedAsync();
        await using var closing = await OwnerAsync();
        await using var uncommitted = await closing.BeginTransactionAsync(Ct);
        await LockCompanyAsync(closing);
        await TestDatabase.ExecuteAsync(
            closing,
            $"UPDATE identity.tenants SET closed_until = '{_company.TodayPlus(1)}' WHERE id = '{_company.Tenant.Value}'",
            Ct);

        var written = writer.Run();
        await BlockedByAsync(closing.ProcessID, written, name);
        await uncommitted.CommitAsync(Ct);

        Assert.Equal(writer.Refusal, await Bounded(written));
        Assert.Equal(before, await SnapshotAsync());

        // A key remembers a refusal as its answer (IdempotencyFilter); it must not hold the answer of a document that was not written.
        Assert.Equal(remembered, await RememberedAsync());
    }

    [Theory]
    [MemberData(nameof(Writers))]
    public async Task A_closing_started_during_a_document_waits_until_it_is_written(string name)
    {
        var writer = await ArrangeAsync(name);
        var before = await SnapshotAsync();
        await using var gate = await OwnerAsync();
        await using var held = await gate.BeginTransactionAsync(Ct);

        // Lets the writer read and lock rows, and stops it at its first write to the table, after it has locked the company row.
        await TestDatabase.ExecuteAsync(gate, $"LOCK TABLE {writer.Writes} IN SHARE MODE", Ct);
        var written = writer.Run();
        var writerPid = await BlockedByAsync(gate.ProcessID, written, name);

        var closed = _company.PutJsonAsync("/api/identity/company/closed-until", new { closedUntil = _company.TodayPlus(-1) });
        await BlockedByAsync(writerPid, closed, "the closing");
        await held.RollbackAsync(Ct);

        Assert.Null(await Bounded(written));
        Assert.Equal(HttpStatusCode.NoContent, (await Bounded(closed)).StatusCode);
        Assert.NotEqual(before, await SnapshotAsync());
    }

    [Theory]
    [MemberData(nameof(WritersWithADocumentRow))]
    public async Task A_document_that_waits_for_the_company_row_does_not_hold_its_own(string name)
    {
        var writer = await ArrangeAsync(name);
        var (table, id) = writer.Document ?? throw new InvalidOperationException($"'{name}' names no document row.");
        await using var closing = await OwnerAsync();
        await using var held = await closing.BeginTransactionAsync(Ct);
        await LockCompanyAsync(closing);

        var written = writer.Run();
        await BlockedByAsync(closing.ProcessID, written, name);

        // NOWAIT fails at once (55P03) when the waiting writer already holds the row.
        await using (var other = await OwnerAsync())
        {
            Assert.Equal(
                [id.ToString()],
                await TestDatabase.StringsAsync(other, $"SELECT id::text FROM {table} WHERE id = '{id}' FOR UPDATE NOWAIT", Ct));
        }

        await held.RollbackAsync(Ct);
        Assert.Null(await Bounded(written));
    }

    /// <summary>The commands that change the company row or its members, each with the answer of a success.</summary>
    public static TheoryData<string> Changes =>
        ["closing", "time zone", "session lifetime", "profile", "legal details", "display format", "logo", "invitation"];

    /// <summary>
    /// ERPCO-625: a row lock alone lets every later document share the row with the first one, and the change waits without limit.
    /// </summary>
    [Theory]
    [MemberData(nameof(Changes))]
    public async Task A_document_that_comes_after_a_waiting_change_waits_behind_it(string name)
    {
        var writer = await ArrangeAsync("receipt");
        await using var first = await OwnerAsync();
        await using var document = await first.BeginTransactionAsync(Ct);
        await using (var scope = _host.Factory.Services.CreateAsyncScope())
        {
            scope.ServiceProvider.GetRequiredService<TenantContext>().Current = _company.Tenant;
            _ = await scope.ServiceProvider.GetRequiredService<IClosingDateLock>().LockAsync(document, Ct);
        }

        var changed = ChangeAsync(name);
        var changePid = await BlockedByAsync(first.ProcessID, changed, name);
        var later = writer.Run();
        _ = await BlockedByAsync(changePid, later, "the later document");
        await document.RollbackAsync(Ct);

        var answer = await Bounded(changed);
        Assert.True(answer.IsSuccessStatusCode, $"{name}: {(int)answer.StatusCode} {await answer.Content.ReadAsStringAsync(Ct)}");
        Assert.Equal(name == "closing" ? PeriodClosed : null, await Bounded(later));
    }

    /// <summary>The audit row names the IBAN this change replaced, not the one the company had before the wait for the lock.</summary>
    [Fact]
    public async Task A_change_that_waited_for_another_one_records_the_value_it_replaced()
    {
        await using var other = await OwnerAsync();
        await using var uncommitted = await other.BeginTransactionAsync(Ct);
        await LockCompanyAsync(other);
        await TestDatabase.ExecuteAsync(
            other, $"UPDATE identity.tenants SET iban = 'PL61109010140000071219812874' WHERE id = '{_company.Tenant.Value}'", Ct);

        var changed = _company.PutJsonAsync("/api/identity/company/legal", new { iban = "AZ21NABZ00000000137010001944", issueEQaime = true });
        _ = await BlockedByAsync(other.ProcessID, changed, "the change of the legal details");
        await uncommitted.CommitAsync(Ct);

        Assert.Equal(HttpStatusCode.NoContent, (await Bounded(changed)).StatusCode);
        await using var owner = await OwnerAsync();
        var trail = Assert.Single(await TestDatabase.StringsAsync(
            owner,
            $"SELECT changes::text FROM audit.entries WHERE tenant_id = '{_company.Tenant.Value}' AND entity_type = 'identity.company' AND action = 'legal_updated'",
            Ct));
        using var changes = JsonDocument.Parse(trail);
        var iban = Assert.Single(changes.RootElement.EnumerateArray(), change => change.GetProperty("field").GetString() == "ibanLastFour");
        Assert.Equal(("2874", "1944"), (iban.GetProperty("old").GetString(), iban.GetProperty("new").GetString()));
    }

    /// <summary>
    /// The start date looks for earlier rows, and a writer looks for the start date: under a shared lock both would find nothing and
    /// a payment would stand before the day the company's figures begin.
    /// </summary>
    [Fact]
    public async Task A_start_date_set_during_a_payment_waits_for_it_and_finds_it()
    {
        var writer = await ArrangeAsync("payment");
        await using var gate = await OwnerAsync();
        await using var held = await gate.BeginTransactionAsync(Ct);
        await TestDatabase.ExecuteAsync(gate, $"LOCK TABLE {writer.Writes} IN SHARE MODE", Ct);
        var written = writer.Run();
        var writerPid = await BlockedByAsync(gate.ProcessID, written, "the payment");

        var set = _company.StartAsync(Day(Dated).AddDays(1));
        await BlockedByAsync(writerPid, set, "the start date");
        await held.RollbackAsync(Ct);

        Assert.Null(await Bounded(written));
        Assert.Equal("payments.start_has_earlier_rows", await RefusalAsync(await Bounded(set)));
    }

    /// <summary>The second one reads after the first has committed. No unique index stands behind this: only the lock does.</summary>
    [Fact]
    public async Task Two_opening_figures_at_once_leave_one()
    {
        var writer = await ArrangeAsync("opening money");
        await using var gate = await OwnerAsync();
        await using var held = await gate.BeginTransactionAsync(Ct);
        await TestDatabase.ExecuteAsync(gate, $"LOCK TABLE {writer.Writes} IN SHARE MODE", Ct);
        var first = writer.Run();
        var firstPid = await BlockedByAsync(gate.ProcessID, first, "the first figure");
        var second = writer.Run();
        await BlockedByAsync(firstPid, second, "the second figure");
        await held.RollbackAsync(Ct);

        Assert.Null(await Bounded(first));
        Assert.Equal("payments.opening_exists", await Bounded(second));
    }

    /// <summary>Without the exclusive lock the second one would fall on the unique index, which answers no refusal.</summary>
    [Fact]
    public async Task Two_undos_of_one_opening_figure_at_once_leave_one()
    {
        var writer = await ArrangeAsync("opening money undo");
        await using var gate = await OwnerAsync();
        await using var held = await gate.BeginTransactionAsync(Ct);
        await TestDatabase.ExecuteAsync(gate, $"LOCK TABLE {writer.Writes} IN SHARE MODE", Ct);
        var first = writer.Run();
        var firstPid = await BlockedByAsync(gate.ProcessID, first, "the first undo");
        var second = writer.Run();
        await BlockedByAsync(firstPid, second, "the second undo");
        await held.RollbackAsync(Ct);

        Assert.Null(await Bounded(first));
        Assert.Equal("payments.already_reversed", await Bounded(second));
    }

    /// <summary>
    /// One writer, ready to run. <paramref name="Run"/> answers the refusal's code, or null when the document was written;
    /// <paramref name="Writes"/> is a table it writes after its locks.
    /// </summary>
    private sealed record Writer(
        Func<Task<string?>> Run,
        string Writes,
        (string Table, Guid Id)? Document = null,
        string Refusal = PeriodClosed);

    private async Task<Writer> ArrangeAsync(string name)
    {
        var warehouse = await _company.CreateWarehouseAsync();
        var goods = await _company.CreateProductAsync("P-1", vatRate: "18");

        // The receipt also imports the chart; its entry is posted by the time this returns, so no handler writes during a test.
        await _company.TrackedAsync(() => _company.ReceiveAsync(warehouse, goods, 20m, 10m, _company.Today));
        switch (name)
        {
            case "receipt":
                return Sends(
                    "/api/inventory/receipts",
                    new { warehouseId = warehouse, documentDate = Dated, lines = new[] { new { productId = goods, quantity = "1", unitCost = "10" } } },
                    Movements);
            case "issue":
                return Sends(
                    "/api/inventory/issues",
                    new { warehouseId = warehouse, lines = new[] { new { productId = goods, quantity = "1" } } },
                    Movements);
            case "transfer":
                var target = await _company.CreateWarehouseAsync("SECOND");
                return Sends(
                    "/api/inventory/transfers",
                    new { warehouseId = warehouse, targetWarehouseId = target, lines = new[] { new { productId = goods, quantity = "1" } } },
                    Movements);
            case "opening":
                return Sends("/api/inventory/opening-stock", await OpeningAsync(warehouse), Movements);
            case "opening file":
                await _company.CreateProductAsync("P-2", vatRate: "18");
                return new Writer(SendOpeningFileAsync, Movements);
            case "opening cancel":
                var body = await OpeningAsync(warehouse);
                var opened = Guid.Empty;
                await _company.TrackedAsync(async () => opened = await IdAsync("/api/inventory/opening-stock", body, "documentId"));
                return Sends($"/api/inventory/opening-stock/{opened}/cancel", new { }, Movements, ("inventory.stock_documents", opened));
            case "count":
                var count = await IdAsync(
                    "/api/inventory/counts",
                    new { warehouseId = warehouse, lines = new[] { new { productId = goods, countedQuantity = "3" } } });
                return Sends($"/api/inventory/counts/{count}/post", new { }, Movements, ("inventory.stock_counts", count));
            case "expense":
                return Sends(
                    "/api/payments/expenses", new { date = Dated, category = "other", method = "cash", amount = "1.00" }, "payments.money_out");
            case "expense undo":
                var expense = await _company.SpentAsync(Dated);
                return Sends($"/api/payments/expenses/{expense}/reverse", new { date = Dated, reason = "Typed twice" }, "payments.money_out");
            case "money transfer":
                return Sends(
                    MoneyMoveCalls.Transfers, new { date = Dated, fromMethod = "cash", toMethod = "bank", amount = "1.00" }, "payments.money_out");
            case "money transfer undo":
                var moved = await _company.MovedAsync(Place.Till(), Place.Bank, date: Dated);
                return Sends($"{MoneyMoveCalls.Transfers}/{moved}/reverse", new { date = Dated, reason = "Typed twice" }, "payments.money_out");
            case "owner money":
                return Sends(
                    MoneyMoveCalls.OwnerMoney, new { date = Dated, direction = "in", method = "cash", amount = "1.00" }, "payments.money_out");
            case "owner money undo":
                var put = await _company.OwnerMovedAsync("in", date: Dated);
                return Sends($"{MoneyMoveCalls.OwnerMoney}/{put}/reverse", new { date = Dated, reason = "Typed twice" }, "payments.money_out");
            case "opening money":
                await _company.StartedAsync(Day(Dated));
                return Sends(TillCalls.Openings, new { method = "bank", amount = "1.00" }, Openings);
            case "opening money undo":
                await _company.StartedAsync(Day(Dated));
                var entered = await _company.OpenedAsync("1.00", "bank");
                return Sends($"{TillCalls.Openings}/{entered}/reverse", new { reason = "Typed wrong" }, Openings);
            case "supplier payment":
            case "supplier payment undo":
                var paid = await OwedSupplierAsync();
                await _company.OwedBeforeAsync(paid, "10.00");
                if (name == "supplier payment")
                {
                    return Sends(
                        SupplierPaymentCalls.SupplierPayments,
                        SupplierPaymentCalls.PaymentBody(paid, "1.00", "10.00", Dated),
                        "payments.money_out");
                }

                var payment = await _company.PaidSupplierAsync(paid, "1.00", "10.00", date: Dated);
                return Sends(
                    $"{SupplierPaymentCalls.SupplierPayments}/{payment}/reverse", new { date = Dated, reason = "Typed twice" }, "payments.money_out");
            case "supplier debt":
                return Sends(
                    SupplierPaymentCalls.OpeningDebts, SupplierPaymentCalls.OpeningDebtsBody((await OwedSupplierAsync(), "10.00")), SupplierDebts);
            case "supplier debt undo":
                var owed = await _company.OwedBeforeAsync(await OwedSupplierAsync(), "10.00");
                return Sends($"{SupplierPaymentCalls.OpeningDebts}/{owed}/reverse", new { reason = "Typed wrong" }, SupplierDebts);
            case "old debt":
                return Sends("/api/payments/opening-debts", await OldDebtAsync(), Debts);
            case "old debt file":
                await OldDebtAsync();
                return new Writer(
                    () => SendFileAsync(
                        "/api/payments/opening-debts/import/apply",
                        $"customer,number,documentDate,amount\nAcme Sp. z o.o.,N-1,{_company.TodayPlus(-30)},1.00\n"),
                    Debts);
            case "supplier debt file":
                await OwedSupplierAsync();
                return new Writer(
                    () => SendFileAsync($"{SupplierPaymentCalls.OpeningDebts}/import/apply", "supplier,amount\nAlfa MMC,1.00\n"), SupplierDebts);
            case "old debt undo":
                var owing = await OldDebtAsync();
                var debt = Guid.Empty;
                await _company.TrackedAsync(async () =>
                {
                    var response = await PostAsync("/api/payments/opening-debts", owing);
                    var text = await response.Content.ReadAsStringAsync(Ct);
                    Assert.True(response.IsSuccessStatusCode, text);
                    debt = BffHarness.Json(text).GetProperty("rows")[0].GetProperty("id").GetGuid();
                });
                return Sends($"/api/payments/opening-debts/{debt}/reverse", new { reason = "Typed wrong" }, Debts);
            case "old advance":
                return Sends("/api/payments/opening-advances", await OldDebtAsync(), OldAdvances);
            case "old advance undo":
                var prepaid = await OldDebtAsync();
                var advance = Guid.Empty;
                await _company.TrackedAsync(async () =>
                {
                    var response = await PostAsync("/api/payments/opening-advances", prepaid);
                    var text = await response.Content.ReadAsStringAsync(Ct);
                    Assert.True(response.IsSuccessStatusCode, text);
                    advance = BffHarness.Json(text).GetProperty("rows")[0].GetProperty("id").GetGuid();
                });
                return Sends($"/api/payments/opening-advances/{advance}/reverse", new { reason = "Typed wrong" }, OldAdvances);
            case "old advance use" or "old advance take-back":
                return await ArrangeOldAdvanceUseAsync(name, warehouse);
            case "old advance refund" or "old advance refund undo":
                return await ArrangeOldAdvanceRefundAsync(name);
            case "stock posting":
                return new Writer(() => PostStockAsync(warehouse, goods, onCaller: false), Movements);
            case "stock posting on the caller":
                return new Writer(() => PostStockAsync(warehouse, goods, onCaller: true), Movements);
            default:
                return await ArrangeSaleAsync(name, warehouse);
        }
    }

    /// <summary>A supplier of the company, which is not a VAT payer and started on <see cref="Dated"/>.</summary>
    private async Task<Guid> OwedSupplierAsync()
    {
        await _company.StopVatAsync("2026-01-01");
        await _company.StartedAsync(Day(Dated));
        return await _company.SupplierAsync();
    }

    /// <summary>The body that saves one old debt, once the company may have one.</summary>
    private async Task<object> OldDebtAsync()
    {
        await _company.StopVatAsync(_company.TodayPlus(-400));
        await _company.StartedAsync(Day(Dated));
        var customer = await _company.CreateCustomerAsync();
        return new { lines = new[] { new { customerId = customer, number = "N-1", documentDate = _company.TodayPlus(-30), amount = "1.00" } } };
    }

    /// <summary>Neither names a date, so the server's today is what a closing refuses.</summary>
    private async Task<Writer> ArrangeOldAdvanceUseAsync(string name, Guid warehouse)
    {
        await _company.StopVatAsync(_company.TodayPlus(-400));
        await _company.StartedAsync(Day(Dated));
        var customer = await _company.CreateCustomerAsync();
        var service = await _company.CreateProductAsync("S-1", kind: "service", vatRate: "18");
        var invoice = await _company.DraftAsync(customer, warehouse, service, 1m, 20.00m, _company.Today);
        var advance = Guid.Empty;
        await _company.TrackedAsync(async () =>
        {
            await _company.PostAndReadAsync(invoice);
            advance = (await RefundCompany.CreatedAsync(PostAsync(
                "/api/payments/opening-advances",
                new { lines = new[] { new { customerId = customer, number = "N-1", documentDate = _company.TodayPlus(-30), amount = "1.00" } } })))
                .GetProperty("rows")[0].GetProperty("id").GetGuid();
        });
        var use = new { invoiceId = invoice, amount = "1.00" };
        var path = $"/api/payments/opening-advances/{advance}/uses";
        if (name == "old advance use")
        {
            return Sends(path, use, "payments.advance_applications");
        }

        var used = Guid.Empty;
        await _company.TrackedAsync(async () => used = (await RefundCompany.CreatedAsync(PostAsync(path, use))).GetProperty("id").GetGuid());
        return Sends($"/api/payments/advance-applications/{used}/reverse", new { reason = "Typed twice" }, "payments.advance_applications");
    }

    /// <summary>Neither names a date here either.</summary>
    private async Task<Writer> ArrangeOldAdvanceRefundAsync(string name)
    {
        const string Rows = "payments.order_advances";
        var prepaid = await OldDebtAsync();
        var advance = Guid.Empty;
        await _company.TrackedAsync(async () =>
            advance = (await RefundCompany.CreatedAsync(PostAsync("/api/payments/opening-advances", prepaid))).GetProperty("rows")[0].GetProperty("id").GetGuid());
        var money = new { method = "bank", amount = "1.00", reason = "Customer left" };
        var path = $"/api/payments/opening-advances/{advance}/refunds";
        if (name == "old advance refund")
        {
            return Sends(path, money, Rows);
        }

        var givenBack = Guid.Empty;
        await _company.TrackedAsync(async () => givenBack = (await RefundCompany.CreatedAsync(PostAsync(path, money))).GetProperty("id").GetGuid());
        return Sends($"/api/payments/advances/{givenBack}/reverse", new { reason = "Typed twice" }, Rows);
    }

    private async Task<Writer> ArrangeSaleAsync(string name, Guid warehouse)
    {
        const string Invoices = "sales.invoices";

        // A service: an invoice of goods would also wait in its stock posting, and hide a missing lock of the invoice's own.
        var service = await _company.CreateProductAsync("S-1", kind: "service", vatRate: "18");
        var customer = await _company.CreateCustomerAsync();
        var draft = new
        {
            customerId = customer,
            issueDate = Dated,
            warehouseId = warehouse,
            lines = new[] { new { productId = service, quantity = "1", unitPrice = "20.00", discountPercent = "0" } },
        };
        if (name == "invoice draft")
        {
            return Sends("/api/sales/invoices", draft, Invoices);
        }

        if (name == "order to invoice")
        {
            var order = await IdAsync("/api/sales/orders", new { customerId = customer, orderDate = Dated, draft.lines });
            return Sends($"/api/sales/orders/{order}/invoice", new { issueDate = Dated, warehouseId = warehouse }, Invoices, ("sales.orders", order));
        }

        if (name.StartsWith("advance", StringComparison.Ordinal))
        {
            return await ArrangeAdvanceAsync(name, await IdAsync("/api/sales/orders", new { customerId = customer, orderDate = Dated, warehouseId = warehouse, draft.lines }));
        }

        var invoice = await IdAsync("/api/sales/invoices", draft);
        if (name == "invoice")
        {
            return Sends($"/api/sales/invoices/{invoice}/post", new { }, Invoices, (Invoices, invoice));
        }

        if (name == "invoice edit")
        {
            var version = (await ReadAsync($"/api/sales/invoices/{invoice}")).GetProperty("version").GetInt32();
            var lines = new[] { new { productId = service, quantity = "2", unitPrice = "20.00", discountPercent = "0" } };
            return new Writer(
                async () => await RefusalAsync(await _company.PutJsonAsync(
                    $"/api/sales/invoices/{invoice}", new { customerId = customer, issueDate = Dated, warehouseId = warehouse, version, lines })),
                Invoices,
                (Invoices, invoice));
        }

        JsonElement posted = default;
        await _company.TrackedAsync(async () => posted = await _company.PostAndReadAsync(invoice));

        // A price change: a service line cannot be returned.
        var note = new
        {
            issueDate = Dated,
            kind = "price",
            lines = new[] { new { invoiceLineId = posted.GetProperty("lines")[0].GetProperty("id").GetGuid(), newUnitPrice = "15" } },
        };
        switch (name)
        {
            case "payment":
                return Sends(
                    "/api/payments/payments",
                    new { invoiceId = invoice, amount = "1.00", method = "bank", paymentDate = Dated },
                    "payments.payments");
            case "payment undo":
                var paid = await PaidAsync(invoice, "1.00");
                return Sends($"/api/payments/payments/{paid}/reverse", new { date = Dated, reason = "Typed twice" }, "payments.payments");
            case "refund":
                return Sends("/api/payments/refunds", await OwedAsync(invoice, posted, note), "payments.refunds");
            case "refund undo":
                var owed = await OwedAsync(invoice, posted, note);
                var refund = Guid.Empty;
                await _company.TrackedAsync(async () => refund = await IdAsync("/api/payments/refunds", owed));
                return Sends($"/api/payments/refunds/{refund}/reverse", new { date = Dated, reason = "Typed twice" }, "payments.refunds");
            case "ledger reversal":
                var entries = await ReadAsync($"/api/ledger/entries?sourceType=sales.invoice&sourceId={invoice}");
                var entry = Assert.Single(entries.GetProperty("items").EnumerateArray()).GetProperty("id").GetGuid();
                return Sends($"/api/ledger/entries/{entry}/reverse", new { date = Dated }, "ledger.journal_entries");
            case "credit note draft":
                return Sends($"/api/sales/invoices/{invoice}/credit-notes", note, Invoices);
            case "credit note":
                var id = await IdAsync($"/api/sales/invoices/{invoice}/credit-notes", note);
                return Sends($"/api/sales/invoices/{id}/post", new { }, Invoices, (Invoices, id)) with
                {
                    Refusal = "sales.credit_note_period_closed",
                };
            default:
                throw new ArgumentOutOfRangeException(nameof(name), name, "No such writer.");
        }
    }

    /// <summary>Money on an order names no date, so the server's today is what a closing refuses.</summary>
    private async Task<Writer> ArrangeAdvanceAsync(string name, Guid order)
    {
        const string Advances = "payments.order_advances";
        await _company.StopVatAsync(_company.Today);
        var path = $"/api/payments/orders/{order}/advances";
        var money = new { method = "cash", amount = "1.00", reason = "Order cancelled" };
        if (name == "advance")
        {
            return Sends(path, money, Advances);
        }

        var taken = Guid.Empty;
        await _company.TrackedAsync(async () => taken = await _company.TakenAsync(order, "1.00"));
        if (name == "advance take-back")
        {
            var (_, application) = await _company.UsedAsync(order, "1");
            return Sends($"/api/payments/advance-applications/{application}/reverse", new { reason = "Typed twice" }, "payments.advance_applications");
        }

        return name == "advance undo"
            ? Sends($"/api/payments/advances/{taken}/reverse", new { reason = "Typed twice" }, Advances)
            : Sends($"{path}/refunds", money, Advances);
    }

    private async Task<Guid> PaidAsync(Guid invoice, string amount)
    {
        var payment = Guid.Empty;
        await _company.TrackedAsync(async () => payment = await IdAsync(
            "/api/payments/payments", new { invoiceId = invoice, amount, method = "bank", paymentDate = Dated }));
        return payment;
    }

    /// <summary>Pays the invoice in full and posts the price note, so money is owed back; the refund of 1.00 of it.</summary>
    private async Task<object> OwedAsync(Guid invoice, JsonElement posted, object note)
    {
        await PaidAsync(invoice, posted.GetProperty("gross").GetString()!);
        var credit = await IdAsync($"/api/sales/invoices/{invoice}/credit-notes", note);
        await _company.TrackedAsync(() => _company.PostAndReadAsync(credit));
        return new { invoiceId = invoice, amount = "1.00", method = "bank", refundDate = Dated };
    }

    private async Task<HttpResponseMessage> ChangeAsync(string name)
    {
        const string Company = "/api/identity/company";
        switch (name)
        {
            case "closing":
                return await _company.PutJsonAsync($"{Company}/closed-until", new { closedUntil = _company.TodayPlus(-1) });
            case "time zone":
                return await _company.PutJsonAsync($"{Company}/time-zone", new { timeZone = "UTC" });
            case "session lifetime":
                return await _company.PutJsonAsync($"{Company}/session-lifetime", new { hours = 5 });
            case "profile":
                return await _company.PutJsonAsync(Company, new { name = "Renamed" });
            case "legal details":
                return await _company.PutJsonAsync($"{Company}/legal", new { legalForm = "MMC", issueEQaime = true });
            case "display format":
                return await _company.PutJsonAsync($"{Company}/display-format", new { format = (object?)null });
            case "invitation":
                string[] roles = ["Accountant"];
                return await BffHarness.PostJsonAsync(
                    _company.Client, "/api/identity/members/invitations", new { email = $"{Guid.NewGuid():N}@example.com", roles });
            case "logo":
                using (var request = new HttpRequestMessage(HttpMethod.Put, $"{Company}/logo"))
                {
                    var png = new ByteArrayContent(Convert.FromBase64String(OnePixelPng));
                    png.Headers.ContentType = new("image/png");
                    request.Content = new MultipartFormDataContent { { png, "file", "logo.png" } };
                    request.Headers.Add("X-XSRF-TOKEN", await BffHarness.XsrfTokenAsync(_company.Client));
                    return await _company.Client.SendAsync(request, Ct);
                }

            default:
                throw new ArgumentOutOfRangeException(nameof(name), name, "No such change.");
        }
    }

    /// <summary>A product that has never moved, and the opening stock of it.</summary>
    private async Task<object> OpeningAsync(Guid warehouse)
    {
        var product = await _company.CreateProductAsync("P-2", vatRate: "18");
        return new { warehouseId = warehouse, asOf = Dated, lines = new[] { new { productId = product, quantity = "1", unitCost = "10.00" } } };
    }

    private Task<string?> SendOpeningFileAsync() =>
        SendFileAsync($"/api/inventory/opening-stock/import/apply?asOf={Dated}", "warehouse,code,quantity,unitCost\nMAIN,P-2,1,10.00\n");

    private async Task<string?> SendFileAsync(string path, string csv)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, path) { Content = new StringContent(csv, Encoding.UTF8, "text/csv") };
        request.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString("N"));
        request.Headers.Add("X-XSRF-TOKEN", await BffHarness.XsrfTokenAsync(_company.Client));
        return await RefusalAsync(await _company.Client.SendAsync(request, Ct));
    }

    private Writer Sends(string path, object body, string writes, (string Table, Guid Id)? document = null) =>
        new(
            async () => await RefusalAsync(await PostAsync(path, body)),
            writes,
            document);

    /// <summary>The posting another module asks for, in a transaction of its own or in the caller's, which the caller ends.</summary>
    private async Task<string?> PostStockAsync(Guid warehouse, Guid product, bool onCaller)
    {
        await using var scope = _host.Factory.Services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<TenantContext>();
        context.Current = _company.Tenant;
        context.UserId = Guid.CreateVersion7();
        var stock = scope.ServiceProvider.GetRequiredService<IStockService>();
        var posting = new StockPosting(
            StockMovementKinds.Receipt,
            warehouse,
            TargetWarehouseId: null,
            [new StockPostingLine(product, 1m, 10m)],
            SourceKey: null,
            Day(Dated));
        if (!onCaller)
        {
            return (await stock.PostAsync(posting, transaction: null, Ct)).Error?.Code;
        }

        await using var connection = await TestDatabase.OpenAppConnectionAsync(postgres.AppConnectionString, _company.Tenant, Ct, context.UserId);
        await using var transaction = await connection.BeginTransactionAsync(Ct);
        var posted = await stock.PostAsync(posting, transaction, Ct);
        await transaction.CommitAsync(Ct);
        return posted.Error?.Code;
    }

    private static DateOnly Day(string date) => DateOnly.ParseExact(date, "yyyy-MM-dd", CultureInfo.InvariantCulture);

    private Task<HttpResponseMessage> PostAsync(string path, object body) =>
        BffHarness.PostJsonAsync(_company.Client, path, body, new Dictionary<string, string> { ["Idempotency-Key"] = Guid.NewGuid().ToString() });

    private static async Task<string?> RefusalAsync(HttpResponseMessage response) =>
        response.IsSuccessStatusCode
            ? null
            : await SalesHarness.CodeOf(response) ?? $"{(int)response.StatusCode} {await response.Content.ReadAsStringAsync(Ct)}";

    private async Task<Guid> IdAsync(string path, object body, string property = "id")
    {
        var response = await PostAsync(path, body);
        var text = await response.Content.ReadAsStringAsync(Ct);
        Assert.True(response.IsSuccessStatusCode, $"{path}: {(int)response.StatusCode} {text}");
        return BffHarness.Json(text).GetProperty(property).GetGuid();
    }

    private Task<JsonElement> ReadAsync(string path) => _company.Client.GetFromJsonAsync<JsonElement>(path, Ct);

    private Task<int> LockCompanyAsync(NpgsqlConnection connection) =>
        TestDatabase.ExecuteAsync(connection, $"SELECT 1 FROM identity.tenants WHERE id = '{_company.Tenant.Value}' FOR UPDATE", Ct);

    private async Task<List<string>> SnapshotAsync()
    {
        await using var owner = await OwnerAsync();
        var parts = Watched.Select(table =>
            $"SELECT '{table} ' || count(*) || ' ' || coalesce(md5(string_agg(t::text, ',' ORDER BY t::text)), '') AS line FROM {table} t WHERE t.tenant_id = '{_company.Tenant.Value}'");
        return await TestDatabase.StringsAsync(owner, $"SELECT line FROM ({string.Join(" UNION ALL ", parts)}) s ORDER BY line", Ct);
    }

    /// <summary>How many keys hold the answer of a document that was written, or no answer yet, by module.</summary>
    private async Task<List<string>> RememberedAsync()
    {
        await using var owner = await OwnerAsync();
        var parts = KeyedModules.Select(module =>
            $"SELECT '{module} ' || count(*) AS line FROM {module}.idempotency_keys WHERE tenant_id = '{_company.Tenant.Value}' AND (status IS NULL OR status < 400)");
        return await TestDatabase.StringsAsync(owner, $"SELECT line FROM ({string.Join(" UNION ALL ", parts)}) s ORDER BY line", Ct);
    }

    /// <summary>The backend that waits for <paramref name="holderPid"/>; fails at once when <paramref name="work"/> ends without waiting.</summary>
    private async Task<int> BlockedByAsync(int holderPid, Task work, string what)
    {
        await using var observer = await OwnerAsync();
        var waiting = await Eventually.UntilAsync(
            async ct =>
            {
                var pids = await TestDatabase.StringsAsync(
                    observer,
                    $"SELECT pid::text FROM pg_stat_activity WHERE datname = current_database() AND {holderPid} = ANY(pg_blocking_pids(pid))",
                    ct);
                if (pids.Count == 0 && work.IsCompleted)
                {
                    await work;
                    Assert.Fail($"{what} finished without waiting for backend {holderPid}.");
                }

                return pids;
            },
            pids => pids.Count > 0,
            $"{what} waiting for backend {holderPid}",
            Ct);
        return int.Parse(Assert.Single(waiting), CultureInfo.InvariantCulture);
    }

    private static Task<T> Bounded<T>(Task<T> work) => work.WaitAsync(TestTimeouts.Default, Ct);

    private Task<NpgsqlConnection> OwnerAsync() => TestDatabase.OpenOwnerConnectionAsync(_host.OwnerConnectionString, Ct);
}
