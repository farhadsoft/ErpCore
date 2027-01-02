using ErpCore.Infrastructure.Tenancy;
using ErpCore.Infrastructure.Export;
using ErpCore.Modules.Catalog.Contracts;
using ErpCore.Modules.Identity.Contracts;
using ErpCore.Modules.Inventory.Contracts;
using ErpCore.Modules.Ledger.Contracts;
using ErpCore.Modules.Parties.Contracts;
using ErpCore.Modules.Payments.Contracts;
using ErpCore.Modules.Reporting.Application;
using ErpCore.Modules.Reporting.Infrastructure;
using ErpCore.Modules.Sales.Contracts;
using ErpCore.SharedKernel;

namespace ErpCore.Modules.Reporting.Tests;

/// <summary>
/// The report composition without a database: what a reconciliation says when a document's posting has not reached the ledger yet, what
/// it says when one did, and that a page never shrinks the totals.
/// </summary>
public sealed class ReportServiceTests
{
    private static readonly Guid Customer = Guid.Parse("0195f000-0000-7000-8000-0000000000c1");

    private static readonly Guid Invoice = Guid.Parse("0195f000-0000-7000-8000-0000000000a1");

    private static readonly DateOnly From = new(2026, 1, 1);

    private static readonly DateOnly To = new(2026, 1, 31);

    [Fact]
    public async Task A_document_the_ledger_has_not_posted_is_in_flight_not_a_difference()
    {
        var service = Service(posting: [], failures: []);

        var report = await service.SalesAsync(Query(), TestContext.Current.CancellationToken);

        Assert.True(report.IsSuccess);
        Assert.Equal(1, report.Value.Reconciliation.PendingPostings);
        Assert.Equal(0m, report.Value.Reconciliation.SubLedger);
        Assert.Equal(0m, report.Value.Reconciliation.Ledger);
        Assert.True(report.Value.Reconciliation.Matches);
        // The report's own total still counts the document: it is a sale, whatever the ledger has done yet.
        Assert.Equal(100m, report.Value.Totals.Net);
    }

    [Fact]
    public async Task A_posted_document_reconciles_and_its_turnover_is_compared_net()
    {
        var service = Service(posting: [Invoice], failures: [], ledgerCredit: 100m);

        var report = await service.SalesAsync(Query(), TestContext.Current.CancellationToken);

        Assert.True(report.IsSuccess);
        Assert.Equal(0, report.Value.Reconciliation.PendingPostings);
        Assert.Equal(100m, report.Value.Reconciliation.SubLedger);
        Assert.Equal(100m, report.Value.Reconciliation.Ledger);
        Assert.True(report.Value.Reconciliation.Matches);
    }

    [Fact]
    public async Task A_failed_posting_is_not_pending()
    {
        var service = Service(posting: [], failures: [Invoice]);

        var report = await service.SalesAsync(Query(), TestContext.Current.CancellationToken);

        Assert.True(report.IsSuccess);
        Assert.Equal(0, report.Value.Reconciliation.PendingPostings);
    }

    [Fact]
    public async Task A_zero_value_invoice_is_not_a_pending_receivable()
    {
        // A 0.00 invoice posts no journal line, so the ledger has no entry for it by design. Counting it as pending would
        // put "Posting in progress" on the receivables banner forever (removing the Gross != 0 exemption turns this red).
        var service = Service(posting: [], failures: [], lines: [Line(Invoice, Customer, 0m)]);

        var report = await service.ReceivablesAsync(
            new ReceivablesReportQuery(To, null, ReportingLimits.PageSize, null),
            TestContext.Current.CancellationToken);

        Assert.True(report.IsSuccess);
        Assert.Equal(0, report.Value.Reconciliation.PendingPostings);
        Assert.True(report.Value.Reconciliation.Matches);
    }

    /// <summary>
    /// The rows come in no order: a credit note may be read before its invoice. Each customer's debts stand by the days they are late, a
    /// settled one nowhere, and a note to an invoice dated after the report is no row but a difference with the ledger.
    /// </summary>
    [Fact]
    public async Task Rows_read_in_any_order_age_into_one_balance_per_invoice()
    {
        var other = Guid.Parse("0195f000-0000-7000-8000-0000000000c9");
        var (corrected, overpaid, settled, later) = (Id(1), Id(2), Id(3), Id(4));
        List<InvoiceDebtInfo> documents =
        [
            new(Id(11), corrected, Customer, null, "PLN", -40m),
            new(Id(12), later, Customer, null, "PLN", -7m),
            Owes(corrected, Customer, 0, 100m),
            Owes(overpaid, Customer, 5, 50m),
            Owes(settled, Customer, 5, 20m),
            Owes(Id(5), other, 1, 1m),
            Owes(Id(6), other, 30, 2m),
            Owes(Id(7), other, 31, 4m),
            Owes(Id(8), other, 60, 8m),
            Owes(Id(9), other, 61, 16m),
            Owes(Id(10), other, 90, 32m),
            Owes(Id(13), other, 91, 64m),
        ];
        var service = Service(
            posting: [.. documents.Select(document => document.DocumentId)],
            failures: [],
            documents: documents,
            payments:
            [
                new ReceivableMoney(Id(21), overpaid, null, 55m), new ReceivableMoney(Id(22), settled, null, 20m),
                new ReceivableMoney(Id(23), null, Id(31), 10m),
            ],
            debts: [new OpeningDebtInfo(Id(31), Id(31), Customer, To.AddDays(-200), "PLN", 300m)],
            ledger: new FakeLedger([.. documents.Select(document => document.DocumentId)], [], 0m)
            {
                Booked =
                [
                    (LedgerSourceTypes.Payment, Id(21)), (LedgerSourceTypes.Payment, Id(22)), (LedgerSourceTypes.Payment, Id(23)),
                    (LedgerSourceTypes.OpeningReceivable, Id(31)),
                ],
                Receivables = 465m,
            });

        var all = (await service.ReceivablesAsync(
            new ReceivablesReportQuery(To, null, ReportingLimits.PageSize, null), TestContext.Current.CancellationToken)).Value;
        var one = (await service.ReceivablesAsync(
            new ReceivablesReportQuery(To, other, ReportingLimits.PageSize, null), TestContext.Current.CancellationToken)).Value;

        var others = new ReceivablesRow(other, "Acme", 0m, 3m, 12m, 48m, 64m, 0m, 127m);
        Assert.Equal(new ReceivablesRow(Customer, "Acme", 60m, 0m, 0m, 0m, 290m, -5m, 345m), all.Rows.Single(row => row.CustomerId == Customer));
        Assert.Equal(others, all.Rows.Single(row => row.CustomerId == other));
        Assert.Equal((472m, 465m, 7m, 0), (
            all.Reconciliation.SubLedger, all.Reconciliation.Ledger, all.Reconciliation.Difference, all.Reconciliation.PendingPostings));
        Assert.Equal([others], one.Rows);
        Assert.Equal(all.Reconciliation, one.Reconciliation);

        static Guid Id(int number) => new($"0195f000-0000-7000-8000-{number:d12}");
        static InvoiceDebtInfo Owes(Guid invoice, Guid customer, int daysLate, decimal amount) =>
            new(invoice, invoice, customer, To.AddDays(-daysLate), "PLN", amount);
    }

    /// <summary>The company owes an old advance to the customer: it stands beside the debts, and the file adds a line for one who owes nothing.</summary>
    [Fact]
    public async Task Old_advances_stand_beside_the_debts_and_are_taken_off_none()
    {
        var other = Guid.Parse("0195f000-0000-7000-8000-0000000000c9");
        var service = Service(
            posting: [Invoice],
            failures: [],
            documents: [new(Invoice, Invoice, Customer, To, "PLN", 100m)],
            ledger: new FakeLedger([Invoice], [], 0m) { Receivables = 100m },
            advances: [new(Customer, 30m), new(other, 12.5m)]);

        var all = (await service.ReceivablesAsync(
            new ReceivablesReportQuery(To, null, ReportingLimits.PageSize, null), TestContext.Current.CancellationToken)).Value;
        var one = (await service.ReceivablesAsync(
            new ReceivablesReportQuery(To, other, ReportingLimits.PageSize, null), TestContext.Current.CancellationToken)).Value;

        Assert.Equal((100m, 100m, true), (all.Totals.Total, Assert.Single(all.Rows).Total, all.Reconciliation.Matches));
        Assert.Equal([new OldAdvancesRow(Customer, "Acme", 30m), new OldAdvancesRow(other, "Acme", 12.5m)], all.OldAdvances);
        Assert.Equal([new OldAdvancesRow(other, "Acme", 12.5m)], one.OldAdvances);

        var file = ReportTables.Receivables(all);
        Assert.Equal("Old advance", file.Columns[^1].Header);
        Assert.All(file.Rows, row => Assert.Equal(file.Columns.Count, row.Count));
        Assert.Equal([ExportCell.Money(30m), ExportCell.Money(12.5m)], file.Rows.Select(row => row[^1]));
        Assert.Equal([ExportCell.Money(100m), ExportCell.Money(0m)], file.Rows.Select(row => row[^2]));
        Assert.Equal(ExportCell.Money(42.5m), file.Totals![^1]);
    }

    /// <summary>The ledger marks a credit note by its own id: its booked invoice does not make it booked.</summary>
    [Fact]
    public async Task A_credit_note_the_ledger_has_not_booked_is_pending_though_its_invoice_is_booked()
    {
        var service = Service(
            posting: [Invoice],
            failures: [],
            documents:
            [
                new(Invoice, Invoice, Customer, To, "PLN", 100m),
                new(Guid.Parse("0195f000-0000-7000-8000-0000000000d1"), Invoice, Customer, null, "PLN", -40m),
            ],
            ledger: new FakeLedger([Invoice], [], 0m) { Receivables = 100m });

        var report = (await service.ReceivablesAsync(
            new ReceivablesReportQuery(To, null, ReportingLimits.PageSize, null), TestContext.Current.CancellationToken)).Value;

        Assert.Equal(60m, Assert.Single(report.Rows).Total);
        Assert.Equal((0m, 1), (report.Reconciliation.Difference, report.Reconciliation.PendingPostings));
    }

