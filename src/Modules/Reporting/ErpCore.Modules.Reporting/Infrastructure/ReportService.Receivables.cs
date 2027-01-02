using System.Runtime.InteropServices;
using ErpCore.Modules.Ledger.Contracts;
using ErpCore.Modules.Payments.Contracts;
using ErpCore.Modules.Reporting.Application;
using ErpCore.SharedKernel;

namespace ErpCore.Modules.Reporting.Infrastructure;

/// <summary>
/// What customers owe at a date, aged, against the ledger's receivables account. Every document and every row of money is taken into one
/// balance per invoice as it is read, and the ledger's marks are held for one kind of row at a time: a company with a million documents
/// must fit in the memory of a small server.
/// </summary>
internal sealed partial class ReportService
{
    public async Task<Result<ReceivablesReportView>> ReceivablesAsync(
        ReceivablesReportQuery query,
        CancellationToken cancellationToken)
    {
        var report = await ReadReceivablesAsync(query, cancellationToken);

        // A sale booked while the report is read stands in the ledger's balance and not in the table. A difference that is real is there
        // again in a second reading.
        return report.IsSuccess && !report.Value.Reconciliation.Matches
            ? await ReadReceivablesAsync(query, cancellationToken)
            : report;
    }

    private async Task<Result<ReceivablesReportView>> ReadReceivablesAsync(
        ReceivablesReportQuery query,
        CancellationToken cancellationToken)
    {
        var currency = await CurrencyAsync(cancellationToken);
        var balances = new Dictionary<Guid, Balance>();
        var pending = 0;
        if (!await DocumentsAsync() || !await DebtsAsync())
        {
            return Result.Failure<ReceivablesReportView>(MixedCurrency);
        }

        // A payment, refund or use of advance money taken back is a row of its own, booked under a source type of its own.
        await MoneyAsync(ReceivableMoneyKind.Payment, LedgerSourceTypes.Payment, LedgerSourceTypes.PaymentReversal);
        await MoneyAsync(ReceivableMoneyKind.AdvanceUsed, LedgerSourceTypes.AdvanceApplication, LedgerSourceTypes.AdvanceUnapply);
        await MoneyAsync(ReceivableMoneyKind.Refund, LedgerSourceTypes.Refund, LedgerSourceTypes.RefundReversal);

        // The table's own total, less what the ledger has not booked yet: the same rows, so the comparison is about the table.
        var subLedger = 0m;
        var customers = new Dictionary<Guid, Ageing>();
        foreach (var balance in balances.Values)
        {
            // Without a day there is no invoice of that time, only a credit note to a later one.
            if (balance.Due is not { } due)
            {
                continue;
            }

            subLedger += balance.InLedger;
            if (balance.Amount != 0m && (query.CustomerId is not { } customer || balance.CustomerId == customer))
            {
                CollectionsMarshal.GetValueRefOrAddDefault(customers, balance.CustomerId, out _)
                    .Add(balance.Amount, query.AsOf.DayNumber - due.DayNumber);
            }
        }

        // Beside the debts and in no sum of them: another account of the ledger, checked by the month end.
        var advances = (await receivables.OpeningAdvancesAsync(query.AsOf, cancellationToken))
            .Where(advance => query.CustomerId is not { } asked || advance.CustomerId == asked)
            .ToList();
        var names = await parties.GetNamesAsync([.. customers.Keys.Union(advances.Select(advance => advance.CustomerId))], cancellationToken);
        var rows = customers
            .Select(customer => customer.Value.Row(customer.Key, names.GetValueOrDefault(customer.Key, customer.Key.ToString())))
            .OrderBy(row => row.CustomerId.ToString("N"), StringComparer.Ordinal)
            .ToList();
        var totals = new ReceivablesTotals(
            rows.Sum(row => row.Current),
            rows.Sum(row => row.Days1To30),
            rows.Sum(row => row.Days31To60),
            rows.Sum(row => row.Days61To90),
            rows.Sum(row => row.Over90),
            rows.Sum(row => row.CreditBalance),
            rows.Sum(row => row.Total));

        var turnover = await ledger.TurnoverAsync("receivables", null, query.AsOf, cancellationToken);
        var ledgerBalance = turnover.Debit - turnover.Credit;
        var reconciliation = new ReconciliationView(
            subLedger == ledgerBalance,
            subLedger,
            ledgerBalance,
            subLedger - ledgerBalance,
            pending,
            await ledger.UnresolvedFailureCountAsync(cancellationToken),
            0m,
            currency.Code,
            null);
        var page = Page(rows, query.Limit, query.Cursor, row => row.CustomerId.ToString("N"));
        return Result.Success(new ReceivablesReportView(
            query.AsOf,
            currency.Code,
            page.Rows,
            page.NextCursor,
            totals,
            reconciliation,
            [
                .. advances
                    .Select(advance => new OldAdvancesRow(
                        advance.CustomerId, names.GetValueOrDefault(advance.CustomerId, advance.CustomerId.ToString()), advance.Amount))
                    .OrderBy(advance => advance.CustomerName, StringComparer.Ordinal)
                    .ThenBy(advance => advance.CustomerId),
            ]));

        // Each reads the ledger's marks for its own rows and lets go of them when it ends. False: a row is in another currency.
        async Task<bool> DocumentsAsync()
        {
            var marks = await MarksAsync(LedgerSourceTypes.SalesInvoice, LedgerSourceTypes.SalesCreditNote, query.AsOf, cancellationToken);
            await foreach (var document in sales.DebtsAsync(query.AsOf, cancellationToken).WithCancellation(cancellationToken))
            {
                if (!string.Equals(document.Currency, currency.Code, StringComparison.Ordinal))
                {
                    return false;
                }

                Add(document.InvoiceId, document.CustomerId, document.Due, document.Amount, marks.Booked(document.DocumentId));

                // A document whose posting is empty (a zero-value service invoice, a transfer) writes no journal entry, so the ledger
                // rightly has none for it: it is neither pending nor a difference. (Payments, refunds and advances used cannot be zero.)
                pending += document.Amount != 0m && marks.Waiting(document.DocumentId) ? 1 : 0;
            }

            return true;
        }

        // Old debts have no sales document; the row that takes one back is negative and booked under its own source type.
        async Task<bool> DebtsAsync()
        {
            var marks = await MarksAsync(
                LedgerSourceTypes.OpeningReceivable, LedgerSourceTypes.OpeningReceivableReversal, query.AsOf, cancellationToken);
            foreach (var debt in await receivables.OpeningDebtsAsync(query.AsOf, cancellationToken))
            {
                if (!string.Equals(debt.Currency, currency.Code, StringComparison.Ordinal))
                {
                    return false;
                }

                Add(debt.DebtId, debt.CustomerId, debt.Due, debt.Amount, marks.Booked(debt.Id));
                pending += marks.Waiting(debt.Id) ? 1 : 0;
            }

            return true;
        }

        async Task MoneyAsync(ReceivableMoneyKind kind, string type, string takenBack)
        {
            var marks = await MarksAsync(type, takenBack, query.AsOf, cancellationToken);
            await foreach (var row in receivables.MoneyAsync(kind, query.AsOf, cancellationToken).WithCancellation(cancellationToken))
            {
                pending += marks.Waiting(row.Id) ? 1 : 0;

                // Money of an invoice dated after the report stands in no row, and the ledger holding it must read as a difference.
                if ((row.InvoiceId ?? row.OpeningDebtId) is { } owed && balances.TryGetValue(owed, out var balance))
                {
                    balance.Add(-row.Amount, marks.Booked(row.Id));
                    balances[owed] = balance;
                }
            }
        }

        void Add(Guid owed, Guid customerId, DateOnly? due, decimal amount, bool booked)
        {
            ref var balance = ref CollectionsMarshal.GetValueRefOrAddDefault(balances, owed, out _);
            balance.CustomerId = customerId;
            balance.Due ??= due;
            balance.Add(amount, booked);
        }
    }