    [Theory]
    [InlineData("document")]
    [InlineData("old debt")]
    public async Task A_row_in_another_currency_refuses_the_receivables(string foreign)
    {
        var service = Service(
            posting: [],
            failures: [],
            documents: [new InvoiceDebtInfo(Invoice, Invoice, Customer, To, foreign == "document" ? "EUR" : "PLN", 1m)],
            debts: [new OpeningDebtInfo(Invoice, Invoice, Customer, To, foreign == "old debt" ? "EUR" : "PLN", 1m)]);

        var report = await service.ReceivablesAsync(
            new ReceivablesReportQuery(To, null, ReportingLimits.PageSize, null), TestContext.Current.CancellationToken);

        Assert.Equal(ReportService.MixedCurrency, report.Error);
    }

    /// <summary>The report reads once more before it says that it differs; a real difference is still said, and a match is read once.</summary>
    [Theory]
    [InlineData(100, 0, 0, 1)]
    [InlineData(100, 25, 0, 2)]
    [InlineData(93, 0, 7, 2)]
    public async Task A_difference_with_the_ledger_is_said_after_a_second_reading(int ledger, int meanwhile, int difference, int read)
    {
        var books = new FakeLedger([Invoice], [], 0m) { Receivables = ledger, BookedMeanwhile = meanwhile };
        var service = Service(
            posting: [Invoice],
            failures: [],
            documents: [new InvoiceDebtInfo(Invoice, Invoice, Customer, To, "PLN", 100m)],
            ledger: books);

        var report = await service.ReceivablesAsync(
            new ReceivablesReportQuery(To, null, ReportingLimits.PageSize, null), TestContext.Current.CancellationToken);

        var reconciliation = report.Value.Reconciliation;
        Assert.Equal(
            (difference == 0, (decimal)difference, 100m, read),
            (reconciliation.Matches, reconciliation.Difference, report.Value.Totals.Total, books.ReceivablesRead));
    }

    [Fact]
    public async Task A_zero_value_invoice_is_not_a_pending_sale()
    {
        var service = Service(posting: [], failures: [], lines: [Line(Invoice, Customer, 0m)]);

        var report = await service.SalesAsync(Query(), TestContext.Current.CancellationToken);

        Assert.True(report.IsSuccess);
        Assert.Equal(0, report.Value.Reconciliation.PendingPostings);
        Assert.True(report.Value.Reconciliation.Matches);
    }

    private static readonly (string Type, Guid Id) Paid = (LedgerSourceTypes.Payment, Guid.Parse("0195f000-0000-7000-8000-0000000000e1"));

    private static readonly (string Type, Guid Id) TakenBack = (LedgerSourceTypes.PaymentReversal, Guid.Parse("0195f000-0000-7000-8000-0000000000e2"));

    /// <summary>An invoice of 123.00 in the ledger, paid in full, and the payment taken back: a second row with a negative amount.</summary>
    private static async Task<ReconciliationView> ReversedPaymentAsync(
        IReadOnlyList<(string Type, Guid Id)> booked,
        IReadOnlyList<(string Type, Guid Id)> refused,
        decimal receivables)
    {
        var service = Service(
            posting: [],
            failures: [],
            payments: [new ReceivableMoney(Paid.Id, Invoice, null, 123m), new ReceivableMoney(TakenBack.Id, Invoice, null, -123m)],
            ledger: new FakeLedger([Invoice], [], 0m) { Booked = booked, Refused = refused, Receivables = receivables });

        var report = await service.ReceivablesAsync(
            new ReceivablesReportQuery(To, null, ReportingLimits.PageSize, null),
            TestContext.Current.CancellationToken);

        Assert.True(report.IsSuccess);
        return report.Value.Reconciliation;
    }

    [Fact]
    public async Task A_booked_payment_reversal_puts_the_receivable_back_on_both_sides()
    {
        var reconciliation = await ReversedPaymentAsync(booked: [Paid, TakenBack], refused: [], receivables: 123m);

        Assert.Equal(
            (123m, 0m, 0, 0),
            (reconciliation.SubLedger, reconciliation.Difference, reconciliation.PendingPostings, reconciliation.UnresolvedFailures));
    }

    [Fact]
    public async Task A_payment_reversal_the_ledger_has_not_booked_yet_is_pending_not_a_difference()
    {
        var reconciliation = await ReversedPaymentAsync(booked: [Paid], refused: [], receivables: 0m);

        Assert.Equal(
            (0m, 0m, 1, 0),
            (reconciliation.SubLedger, reconciliation.Difference, reconciliation.PendingPostings, reconciliation.UnresolvedFailures));
    }

    [Fact]
    public async Task A_payment_reversal_the_ledger_refused_is_a_failure_not_pending()
    {
        var reconciliation = await ReversedPaymentAsync(booked: [Paid], refused: [TakenBack], receivables: 0m);

        Assert.Equal(
            (0m, 0m, 0, 1),
            (reconciliation.SubLedger, reconciliation.Difference, reconciliation.PendingPostings, reconciliation.UnresolvedFailures));
    }

    [Fact]
    public async Task A_payment_and_its_reversal_both_refused_are_two_failures_and_no_difference()
    {
        var reconciliation = await ReversedPaymentAsync(booked: [], refused: [Paid, TakenBack], receivables: 123m);

        Assert.Equal(
            (123m, 0m, 0, 2),
            (reconciliation.SubLedger, reconciliation.Difference, reconciliation.PendingPostings, reconciliation.UnresolvedFailures));
    }

    private static readonly (string Type, Guid Id) GivenBack = (LedgerSourceTypes.Refund, Guid.Parse("0195f000-0000-7000-8000-0000000000e3"));

    private static readonly (string Type, Guid Id) RefundUndone = (LedgerSourceTypes.RefundReversal, Guid.Parse("0195f000-0000-7000-8000-0000000000e4"));

    /// <summary>An invoice of 123.00 in the ledger, 123.00 given back, and the refund undone: a second row with a negative amount.</summary>
    private static async Task<ReconciliationView> ReversedRefundAsync(
        IReadOnlyList<(string Type, Guid Id)> booked,
        IReadOnlyList<(string Type, Guid Id)> refused,
        decimal receivables)
    {
        var service = Service(
            posting: [],
            failures: [],
            refunds: [new ReceivableMoney(GivenBack.Id, Invoice, null, -123m), new ReceivableMoney(RefundUndone.Id, Invoice, null, 123m)],
            ledger: new FakeLedger([Invoice], [], 0m) { Booked = booked, Refused = refused, Receivables = receivables });

        var report = await service.ReceivablesAsync(
            new ReceivablesReportQuery(To, null, ReportingLimits.PageSize, null),
            TestContext.Current.CancellationToken);

        Assert.True(report.IsSuccess);
        return report.Value.Reconciliation;
    }

    [Fact]
    public async Task A_booked_refund_reversal_takes_the_refund_off_both_sides()
    {
        var reconciliation = await ReversedRefundAsync(booked: [GivenBack, RefundUndone], refused: [], receivables: 123m);

        Assert.Equal(
            (123m, 0m, 0, 0),
            (reconciliation.SubLedger, reconciliation.Difference, reconciliation.PendingPostings, reconciliation.UnresolvedFailures));
    }

    [Fact]
    public async Task A_refund_reversal_the_ledger_has_not_booked_yet_is_pending_not_a_difference()
    {
        var reconciliation = await ReversedRefundAsync(booked: [GivenBack], refused: [], receivables: 246m);

        Assert.Equal(
            (246m, 0m, 1, 0),
            (reconciliation.SubLedger, reconciliation.Difference, reconciliation.PendingPostings, reconciliation.UnresolvedFailures));
    }

    [Fact]
    public async Task A_refund_reversal_the_ledger_refused_is_a_failure_not_pending()
    {
        var reconciliation = await ReversedRefundAsync(booked: [GivenBack], refused: [RefundUndone], receivables: 246m);

        Assert.Equal(
            (246m, 0m, 0, 1),
            (reconciliation.SubLedger, reconciliation.Difference, reconciliation.PendingPostings, reconciliation.UnresolvedFailures));
    }

    [Fact]
    public async Task A_refund_and_its_reversal_both_refused_are_two_failures_and_no_difference()
    {
        var reconciliation = await ReversedRefundAsync(booked: [], refused: [GivenBack, RefundUndone], receivables: 123m);

        Assert.Equal(
            (123m, 0m, 0, 2),
            (reconciliation.SubLedger, reconciliation.Difference, reconciliation.PendingPostings, reconciliation.UnresolvedFailures));
    }

    private static readonly (string Type, Guid Id) Used = (LedgerSourceTypes.AdvanceApplication, Guid.Parse("0195f000-0000-7000-8000-0000000000e5"));

    private static readonly (string Type, Guid Id) UseUndone = (LedgerSourceTypes.AdvanceUnapply, Guid.Parse("0195f000-0000-7000-8000-0000000000e6"));

    /// <summary>
    /// An invoice of 123.00 that used 100.00 of its order's advance money, with the use taken back when <paramref name="undone"/>. A
    /// second use pays an invoice the report does not list.
    /// </summary>
    [Theory]
    [InlineData("a use both books have", false, "use", "", 23, 0, 0)]
    [InlineData("a use the ledger has not booked yet", false, "", "", 123, 1, 0)]
    [InlineData("a use the ledger refused", false, "", "use", 123, 0, 1)]
    [InlineData("a taken-back use", true, "use undo", "", 123, 0, 0)]
    [InlineData("a take-back the ledger has not booked yet", true, "use", "", 23, 1, 0)]
    [InlineData("a take-back the ledger refused", true, "use", "undo", 23, 0, 1)]
    [InlineData("a use and its take-back both refused", true, "", "use undo", 123, 0, 2)]
    public async Task Advance_money_an_invoice_used_is_compared_once_the_ledger_has_it(
        string what, bool undone, string booked, string refused, decimal receivables, int pending, int failures)
    {
        var elsewhere = Guid.Parse("0195f000-0000-7000-8000-0000000000e7");
        var service = Service(
            posting: [],
            failures: [],
            applications:
            [
                new ReceivableMoney(Used.Id, Invoice, null, 100m),
                .. undone ? new[] { new ReceivableMoney(UseUndone.Id, Invoice, null, -100m) } : [],
                new ReceivableMoney(elsewhere, Guid.Parse("0195f000-0000-7000-8000-0000000000a9"), null, 7m),
            ],
            ledger: new FakeLedger([Invoice], [], 0m)
            {
                Booked = [.. Rows(booked), (LedgerSourceTypes.AdvanceApplication, elsewhere)],
                Refused = Rows(refused),
                Receivables = receivables,
            });

        var report = await service.ReceivablesAsync(
            new ReceivablesReportQuery(To, null, ReportingLimits.PageSize, null), TestContext.Current.CancellationToken);

        Assert.True(report.IsSuccess, what);
        var reconciliation = report.Value.Reconciliation;
        Assert.Equal(
            (receivables, 0m, pending, failures),
            (reconciliation.SubLedger, reconciliation.Difference, reconciliation.PendingPostings, reconciliation.UnresolvedFailures));

        static List<(string Type, Guid Id)> Rows(string names) =>
            [.. names.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(name => name == "use" ? Used : UseUndone)];
    }

    /// <summary>
    /// Old debts have no sales document. One that the ledger booked stands on both sides, its take-back is compared once it is booked too,
    /// and an unbooked one is waiting.
    /// </summary>
    [Theory]
    [InlineData("a booked debt", false, "debt", "", 373, 0, 0)]
    [InlineData("a debt the ledger has not booked yet", false, "", "", 123, 1, 0)]
    [InlineData("a debt the ledger refused", false, "", "debt", 123, 0, 1)]
    [InlineData("a booked take-back", true, "debt undo", "", 123, 0, 0)]
    [InlineData("a take-back the ledger has not booked yet", true, "debt", "", 373, 1, 0)]
    public async Task An_old_debt_is_compared_once_the_ledger_has_it(
        string what, bool undone, string booked, string refused, decimal receivables, int pending, int failures)
    {
        var debt = (Type: LedgerSourceTypes.OpeningReceivable, Id: Guid.Parse("0195f000-0000-7000-8000-0000000000d1"));
        var undo = (Type: LedgerSourceTypes.OpeningReceivableReversal, Id: Guid.Parse("0195f000-0000-7000-8000-0000000000d2"));
        var service = Service(
            posting: [],
            failures: [],
            payments: [],
            debts: [Debt(debt.Id, 250m), .. undone ? new[] { Debt(undo.Id, -250m) } : []],
            ledger: new FakeLedger([Invoice], [], 0m) { Booked = Rows(booked), Refused = Rows(refused), Receivables = receivables });

        var report = await service.ReceivablesAsync(
            new ReceivablesReportQuery(To, null, ReportingLimits.PageSize, null), TestContext.Current.CancellationToken);

        Assert.True(report.IsSuccess, what);
        var reconciliation = report.Value.Reconciliation;
        Assert.Equal(
            (receivables, 0m, pending, failures),
            (reconciliation.SubLedger, reconciliation.Difference, reconciliation.PendingPostings, reconciliation.UnresolvedFailures));

        OpeningDebtInfo Debt(Guid id, decimal amount) => new(id, debt.Id, Customer, From, "PLN", amount);

        List<(string Type, Guid Id)> Rows(string names) =>
            [.. names.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(name => name == "debt" ? debt : undo)];
    }

    [Fact]
    public async Task The_totals_cover_every_group_while_the_page_holds_one()
    {
        var service = Service(
            posting: [],
            failures: [],
            lines:
            [
                Line(Invoice, Customer, 100m),
                Line(Guid.Parse("0195f000-0000-7000-8000-0000000000a2"), Guid.Parse("0195f000-0000-7000-8000-0000000000c2"), 50m),
            ]);

        var report = await service.SalesAsync(Query(limit: 1), TestContext.Current.CancellationToken);

        Assert.True(report.IsSuccess);
        Assert.Single(report.Value.Rows);
        Assert.NotNull(report.Value.NextCursor);
        Assert.Equal(150m, report.Value.Totals.Net);
    }

    [Fact]
    public async Task A_document_in_another_currency_is_refused_rather_than_summed()
    {
        var service = Service(posting: [], failures: [], lines: [Line(Invoice, Customer, 100m) with { Currency = "EUR" }]);

        var report = await service.SalesAsync(Query(), TestContext.Current.CancellationToken);

        Assert.True(report.IsFailure);
        Assert.Equal("reporting.mixed_currency", report.Error!.Code);

        var home = await service.DashboardAsync(new DashboardQuery(To, true, false, false, false), TestContext.Current.CancellationToken);
        Assert.Equal("reporting.mixed_currency", home.Error!.Code);
    }

    private static readonly Guid Main = Guid.Parse("0195f000-0000-7000-8000-0000000000b1");

    private static readonly Guid Branch = Guid.Parse("0195f000-0000-7000-8000-0000000000b2");

    private static readonly Guid Widget = Guid.Parse("0195f000-0000-7000-8000-0000000000d1");

    private static readonly Guid Gold = Guid.Parse("0195f000-0000-7000-8000-0000000000d2");

    [Fact]
    public async Task Walking_every_page_one_row_at_a_time_returns_every_row_once()
    {
        var service = Service(
            posting: [],
            failures: [],
            stock: TwoWarehouses,
            lines:
            [
                Line(Invoice, Customer, 100m),
                Line(Guid.Parse("0195f000-0000-7000-8000-0000000000a2"), Guid.Parse("0195f000-0000-7000-8000-0000000000c2"), 50m),
                Line(Guid.Parse("0195f000-0000-7000-8000-0000000000a3"), Guid.Parse("0195f000-0000-7000-8000-0000000000c3"), 25m),
            ]);
        var ct = TestContext.Current.CancellationToken;

        async Task<List<T>> Walk<T>(Func<string?, Task<(IReadOnlyList<T> Rows, string? Next)>> read)
        {
            var all = new List<T>();
            string? cursor = null;
            do
            {
                var page = await read(cursor);
                Assert.True(page.Rows.Count <= 1);
                all.AddRange(page.Rows);
                cursor = page.Next;
            }
            while (cursor is not null);
            return all;
        }

        var grouped = await Walk(async cursor =>
        {
            var view = (await service.StockAsync(new StockReportQuery(To, 1, cursor, StockGrouping.Warehouse, WithCost: true), ct)).Value;
            return (view.Rows, view.NextCursor);
        });
        Assert.Equal(3, grouped.Count);
        Assert.Equal(3, grouped.Select(row => (row.WarehouseId, row.ProductId)).Distinct().Count());

        var flat = await Walk(async cursor =>
        {
            var view = (await service.StockAsync(new StockReportQuery(To, 1, cursor, WithCost: true), ct)).Value;
            return (view.Rows, view.NextCursor);
        });
        Assert.Equal(2, flat.Count);

        var sales = await Walk(async cursor =>
        {
            var view = (await service.SalesAsync(new SalesReportQuery(From, To, SalesGrouping.Customer, null, null, 1, cursor), ct)).Value;
            return (view.Rows, view.NextCursor);
        });
        Assert.Equal(175m, sales.Sum(row => row.Net));
    }

    [Theory]
    [InlineData(nameof(StockGrouping.Warehouse), 1)]
    [InlineData(nameof(StockGrouping.Warehouse), 7)]
    [InlineData(nameof(StockGrouping.Product), 1)]
    [InlineData(nameof(StockGrouping.Product), 7)]
    public async Task The_pages_of_the_warehouse_breakdown_follow_the_written_keys_with_the_goods_on_the_way_last(string groupedBy, int limit)
    {
        // Ids that differ in every byte, high bits included: the page is cut by comparing ids, the cursor by comparing their hex.
        static Guid Id(int seed) => new(System.Security.Cryptography.SHA256.HashData(BitConverter.GetBytes(seed)).AsSpan(0, 16));
        var warehouses = Enumerable.Range(1, 5).Select(Id).ToList();
        var products = Enumerable.Range(100, 6).Select(Id).ToList();
        var stock = warehouses
            .SelectMany((warehouse, w) => products.Select((product, p) =>
                new StockAsOfRow(warehouse, product, w + 1, new Money((w * 10) + p + 1, new Currency("PLN")))))
            .ToList();
        ReservationInfo[] reserved = [new(null, products[0], 1m), new(null, products[3], 2m), new(warehouses[2], products[1], 3m), new(warehouses[0], Id(999), 4m)];
        var service = Service(posting: [], failures: [], stock: stock, reserved: reserved, onTheWay: OnTheRoad);
        var ct = TestContext.Current.CancellationToken;
        var grouping = Enum.Parse<StockGrouping>(groupedBy);
        string Key(Guid? warehouse, Guid product)
        {
            var place = warehouse?.ToString("N") ?? new string('z', 32);
            return grouping == StockGrouping.Warehouse ? $"{place}{product:N}" : $"{product:N}{place}";
        }

        var expected = stock.Select(row => (row.WarehouseId, row.ProductId))
            .Concat(reserved.Select(row => (row.WarehouseId, row.ProductId)))
            .Distinct()
            .OrderBy(row => Key(row.WarehouseId, row.ProductId), StringComparer.Ordinal)
            .ToList();
        var rows = new List<StockRow>();
        string? cursor = null;
        do
        {
            var view = (await service.StockAsync(new StockReportQuery(To, limit, cursor, grouping, WithReserved: true, WithCost: true), ct)).Value;
            Assert.InRange(view.Rows.Count, 1, limit);
            // The subtotals and totals are over every row, whatever the page.
            Assert.Equal(expected.Select(row => grouping == StockGrouping.Warehouse ? row.WarehouseId : row.ProductId).Distinct(), view.Groups!.Select(group => group.Id));
            Assert.Equal((stock.Sum(row => row.Quantity), 10m), (view.TotalQuantity, view.TotalReserved));
            rows.AddRange(view.Rows);
            cursor = view.NextCursor;
        }
        while (cursor is not null && rows.Count < 100);

        Assert.Equal(expected, rows.SkipLast(OnTheRoad.Length).Select(row => (row.WarehouseId, row.ProductId)));
        Assert.All(rows.TakeLast(OnTheRoad.Length), row => Assert.NotNull(row.OnTheWay));
        Assert.Equal(3m, Assert.Single(rows, row => row.WarehouseId == warehouses[2] && row.ProductId == products[1]).Reserved);
        Assert.Equal(10m, rows.Sum(row => row.Reserved ?? 0m));
    }