    private async Task<LedgerMarks> MarksAsync(string type, string otherType, DateOnly asOf, CancellationToken cancellationToken) => new(
        await ledger.PostedSourceIdsAsync(type, null, asOf, cancellationToken),
        await ledger.PostedSourceIdsAsync(otherType, null, asOf, cancellationToken),
        await ledger.FailedSourceIdsAsync(type, cancellationToken),
        await ledger.FailedSourceIdsAsync(otherType, cancellationToken));

    /// <summary>What the ledger did with the rows of two source types up to the date: a row and the one that takes it back.</summary>
    private sealed record LedgerMarks(
        IReadOnlySet<Guid> Posted,
        IReadOnlySet<Guid> OtherPosted,
        IReadOnlySet<Guid> Failed,
        IReadOnlySet<Guid> OtherFailed)
    {
        public bool Booked(Guid id) => Posted.Contains(id) || OtherPosted.Contains(id);

        public bool Waiting(Guid id) => !Booked(id) && !Failed.Contains(id) && !OtherFailed.Contains(id);
    }

    /// <summary>What one invoice or old debt still owes, and the part of that the ledger has booked.</summary>
    private struct Balance
    {
        public Guid CustomerId;
        public DateOnly? Due;
        public decimal Amount;
        public decimal InLedger;

        public void Add(decimal amount, bool booked)
        {
            Amount += amount;
            InLedger += booked ? amount : 0m;
        }
    }

    /// <summary>One customer's debts by how long they are overdue; what the company owes the customer stands apart.</summary>
    private struct Ageing
    {
        private decimal current;
        private decimal days1To30;
        private decimal days31To60;
        private decimal days61To90;
        private decimal over90;
        private decimal credit;

        public void Add(decimal amount, int overdueDays)
        {
            _ = amount < 0m
                ? credit += amount
                : overdueDays switch
                {
                    <= 0 => current += amount,
                    <= 30 => days1To30 += amount,
                    <= 60 => days31To60 += amount,
                    <= 90 => days61To90 += amount,
                    _ => over90 += amount,
                };
        }

        public readonly ReceivablesRow Row(Guid customerId, string name) => new(
            customerId,
            name,
            current,
            days1To30,
            days31To60,
            days61To90,
            over90,
            credit,
            current + days1To30 + days31To60 + days61To90 + over90 + credit);
    }
}