    private static StockOnTheWayRow Travelling(Guid destination, Guid product, decimal quantity, decimal value, bool goingBack = false) =>
        new(new StockOnTheWayKey(destination, product, goingBack), quantity, new Money(value, new Currency("PLN")));

    private static readonly StockOnTheWayRow[] OnTheRoad =
    [
        Travelling(Branch, Widget, 4m, 40.00m),
        Travelling(Branch, Widget, 1m, 10.00m, goingBack: true),
        Travelling(Main, Gold, 2m, 1000.00m),
    ];

    [Theory]
    [InlineData(null)]
    [InlineData(nameof(StockGrouping.Warehouse))]
    [InlineData(nameof(StockGrouping.Product))]
    public async Task Goods_on_the_way_have_their_own_rows_and_count_in_the_value_but_in_no_warehouse(string? groupedBy)
    {
        StockGrouping? grouping = groupedBy is null ? null : Enum.Parse<StockGrouping>(groupedBy);
        var service = Service(posting: [], failures: [], stock: TwoWarehouses, onTheWay: OnTheRoad);
        var ct = TestContext.Current.CancellationToken;

        var view = (await service.StockAsync(
            new StockReportQuery(To, ReportingLimits.PageSize, null, grouping, WithCost: true), ct)).Value;

        var apart = view.Rows.Where(row => row.OnTheWay is not null).ToList();
        Assert.Equal(3, apart.Count);
        Assert.Equal(apart, view.Rows.TakeLast(3));
        Assert.Contains(apart, row => row is { OnTheWay: "to", WarehouseName: "Branch", Quantity: 4m, Value: 40.00m });
        Assert.Contains(apart, row => row is { OnTheWay: "back", WarehouseName: "Branch", Quantity: 1m, Value: 10.00m });
        Assert.Contains(apart, row => row is { OnTheWay: "to", WarehouseName: "Main", Quantity: 2m, Value: 1000.00m });
        Assert.Equal(1600.07m, view.TotalValue);
        Assert.Equal(6m, view.TotalQuantity);
        if (view.Groups is { } groups)
        {
            Assert.Equal(550.07m, groups.Sum(group => group.Value));
        }
    }

    [Fact]
    public async Task A_warehouse_filter_shows_goods_going_to_it_apart_and_out_of_its_total()
    {
        var service = Service(posting: [], failures: [], stock: TwoWarehouses, onTheWay: OnTheRoad);
        var ct = TestContext.Current.CancellationToken;

        var view = (await service.StockAsync(
            new StockReportQuery(To, ReportingLimits.PageSize, null, WarehouseId: Branch, WithCost: true), ct)).Value;

        Assert.Equal(["back", "to"], view.Rows.Where(row => row.OnTheWay is not null).Select(row => row.OnTheWay));
        Assert.All(view.Rows.Where(row => row.OnTheWay is not null), row => Assert.Equal(Branch, row.WarehouseId));
        Assert.Equal(479.97m, view.TotalValue);
        Assert.Equal(-1m, view.TotalQuantity);
    }

    [Theory]
    [InlineData(nameof(StockGrouping.Warehouse))]
    [InlineData(nameof(StockGrouping.Product))]
    public async Task Goods_on_the_way_are_subtotalled_by_destination_and_direction_over_every_page(string groupedBy)
    {
        var grouping = Enum.Parse<StockGrouping>(groupedBy);
        var service = Service(posting: [], failures: [], stock: TwoWarehouses, onTheWay: OnTheRoad);
        var ct = TestContext.Current.CancellationToken;

        var view = (await service.StockAsync(new StockReportQuery(To, 1, null, grouping, WithCost: true), ct)).Value;
        var withoutCost = (await service.StockAsync(new StockReportQuery(To, 1, null, grouping), ct)).Value;

        // Those still going to a receiver first, then those going back.
        Assert.Equal(
            [("Main", "to", 1000.00m), ("Branch", "to", 40.00m), ("Branch", "back", 10.00m)],
            view.OnTheWayGroups!
                .OrderBy(group => group.OnTheWay == "back")
                .ThenByDescending(group => group.WarehouseName, StringComparer.Ordinal)
                .Select(group => (group.WarehouseName!, group.OnTheWay!, group.Value!.Value)));
        Assert.Equal("back", view.OnTheWayGroups![^1].OnTheWay);
        Assert.Equal(1050.00m, view.OnTheWayTotal!.Value);
        Assert.True(view.OnTheWayInTotal);
        Assert.All(withoutCost.OnTheWayGroups!, group => Assert.Null(group.Value));
        Assert.Null(withoutCost.OnTheWayTotal!.Value);
    }

    [Fact]
    public async Task Under_a_warehouse_filter_the_goods_on_the_way_have_their_own_total()
    {
        var service = Service(posting: [], failures: [], stock: TwoWarehouses, onTheWay: OnTheRoad);
        var ct = TestContext.Current.CancellationToken;

        var view = (await service.StockAsync(
            new StockReportQuery(To, ReportingLimits.PageSize, null, WarehouseId: Branch, WithCost: true), ct)).Value;

        Assert.False(view.OnTheWayInTotal);
        Assert.Equal(50.00m, view.OnTheWayTotal!.Value);
        Assert.Equal(5m, view.OnTheWayTotal.Quantity);
    }

    [Fact]
    public async Task The_dashboard_lists_the_stock_value_on_the_way_only_to_who_may_read_costs()
    {
        var service = Service(posting: [], failures: [], stock: TwoWarehouses, onTheWay: OnTheRoad);
        var ct = TestContext.Current.CancellationToken;

        var view = (await service.DashboardAsync(new DashboardQuery(To, false, false, true, true), ct)).Value;
        var withoutCost = (await service.DashboardAsync(new DashboardQuery(To, false, false, true, false), ct)).Value;

        Assert.Equal(3, view.StockOnTheWay!.Count);
        Assert.Equal(1050.00m, view.StockOnTheWay.Sum(row => row.Value));
        Assert.Equal("back", view.StockOnTheWay[^1].OnTheWay);
        Assert.Null(withoutCost.StockOnTheWay);
    }

    [Fact]
    public async Task A_product_filter_keeps_only_that_products_goods_on_the_way()
    {
        var service = Service(posting: [], failures: [], stock: TwoWarehouses, onTheWay: OnTheRoad);
        var ct = TestContext.Current.CancellationToken;

        var view = (await service.StockAsync(
            new StockReportQuery(To, ReportingLimits.PageSize, null, ProductContains: "widget", WithCost: true), ct)).Value;

        Assert.All(view.Rows, row => Assert.Equal(Widget, row.ProductId));
        Assert.Equal(2, view.Rows.Count(row => row.OnTheWay is not null));
        Assert.Equal(100.07m, view.TotalValue);
    }

    [Fact]
    public async Task Walking_one_row_at_a_time_returns_both_kinds_of_one_product_and_destination()
    {
        var service = Service(posting: [], failures: [], stock: TwoWarehouses, onTheWay: OnTheRoad);
        var ct = TestContext.Current.CancellationToken;

        var all = new List<StockRow>();
        string? cursor = null;
        do
        {
            var view = (await service.StockAsync(new StockReportQuery(To, 1, cursor, WithCost: true), ct)).Value;
            all.AddRange(view.Rows);
            cursor = view.NextCursor;
        }
        while (cursor is not null);

        Assert.Equal(5, all.Count);
        Assert.Equal(3, all.Count(row => row.OnTheWay is not null));
    }

    private static bool Contiguous(IEnumerable<Guid> keys)
    {
        var list = keys.ToList();
        var changes = list.Zip(list.Skip(1)).Count(pair => pair.First != pair.Second);
        return changes == list.Distinct().Count() - 1;
    }

    private static StockAsOfRow Held(Guid warehouse, Guid product, decimal quantity, decimal value) =>
        new(warehouse, product, quantity, new Money(value, new Currency("PLN")));

    private static readonly StockAsOfRow[] TwoWarehouses =
    [
        Held(Main, Widget, 7m, 70.10m),
        Held(Branch, Widget, -2m, -20.03m),
        Held(Branch, Gold, 1m, 500.00m),
        Held(Main, Gold, 0m, 0m),
    ];

    [Fact]
    public async Task The_warehouse_rows_of_a_product_add_up_to_its_single_row_and_the_grand_total_is_unchanged()
    {
        var service = Service(posting: [], failures: [], stock: TwoWarehouses);
        var ct = TestContext.Current.CancellationToken;

        var flat = (await service.StockAsync(new StockReportQuery(To, ReportingLimits.PageSize, null, WithCost: true), ct)).Value;
        var split = (await service.StockAsync(
            new StockReportQuery(To, ReportingLimits.PageSize, null, StockGrouping.Warehouse, WithCost: true), ct)).Value;

        var widget = Assert.Single(flat.Rows, row => row.ProductId == Widget);
        var widgetRows = split.Rows.Where(row => row.ProductId == Widget).ToList();
        Assert.Equal(2, widgetRows.Count);
        Assert.Equal(widget.Quantity, widgetRows.Sum(row => row.Quantity));
        Assert.Equal(widget.Value, widgetRows.Sum(row => row.Value));
        Assert.Contains(widgetRows, row => row.WarehouseName == "Branch" && row.Quantity == -2m);

        // The empty holding is left out, as the one-row report leaves out an empty product.
        Assert.Equal(3, split.Rows.Count);
        Assert.Equal(flat.TotalValue, split.TotalValue);
        Assert.Equal(flat.TotalQuantity, split.TotalQuantity);
        Assert.Equal(550.07m, split.TotalValue);
        Assert.Equal(flat.Reconciliation, split.Reconciliation);

        Assert.Equal(StockGrouping.Warehouse, split.Grouping);
        var groups = split.Groups!.ToDictionary(group => group.Name);
        Assert.Equal(70.10m, groups["Main"].Value);
        Assert.Equal(479.97m, groups["Branch"].Value);
        Assert.Equal(-1m, groups["Branch"].Quantity);

        // Rows come group by group, so a page never interleaves two warehouses.
        Assert.True(Contiguous(split.Rows.Select(row => row.WarehouseId!.Value)));
    }

    [Fact]
    public async Task Product_first_grouping_returns_product_subtotals_summed_on_the_server()
    {
        var service = Service(posting: [], failures: [], stock: TwoWarehouses);

        var split = (await service.StockAsync(
            new StockReportQuery(To, ReportingLimits.PageSize, null, StockGrouping.Product, WithCost: true),
            TestContext.Current.CancellationToken)).Value;

        var groups = split.Groups!.ToDictionary(group => group.Id!.Value);
        Assert.Equal(2, groups.Count);
        Assert.Equal(50.07m, groups[Widget].Value);
        Assert.Equal(5m, groups[Widget].Quantity);
        Assert.Equal(500.00m, groups[Gold].Value);
        Assert.True(Contiguous(split.Rows.Select(row => row.ProductId)));
    }

    [Fact]
    public async Task The_filters_narrow_rows_and_totals_but_not_the_reconciliation()
    {
        var service = Service(posting: [], failures: [], stock: TwoWarehouses);
        var ct = TestContext.Current.CancellationToken;
        var all = (await service.StockAsync(new StockReportQuery(To, ReportingLimits.PageSize, null, StockGrouping.Warehouse, WithCost: true), ct)).Value;

        var branch = (await service.StockAsync(
            new StockReportQuery(To, ReportingLimits.PageSize, null, StockGrouping.Warehouse, WarehouseId: Branch, WithCost: true), ct)).Value;
        Assert.All(branch.Rows, row => Assert.Equal(Branch, row.WarehouseId));
        Assert.Equal(479.97m, branch.TotalValue);
        Assert.Equal(all.Reconciliation, branch.Reconciliation);

        // "qızıl" finds "QIZIL": the dotless and dotted i fold to one letter, as in the record search.
        var gold = (await service.StockAsync(
            new StockReportQuery(To, ReportingLimits.PageSize, null, StockGrouping.Warehouse, ProductContains: "qızıl", WithCost: true), ct)).Value;
        var row = Assert.Single(gold.Rows);
        Assert.Equal(Gold, row.ProductId);
        Assert.Equal(500.00m, gold.TotalValue);
    }

    private static readonly Guid Spare = Guid.Parse("0195f000-0000-7000-8000-0000000000d3");

    private static readonly ReservationInfo[] Reservations =
    [
        new(Main, Widget, 3m),
        new(Branch, Gold, 2m),
        new(null, Widget, 1m),
        new(Main, Spare, 9m),
    ];

    [Fact]
    public async Task Free_is_the_balance_minus_reserved_in_every_row_group_and_total()
    {
        var service = Service(posting: [], failures: [], stock: TwoWarehouses, reserved: Reservations);
        var ct = TestContext.Current.CancellationToken;

        var flat = (await service.StockAsync(new StockReportQuery(To, ReportingLimits.PageSize, null, WithReserved: true, WithCost: true), ct)).Value;
        var widget = Assert.Single(flat.Rows, row => row.ProductId == Widget);
        Assert.Equal((5m, 4m, 1m), (widget.Quantity, widget.Reserved, widget.Free));
        var gold = Assert.Single(flat.Rows, row => row.ProductId == Gold);
        Assert.Equal((1m, 2m, -1m), (gold.Quantity, gold.Reserved, gold.Free));
        // Reserved but not in stock: a row with balance and value zero, its Free negative.
        var spare = Assert.Single(flat.Rows, row => row.ProductId == Spare);
        Assert.Equal((0m, 0m, 9m, -9m), (spare.Quantity, spare.Value, spare.Reserved, spare.Free));
        Assert.Equal((6m, 15m, -9m), (flat.TotalQuantity, flat.TotalReserved, flat.TotalFree));
        Assert.Equal(550.07m, flat.TotalValue);
        Assert.All(flat.Rows, row => Assert.Equal(row.Quantity - row.Reserved, row.Free));

        var byWarehouse = (await service.StockAsync(
            new StockReportQuery(To, ReportingLimits.PageSize, null, StockGrouping.Warehouse, WithReserved: true, WithCost: true), ct)).Value;
        var noWarehouse = byWarehouse.Rows[^1];
        Assert.Null(noWarehouse.WarehouseId);
        Assert.Equal(StockReportView.NoWarehouse, noWarehouse.WarehouseName);
        Assert.Equal((Widget, 0m, 1m, -1m), (noWarehouse.ProductId, noWarehouse.Quantity, noWarehouse.Reserved, noWarehouse.Free));
        var main = Assert.Single(byWarehouse.Groups!, group => group.Id == Main);
        Assert.Equal((7m, 12m, -5m), (main.Quantity, main.Reserved, main.Free));
        var none = Assert.Single(byWarehouse.Groups!, group => group.Id is null);
        Assert.Equal((0m, 1m, -1m), (none.Quantity, none.Reserved, none.Free));
        Assert.Equal(byWarehouse.Groups!.Sum(group => group.Reserved), byWarehouse.TotalReserved);
        Assert.Equal(byWarehouse.Groups!.Sum(group => group.Free), byWarehouse.TotalFree);
        Assert.Equal((flat.TotalReserved, flat.TotalFree, flat.TotalValue), (byWarehouse.TotalReserved, byWarehouse.TotalFree, byWarehouse.TotalValue));
    }

    [Fact]
    public async Task A_past_date_has_no_reserved_or_free_and_no_reserved_only_rows()
    {
        var service = Service(posting: [], failures: [], stock: TwoWarehouses, reserved: Reservations);
        var ct = TestContext.Current.CancellationToken;

        var flat = (await service.StockAsync(new StockReportQuery(To, ReportingLimits.PageSize, null, WithCost: true), ct)).Value;

        Assert.Null(flat.TotalReserved);
        Assert.Null(flat.TotalFree);
        Assert.All(flat.Rows, row => Assert.Null(row.Reserved));
        Assert.DoesNotContain(flat.Rows, row => row.ProductId == Spare);
    }

    [Fact]
    public async Task A_warehouse_filter_leaves_out_the_reservations_of_orders_without_a_warehouse()
    {
        var service = Service(posting: [], failures: [], stock: TwoWarehouses, reserved: Reservations);
        var ct = TestContext.Current.CancellationToken;

        var main = (await service.StockAsync(
            new StockReportQuery(To, ReportingLimits.PageSize, null, StockGrouping.Warehouse, Main, WithReserved: true, WithCost: true), ct)).Value;

        Assert.All(main.Rows, row => Assert.Equal(Main, row.WarehouseId));
        Assert.Equal(12m, main.TotalReserved);
        Assert.Equal(-5m, main.TotalFree);
    }

    [Fact]
    public async Task Kilograms_and_pieces_are_never_added()
    {
        var service = Service(posting: [], failures: [], stock: TwoWarehouses, reserved: Reservations, goldUnit: "KGM");
        var ct = TestContext.Current.CancellationToken;
        Task<Result<StockReportView>> Stock(StockGrouping? grouping) =>
            service.StockAsync(new StockReportQuery(To, ReportingLimits.PageSize, null, grouping, WithReserved: true, WithCost: true), ct);

        var flat = (await Stock(null)).Value;
        Assert.Equal("KGM", Assert.Single(flat.Rows, row => row.ProductId == Gold).Unit);
        Assert.Equal("C62", Assert.Single(flat.Rows, row => row.ProductId == Widget).Unit);
        Assert.Equal((null, null, null, null), (flat.TotalQuantity, flat.TotalReserved, flat.TotalFree, flat.TotalUnit));
        Assert.Equal(550.07m, flat.TotalValue);

        var byWarehouse = (await Stock(StockGrouping.Warehouse)).Value;
        Assert.Null(byWarehouse.TotalQuantity);
        var branch = Assert.Single(byWarehouse.Groups!, group => group.Id == Branch);
        Assert.Equal((null, null, null, null), (branch.Quantity, branch.Reserved, branch.Free, branch.Unit));
        // A group of one unit keeps its total.
        var none = Assert.Single(byWarehouse.Groups!, group => group.Id is null);
        Assert.Equal((0m, 1m, "C62"), (none.Quantity, none.Reserved, none.Unit));

        var byProduct = (await Stock(StockGrouping.Product)).Value;
        var widget = Assert.Single(byProduct.Groups!, group => group.Id == Widget);
        Assert.Equal((5m, "C62"), (widget.Quantity, widget.Unit));
        Assert.Null(byProduct.TotalQuantity);

        var table = ReportTables.Stock(flat);
        Assert.Equal(["Product", "Quantity", "Unit", "Value", "Reserved", "Free"], table.Columns.Select(column => column.Header));
    }

    /// <summary>A file says the unit's name, not its UN/ECE code (ERPCO-1080).</summary>
    [Theory]
    [InlineData("XBX", "Box")]
    [InlineData("XPK", "Pack")]
    [InlineData("XRO", "Roll")]
    public async Task A_box_a_pack_and_a_roll_are_named_in_the_file(string code, string name)
    {
        var service = Service(posting: [], failures: [], stock: TwoWarehouses, reserved: Reservations, goldUnit: code);
        var query = new StockReportQuery(To, ReportingLimits.PageSize, null, null, WithReserved: true, WithCost: true);

        var table = ReportTables.Stock((await service.StockAsync(query, TestContext.Current.CancellationToken)).Value);

        var units = table.Rows.Select(row => row[2].Text).ToList();
        Assert.Contains(name, units);
        Assert.DoesNotContain(code, units);
    }

    [Theory]
    [InlineData("Customer")]
    [InlineData("Period")]
    [InlineData("Product")]
    public async Task Sales_add_a_quantity_only_within_one_unit(string by)
    {
        var grouping = Enum.Parse<SalesGrouping>(by);
        var lines = new[]
        {
            Line(Invoice, Customer, 100m) with { ProductId = Widget, Quantity = 2m },
            Line(Invoice, Customer, 50m) with { ProductId = Gold, Quantity = 3m, UnitCode = "KGM" },
        };
        var query = new SalesReportQuery(From, To, grouping, null, null, ReportingLimits.PageSize, null);
        var ct = TestContext.Current.CancellationToken;

        var mixed = (await Service(posting: [], failures: [], lines: lines).SalesAsync(query, ct)).Value;
        Assert.Equal((null, null), (mixed.Totals.Quantity, mixed.Totals.Unit));
        if (grouping == SalesGrouping.Product)
        {
            Assert.Equal([(2m, "C62"), (3m, "KGM")], mixed.Rows.Select(row => (row.Quantity!.Value, row.Unit!)));
        }
        else
        {
            var row = Assert.Single(mixed.Rows);
            Assert.Equal((null, null), (row.Quantity, row.Unit));
        }

        var oneUnit = lines.Select(line => line with { UnitCode = "C62" }).ToArray();
        var same = (await Service(posting: [], failures: [], lines: oneUnit).SalesAsync(query, ct)).Value;
        Assert.Equal((5m, "C62"), (same.Totals.Quantity, same.Totals.Unit));
    }

    [Fact]
    public async Task A_product_sold_in_two_units_has_no_quantity_total()
    {
        // The card said pieces at the first sale and kilograms at the second; the card today says pieces.
        var lines = new[]
        {
            Line(Invoice, Customer, 100m) with { ProductId = Widget, Quantity = 10m },
            Line(Invoice, Customer, 50m) with { ProductId = Widget, Quantity = 5m, UnitCode = "KGM" },
        };

        var report = (await Service(posting: [], failures: [], lines: lines).SalesAsync(
            new SalesReportQuery(From, To, SalesGrouping.Product, null, null, ReportingLimits.PageSize, null),
            TestContext.Current.CancellationToken)).Value;

        var row = Assert.Single(report.Rows);
        Assert.Equal((null, null), (row.Quantity, row.Unit));
        Assert.Equal((null, null), (report.Totals.Quantity, report.Totals.Unit));

        var table = ReportTables.Sales(report);
        Assert.Equal((string.Empty, string.Empty), (table.Rows[0][4].Text, table.Rows[0][5].Text));
        Assert.Equal((string.Empty, string.Empty), (table.Totals![4].Text, table.Totals[5].Text));
    }

    private static readonly DateTimeOffset Now = new(2026, 1, 31, 12, 0, 0, TimeSpan.Zero);

    // GH #42: a count with no entry is in flight for ten minutes, then it is "not in the journal"; a refused one is neither.
    [Theory]
    [InlineData(2, false, false, 1, 0)]
    [InlineData(11, false, false, 0, -5)]
    [InlineData(2, true, false, 0, 0)]
    [InlineData(11, true, false, 0, 0)]
    [InlineData(11, false, true, 0, 0)]
    public async Task A_count_without_an_entry_is_pending_and_then_not_in_the_journal(
        int minutesAgo, bool refused, bool posted, int pending, int notPosted)
    {
        var count = new CountMovement(Guid.CreateVersion7(), -5m, Now.AddMinutes(-minutesAgo));
        var service = Service(posting: posted ? [count.Id] : [], failures: refused ? [count.Id] : [], counts: [count]);

        var report = (await service.StockAsync(
            new StockReportQuery(To, ReportingLimits.PageSize, null, WithCost: true),
            TestContext.Current.CancellationToken)).Value;

        Assert.NotNull(report.Reconciliation);
        Assert.Equal(pending, report.Reconciliation.PendingPostings);
        Assert.Equal(notPosted, report.Reconciliation.NotPostedToLedger);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("Warehouse")]
    public async Task The_rows_do_not_wait_for_the_books_and_the_books_asked_apart_say_the_same(string? by)
    {
        var ct = TestContext.Current.CancellationToken;
        var reads = new FakeStock(
            [new StockAsOfRow(Main, Widget, 3m, new Money(30m, new Currency("PLN")))],
            [new CountMovement(Guid.CreateVersion7(), -5m, Now.AddMinutes(-11))],
            []);
        var service = Service(posting: [], failures: [], stockReads: reads);
        var grouping = by is null ? (StockGrouping?) null : Enum.Parse<StockGrouping>(by);
        var query = new StockReportQuery(To, ReportingLimits.PageSize, null, grouping, WithCost: true);

        var rows = (await service.StockAsync(query with { WithReconciliation = false }, ct)).Value;
        Assert.Null(rows.Reconciliation);
        Assert.Equal(30m, rows.TotalValue);
        Assert.Null((await service.StockReconciliationAsync(To, withCost: false, ct)).Value.Reconciliation);
        Assert.Equal(0, reads.BooksReads);

        var whole = (await service.StockAsync(query, ct)).Value;
        var apart = (await service.StockReconciliationAsync(To, withCost: true, ct)).Value;
        Assert.Equal(-5m, apart.Reconciliation!.NotPostedToLedger);
        Assert.Equal(whole.Reconciliation, apart.Reconciliation);
        Assert.Equal(rows.Rows, whole.Rows);
        Assert.Equal(2, reads.BooksReads);
    }

    [Theory]
    [InlineData("Customer")]
    [InlineData("Period")]
    [InlineData("Product")]
    public async Task A_price_change_in_another_unit_does_not_blank_the_quantity(string by)
    {
        // Sold in pieces; the price change is on an older invoice in kilograms, and carries no quantity.
        var lines = new[]
        {
            Line(Invoice, Customer, 100m) with { ProductId = Widget, Quantity = 10m },
            PriceChange(20m) with { UnitCode = "KGM" },
        };

        var report = (await Service(posting: [], failures: [], lines: lines).SalesAsync(
            new SalesReportQuery(From, To, Enum.Parse<SalesGrouping>(by), null, null, ReportingLimits.PageSize, null),
            TestContext.Current.CancellationToken)).Value;

        var row = Assert.Single(report.Rows);
        Assert.Equal((10m, "C62", 80m), (row.Quantity, row.Unit, row.Net));
        Assert.Equal((10m, "C62", 80m), (report.Totals.Quantity, report.Totals.Unit, report.Totals.Net));
    }

    [Theory]
    [InlineData("KGM", "KGM")]
    [InlineData("C62", null)]
    public async Task A_row_of_price_changes_only_has_zero_quantity_and_a_unit_only_when_they_share_it(string second, string? unit)
    {
        var lines = new[]
        {
            PriceChange(20m) with { UnitCode = "KGM" },
            PriceChange(5m) with { UnitCode = second },
        };

        var report = (await Service(posting: [], failures: [], lines: lines).SalesAsync(
            new SalesReportQuery(From, To, SalesGrouping.Product, null, null, ReportingLimits.PageSize, null),
            TestContext.Current.CancellationToken)).Value;

        var row = Assert.Single(report.Rows);
        Assert.Equal((0m, unit), (row.Quantity, row.Unit));
        Assert.Equal((0m, unit), (report.Totals.Quantity, report.Totals.Unit));
    }

    [Fact]
    public async Task The_home_page_names_the_five_largest_customers_and_adds_up_the_others()
    {
        static Guid Buyer(int number) => new(number, 0, 0, new byte[8]);
        var lines = Enumerable.Range(1, 7).Select(number => Line(Guid.NewGuid(), Buyer(number), number * 10m))
            .Append(Line(Guid.NewGuid(), Buyer(1), 100m))
            .Append(PriceChange(5m) with { CustomerId = Buyer(7) })
            .ToList();

        var home = (await Service(posting: [], failures: [], lines: lines).DashboardAsync(
            new DashboardQuery(To, true, false, false, false), TestContext.Current.CancellationToken)).Value;

        // 1 bought 110, 7 bought 65 after the credit note, then 60, 50, 40; left are 30 and 20.
        Assert.Equal(
            [(Buyer(1), 110m), (Buyer(7), 65m), (Buyer(6), 60m), (Buyer(5), 50m), (Buyer(4), 40m)],
            home.Top!.Rows.Select(row => (row.Id, row.Net)));
        Assert.Equal((2, 50m, 375m), (home.Top.Others, home.Top.OthersNet, home.Top.Total));
        Assert.Null(home.Day);
    }

    [Fact]
    public async Task The_home_page_shows_each_shops_day_with_VAT_and_what_has_no_shop_last()
    {
        var lines = new[]
        {
            Line(Guid.NewGuid(), Customer, 100m),
            Line(Guid.NewGuid(), Customer, 50m) with { Kind = SalesDocumentKinds.CreditNote },
            Line(Guid.NewGuid(), Customer, 10m) with { WarehouseId = null },
        };
        ShopMoney[] money = [new(null, 1m), new(Guid.Empty, 2m), new(Branch, 30m), new(Main, -4m)];
        var service = Service(posting: [], failures: [], lines: lines, money: money);
        var ct = TestContext.Current.CancellationToken;

        var day = (await service.DashboardAsync(new DashboardQuery(To, true, false, false, false, IncludeMoney: true, IncludeDay: true), ct)).Value.Day!;
        Assert.Equal(
            [
                new ShopDayRow(Branch, "Branch", 0m, 30m),
                new ShopDayRow(Main, "Main", 61.5m, -4m),
                new ShopDayRow(null, null, 12.3m, 3m),
            ],
            day.Rows);
        Assert.Equal((73.8m, 29m), (day.Sales, day.Money));

        // On its own it is the same day, and a line in another currency is refused as on the dashboard.
        var alone = (await service.ShopsDayAsync(To, ct)).Value;
        Assert.Equal((To, day.Sales, day.Money), (alone.Today, alone.Day.Sales, alone.Day.Money));
        Assert.Equal(day.Rows, alone.Day.Rows);
        var mixed = Service(posting: [], failures: [], lines: [lines[0] with { Currency = "XXX" }]);
        Assert.Equal("reporting.mixed_currency", (await mixed.ShopsDayAsync(To, ct)).Error!.Code);

        // Without a right its figures are not there, nor a shop that only they would show.
        var sales = (await service.DashboardAsync(new DashboardQuery(To, true, false, false, false, IncludeDay: true), ct)).Value.Day!;
        Assert.Null(sales.Money);
        Assert.Equal([new ShopDayRow(Main, "Main", 61.5m, null), new ShopDayRow(null, null, 12.3m, null)], sales.Rows);
        var taken = (await service.DashboardAsync(new DashboardQuery(To, false, false, false, false, IncludeMoney: true, IncludeDay: true), ct)).Value;
        Assert.Null(taken.Top);
        Assert.Null(taken.Day!.Sales);
        Assert.Equal([new ShopDayRow(Branch, "Branch", null, 30m), new ShopDayRow(Main, "Main", null, -4m), new ShopDayRow(null, null, null, 3m)], taken.Day.Rows);
        Assert.Null((await service.DashboardAsync(new DashboardQuery(To, false, false, true, true, IncludeDay: true), ct)).Value.Day);
    }

    private static ReportService Service(
        IReadOnlyList<Guid> posting,
        IReadOnlyList<Guid> failures,
        IReadOnlyList<PostedLineInfo>? lines = null,
        decimal ledgerCredit = 0m,
        IReadOnlyList<StockAsOfRow>? stock = null,
        IReadOnlyList<ReservationInfo>? reserved = null,
        IReadOnlyList<ReceivableMoney>? payments = null,
        IReadOnlyList<ReceivableMoney>? refunds = null,
        IReadOnlyList<ReceivableMoney>? applications = null,
        IReadOnlyList<OpeningDebtInfo>? debts = null,
        FakeLedger? ledger = null,
        string? goldUnit = null,
        IReadOnlyList<CountMovement>? counts = null,
        IReadOnlyList<StockOnTheWayRow>? onTheWay = null,
        FakeStock? stockReads = null,
        IReadOnlyList<ShopMoney>? money = null,
        IReadOnlyList<InvoiceDebtInfo>? documents = null,
        IReadOnlyList<OpeningAdvancesHeld>? advances = null)
    {
        stockReads ??= new FakeStock(stock ?? [], counts ?? [], onTheWay ?? []);
        ledger ??= new FakeLedger(posting, failures, ledgerCredit);
        return new(
            new FakeSales(lines ?? [Line(Invoice, Customer, 100m)], posting) { Documents = documents },
            stockReads,
            new FakeWarehouses(),
            new FakeReceivables(payments ?? [], refunds ?? [], applications ?? [], debts ?? [], advances ?? []),
            new FakeMoney(money ?? []),
            ledger,
            new FakeParties(),
            new FakeProducts(goldUnit),
            new FakeProfiles(),
            new FakeReservations(reserved ?? []),
            new StockBooksComparison(stockReads, ledger, new FakeProfiles(), new TenantContext(), new StockBooksStatus(), new FixedClock()));
    }

    private static SalesReportQuery Query(int limit = ReportingLimits.PageSize) =>
        new(From, To, SalesGrouping.Customer, null, null, limit, null);

    private static PostedLineInfo Line(Guid invoice, Guid customer, decimal net) =>
        new(invoice, SalesDocumentKinds.Invoice, customer, new DateOnly(2026, 1, 15), Guid.NewGuid(), "Widget", 1m, "23", net, net * 0.23m, net * 1.23m, "PLN", "C62", Main, new DateOnly(2026, 1, 15), null, "goods");

    private static PostedLineInfo PriceChange(decimal net) =>
        Line(Guid.NewGuid(), Customer, net) with { Kind = SalesDocumentKinds.CreditNote, ProductId = Widget, Quantity = 0m };

    private sealed class FakeSales(IReadOnlyList<PostedLineInfo> lines, IReadOnlyList<Guid> posting) : ISalesInvoiceQuery
    {
        public Task<InvoiceBalanceInfo?> GetAsync(Guid invoiceId, CancellationToken cancellationToken) => Task.FromResult<InvoiceBalanceInfo?>(null);

        public Task<IReadOnlyList<CustomerInvoiceInfo>> OfCustomerAsync(Guid customerId, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<IReadOnlyList<PostedDocumentInfo>> PostedAsync(DateOnly? from, DateOnly? until, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<PostedDocumentInfo>>(
            [
                .. lines.Select(line => new PostedDocumentInfo(
                    line.InvoiceId,
                    line.Kind,
                    null,
                    "0001",
                    line.CustomerId,
                    line.IssueDate,
                    line.IssueDate.AddDays(14),
                    line.Currency,
                    line.Net,
                    line.Vat,
                    line.Gross)),
            ]);

        public Task<IReadOnlyList<PostedLineInfo>> PostedLinesAsync(
            DateOnly? from, DateOnly? until, IReadOnlyCollection<Guid>? warehouseIds, CancellationToken cancellationToken) =>
            Task.FromResult(lines);

        public Task<IReadOnlyList<PostedTotalInfo>> PostedTotalsAsync(PostedTotalsQuery query, CancellationToken cancellationToken) =>
            Task.FromResult(LineSums.Totals(lines, query));

        public Task<IReadOnlyList<PostedNetInfo>> PostedNetsAsync(DateOnly from, DateOnly until, CancellationToken cancellationToken) =>
            Task.FromResult(LineSums.Nets(lines));

        public Task<IReadOnlyList<MonthlyNet>> NetByMonthAsync(DateOnly from, DateOnly until, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<MonthlyNet>>(
            [
                .. lines.Select(line => new MonthlyNet(new DateOnly(line.IssueDate.Year, line.IssueDate.Month, 1), line.Currency, line.Net)),
            ]);

        public IAsyncEnumerable<InvoiceDebtInfo> DebtsAsync(DateOnly until, CancellationToken cancellationToken) =>
            (Documents ?? lines.Select(line => new InvoiceDebtInfo(
                line.InvoiceId, line.InvoiceId, line.CustomerId, line.IssueDate.AddDays(14), line.Currency, line.Gross))).ToAsyncEnumerable();

        public Task<IReadOnlyList<InvoiceBalanceInfo>> GetManyAsync(IReadOnlyCollection<Guid> invoiceIds, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<IReadOnlySet<Guid>> InWarehousesAsync(
            IReadOnlyCollection<Guid> invoiceIds, IReadOnlyCollection<Guid> warehouseIds, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public IReadOnlyList<Guid> Posting => posting;

        /// <summary>The documents of the receivables report; null takes them from the lines.</summary>
        public IReadOnlyList<InvoiceDebtInfo>? Documents { get; init; }
    }

    private sealed class FakeLedger(IReadOnlyList<Guid> posting, IReadOnlyList<Guid> failures, decimal credit) : ILedgerBalanceQuery
    {
        /// <summary>What the journal booked and refused beyond the invoices, as source type and document.</summary>
        public IReadOnlyList<(string Type, Guid Id)> Booked { get; init; } = [];

        public IReadOnlyList<(string Type, Guid Id)> Refused { get; init; } = [];

        public decimal Receivables { get; init; }

        /// <summary>A sale booked while the first report is read: the balance has it, the rows read before do not.</summary>
        public decimal BookedMeanwhile { get; init; }

        public int ReceivablesRead { get; private set; }

        public Task<LedgerTurnover> TurnoverAsync(string role, DateOnly? from, DateOnly? until, CancellationToken cancellationToken)
        {
            var receivables = 0m;
            if (role == "receivables")
            {
                receivables = Receivables + (ReceivablesRead == 0 ? BookedMeanwhile : 0m);
                ReceivablesRead++;
            }

            return Task.FromResult(new LedgerTurnover(receivables, role == "revenue" ? credit : 0m, "PLN"));
        }

        public Task<IReadOnlySet<Guid>> PostedSourceIdsAsync(string sourceType, DateOnly? from, DateOnly? until, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlySet<Guid>>(Of(sourceType, posting, Booked));

        public Task<IReadOnlySet<Guid>> PostedAmongAsync(
            IReadOnlyCollection<string> sourceTypes, IReadOnlyCollection<Guid> sourceIds, DateOnly? until, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public DateTimeOffset? PostedBefore() => null;

        public Task<IReadOnlySet<Guid>> FailedSourceIdsAsync(string sourceType, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlySet<Guid>>(Of(sourceType, failures, Refused));

        public Task<int> UnresolvedFailureCountAsync(CancellationToken cancellationToken) => Task.FromResult(failures.Count + Refused.Count);

        public Task<IReadOnlySet<Guid>> ReversedSourceIdsAsync(
            string sourceType, IReadOnlyCollection<Guid> sourceIds, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlySet<Guid>>(new HashSet<Guid>());

        private static HashSet<Guid> Of(string sourceType, IReadOnlyList<Guid> invoices, IReadOnlyList<(string Type, Guid Id)> others) =>
            [.. sourceType is LedgerSourceTypes.SalesInvoice or LedgerSourceTypes.InventoryMovement ? invoices : [], .. others.Where(other => other.Type == sourceType).Select(other => other.Id)];
    }

    private sealed class FakeStock(
        IReadOnlyList<StockAsOfRow> rows,
        IReadOnlyList<CountMovement> counts,
        IReadOnlyList<StockOnTheWayRow> onTheWay) : IStockQuery
    {
        public Task<StockBalanceDto> GetBalanceAsync(Guid warehouseId, Guid productId, CancellationToken cancellationToken) =>
            Task.FromResult(StockBalanceDto.Empty(new Currency("PLN")));

        public Task<StockAsOfReport> AsOfAsync(DateOnly asOf, CancellationToken cancellationToken) =>
            Task.FromResult(new StockAsOfReport(
                rows,
                new Money(rows.Sum(row => row.Value.Amount) + onTheWay.Sum(row => row.Value.Amount), new Currency("PLN")),
                onTheWay));

        public async Task<StockAsOfReport> AsOfByProductAsync(DateOnly asOf, CancellationToken cancellationToken)
        {
            var report = await AsOfAsync(asOf, cancellationToken);
            return report with
            {
                Rows = [.. report.Rows.GroupBy(row => row.ProductId).Select(product => new StockAsOfRow(
                    null,
                    product.Key,
                    product.Sum(row => row.Quantity),
                    new Money(product.Sum(row => row.Value.Amount), new Currency("PLN"))))],
            };
        }

        public int BooksReads { get; private set; }

        public Task<StockBooks> BooksAsOfAsync(DateOnly asOf, DateTimeOffset? recordedSince, CancellationToken cancellationToken)
        {
            BooksReads++;
            return Task.FromResult(new StockBooks(
                new Money(rows.Sum(row => row.Value.Amount) + onTheWay.Sum(row => row.Value.Amount), new Currency("PLN")),
                Money.Zero(new Currency("PLN")),
                [],
                counts,
                []));
        }

        public Task<StockSummary> SummaryAsOfAsync(DateOnly asOf, CancellationToken cancellationToken) =>
            Task.FromResult(new StockSummary(
                new Money(rows.Sum(row => row.Value.Amount) + onTheWay.Sum(row => row.Value.Amount), new Currency("PLN")),
                rows.GroupBy(row => row.ProductId).Count(product => product.Sum(row => row.Quantity) <= 0m),
                onTheWay));

        public Task<StockPartsCheck?> CheckPartsAsync(CancellationToken cancellationToken) =>
            Task.FromResult<StockPartsCheck?>(null);
    }

    private sealed class FixedClock : IClock
    {
        public DateTimeOffset UtcNow => Now;
    }

    private sealed class FakeWarehouses : IWarehouseQuery
    {
        public Task<IReadOnlyDictionary<Guid, string>> GetNamesAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyDictionary<Guid, string>>(ids.ToDictionary(id => id, id => id == Main ? "Main" : "Branch"));

        public Task<IReadOnlyList<Guid>> ListActiveIdsAsync(CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<Guid>>([]);
    }

    private sealed class FakeReceivables(
        IReadOnlyList<ReceivableMoney> payments,
        IReadOnlyList<ReceivableMoney> refunds,
        IReadOnlyList<ReceivableMoney> applications,
        IReadOnlyList<OpeningDebtInfo> debts,
        IReadOnlyList<OpeningAdvancesHeld> advances) : IReceivableQuery
    {
        public Task<ReceivableInfo?> GetAsync(Guid invoiceId, CancellationToken cancellationToken) => Task.FromResult<ReceivableInfo?>(null);

        public IAsyncEnumerable<ReceivableMoney> MoneyAsync(ReceivableMoneyKind kind, DateOnly asOf, CancellationToken cancellationToken) =>
            (kind switch
            {
                ReceivableMoneyKind.Payment => payments,
                ReceivableMoneyKind.AdvanceUsed => applications,
                _ => refunds,
            }).ToAsyncEnumerable();

        public Task<IReadOnlyList<OpeningDebtInfo>> OpeningDebtsAsync(DateOnly asOf, CancellationToken cancellationToken) =>
            Task.FromResult(debts);

        public Task<IReadOnlyList<OpeningAdvancesHeld>> OpeningAdvancesAsync(DateOnly asOf, CancellationToken cancellationToken) =>
            Task.FromResult(advances);

        public Task<ReceivableTotals> TotalsAsOfAsync(DateOnly asOf, CancellationToken cancellationToken) => throw new NotSupportedException();
    }

    private sealed class FakeMoney(IReadOnlyList<ShopMoney> shops) : IMoneyDayQuery
    {
        public Task<IReadOnlyList<ShopMoney>> ReceivedByShopAsync(DateOnly day, CancellationToken cancellationToken) => Task.FromResult(shops);
    }

    private sealed class FakeParties : IPartyQuery
    {
        public Task<PartyInfo?> GetAsync(Guid id, CancellationToken cancellationToken) => Task.FromResult<PartyInfo?>(null);

        public Task<IReadOnlyDictionary<Guid, string>> GetNamesAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyDictionary<Guid, string>>(ids.ToDictionary(id => id, _ => "Acme"));

        public Task<IReadOnlySet<Guid>> RetailBuyersAmongAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<IReadOnlyList<PartySearchHit>> SearchAsync(string text, PartyRole role, int limit, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<PartySearchHit>>([]);

        public Task<IReadOnlyDictionary<Guid, PartySummary>> GetManyAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<IReadOnlyList<PartyMatch>> MatchAsync(
            PartyRole role, IReadOnlyList<PartyDescription> rows, CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }

    private sealed class FakeProducts(string? goldUnit) : IProductQuery
    {
        public Task<bool> ExistsAsync(Guid id, CancellationToken cancellationToken) => Task.FromResult(true);

        public Task<ProductInfo?> GetAsync(Guid id, CancellationToken cancellationToken) => Task.FromResult<ProductInfo?>(null);

        public Task<IReadOnlyDictionary<Guid, ProductInfo>> GetManyAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyDictionary<Guid, ProductInfo>>(new Dictionary<Guid, ProductInfo>());

        public Task<IReadOnlyDictionary<string, ProductInfo>> GetByCodesAsync(
            IReadOnlyCollection<string> codes,
            CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyDictionary<string, ProductInfo>>(new Dictionary<string, ProductInfo>());

        public Task<IReadOnlyDictionary<Guid, string>> GetNamesAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyDictionary<Guid, string>>(ids.ToDictionary(id => id, id => id == Gold ? "QIZIL üzük" : "Widget"));

        public Task<IReadOnlyDictionary<Guid, string>> GetKindsAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyDictionary<Guid, string>>(ids.ToDictionary(id => id, _ => ProductKinds.Goods));

        public Task<IReadOnlyDictionary<Guid, string>> GetUnitCodesAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyDictionary<Guid, string>>(ids.ToDictionary(id => id, id => id == Gold && goldUnit is not null ? goldUnit : "C62"));

        public async Task<IReadOnlyDictionary<Guid, ProductLabel>> GetLabelsAsync(
            IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken)
        {
            var names = await GetNamesAsync(ids, cancellationToken);
            var units = await GetUnitCodesAsync(ids, cancellationToken);
            return ids.ToDictionary(id => id, id => new ProductLabel(names[id], "", units[id]));
        }

        public Task<Guid?> FindByBarcodeAsync(string code, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<IReadOnlyList<ProductSearchHit>> SearchAsync(string text, int limit, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<ProductSearchHit>>([]);

        public Task<GoodsPage> GoodsAsync(int skip, int take, CancellationToken cancellationToken) => throw new NotSupportedException();
    }

    private sealed class FakeReservations(IReadOnlyList<ReservationInfo> rows) : IReservationQuery
    {
        public Task<IReadOnlyList<ReservationInfo>> ReservedAsync(CancellationToken cancellationToken) => Task.FromResult(rows);
    }

    private sealed class FakeProfiles : ITenantProfileQuery
    {
        public Task<TenantProfile?> GetCurrentAsync(CancellationToken cancellationToken) =>
            Task.FromResult<TenantProfile?>(new TenantProfile(
                new TenantId(Guid.Parse("0195f000-0000-7000-8000-0000000000aa")),
                "PL",
                new Currency("PLN"),
                "Acme",
                null,
                null,
                null,
                null,
                null,
                null,
                null,
                null,
                null,
                true,
                "Europe/Warsaw"));
    }
}
