using System.Runtime.CompilerServices;
using ErpCore.Modules.Identity.Contracts;
using ErpCore.Modules.Payments.Contracts;
using ErpCore.Modules.Payments.Domain;
using ErpCore.Modules.Sales.Contracts;
using ErpCore.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace ErpCore.Modules.Payments.Infrastructure;

/// <summary>
/// The balance of one invoice, or of every open invoice and old debt at a date. The invoices come from Sales through its query contract
/// (architecture rule 3: no cross-schema join), the payments, refunds and advance money used are this module's own rows, and the
/// currency is the invoice's.
/// </summary>
internal sealed class ReceivableQuery(PaymentsDbContext db, ISalesInvoiceQuery invoices) : IReceivableQuery
{
    public async Task<ReceivableInfo?> GetAsync(Guid invoiceId, CancellationToken cancellationToken)
    {
        var invoice = await invoices.GetAsync(invoiceId, cancellationToken);
        if (invoice is null)
        {
            return null;
        }

        var payments = db.Payments.AsNoTracking().Where(payment => payment.InvoiceId == invoiceId);
        var received = await payments.SumAsync(payment => payment.Amount, cancellationToken);

        // An undone payment and its undo cancel out in the sum, and neither is a document a refund has to wait for.
        var lastPayment = await payments
            .Where(payment => payment.ReversesPaymentId == null && !db.Payments.Any(undo => undo.ReversesPaymentId == payment.Id))
            .MaxAsync(payment => (DateOnly?)payment.PaymentDate, cancellationToken);

        // Advance money that the invoice used, of its order or of an old advance, pays it like a payment does.
        var applications = db.AdvanceApplications.AsNoTracking().Where(row => row.InvoiceId == invoiceId);
        received += await applications.SumAsync(row => row.Amount, cancellationToken);
        var lastApplication = await applications
            .Where(row => row.ReversesId == null && !db.AdvanceApplications.Any(back => back.ReversesId == row.Id))
            .MaxAsync(row => (DateOnly?)row.Date, cancellationToken);
        var refunds = db.Refunds.AsNoTracking().Where(refund => refund.InvoiceId == invoiceId);
        var givenBack = await refunds.SumAsync(refund => refund.Amount, cancellationToken);

        // Until its undo's date a refund still counts, so another one dated earlier would give the same money back twice in a past report.
        var lastRefundUndo = await refunds
            .Where(refund => refund.ReversesRefundId != null)
            .MaxAsync(refund => (DateOnly?)refund.RefundDate, cancellationToken);
        var paid = received - givenBack;

        var gross = invoice.Gross;
        var outstanding = gross.Amount - invoice.Credited.Amount - paid;

        // What the invoice owes the buyer, and never more than was paid: a second bound on money going out, should the credited total
        // ever exceed the invoice.
        var refundable = Math.Max(0m, Math.Min(-outstanding, paid));
        return new ReceivableInfo(
            invoice.InvoiceId,
            gross,
            invoice.Credited,
            new Money(paid, gross.Currency),
            new Money(outstanding, gross.Currency),
            new Money(refundable, gross.Currency),
            Later(Later(Later(lastPayment, lastApplication), invoice.LatestCreditNoteDate), lastRefundUndo));
    }

    /// <summary>
    /// What is paid on each of these invoices today, as <see cref="GetAsync"/> counts it (payments and the advance money used, less
    /// refunds), in one batch. An invoice with no such row is absent.
    /// </summary>
    internal async Task<IReadOnlyDictionary<Guid, decimal>> PaidAsync(
        IReadOnlyCollection<Guid> invoiceIds,
        CancellationToken cancellationToken)
    {
        if (invoiceIds.Count == 0)
        {
            return new Dictionary<Guid, decimal>();
        }

        var received = await db.Payments.AsNoTracking()
            .Where(payment => payment.InvoiceId != null && invoiceIds.Contains(payment.InvoiceId.Value))
            .Select(payment => new { InvoiceId = payment.InvoiceId!.Value, payment.Amount })
            .ToListAsync(cancellationToken);
        var used = await db.AdvanceApplications.AsNoTracking()
            .Where(row => invoiceIds.Contains(row.InvoiceId))
            .Select(row => new { row.InvoiceId, row.Amount })
            .ToListAsync(cancellationToken);
        var givenBack = await db.Refunds.AsNoTracking()
            .Where(refund => invoiceIds.Contains(refund.InvoiceId))
            .Select(refund => new { refund.InvoiceId, Amount = -refund.Amount })
            .ToListAsync(cancellationToken);

        return received.Concat(used).Concat(givenBack)
            .GroupBy(row => row.InvoiceId)
            .ToDictionary(group => group.Key, group => group.Sum(row => row.Amount));
    }

    private static DateOnly? Later(DateOnly? one, DateOnly? other) => one is null || other > one ? other : one;

    public async IAsyncEnumerable<ReceivableMoney> MoneyAsync(
        ReceivableMoneyKind kind,
        DateOnly asOf,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        // Plan I: bound a report read so a runaway query is cancelled, not left holding a connection.
        db.Database.SetCommandTimeout(TimeSpan.FromSeconds(60));
        switch (kind)
        {
            case ReceivableMoneyKind.Payment:
                await foreach (var payment in db.Payments.AsNoTracking()
                    .Where(payment => payment.PaymentDate <= asOf)
                    .Select(payment => new { payment.Id, payment.InvoiceId, payment.OpeningDebtId, payment.Amount })
                    .AsAsyncEnumerable()
                    .WithCancellation(cancellationToken))
                {
                    yield return new ReceivableMoney(payment.Id.Value, payment.InvoiceId, payment.OpeningDebtId?.Value, payment.Amount);
                }

                break;
            case ReceivableMoneyKind.AdvanceUsed:
                await foreach (var used in db.AdvanceApplications.AsNoTracking()
                    .Where(row => row.Date <= asOf)
                    .Select(row => new { row.Id, row.InvoiceId, row.Amount })
                    .AsAsyncEnumerable()
                    .WithCancellation(cancellationToken))
                {
                    yield return new ReceivableMoney(used.Id.Value, used.InvoiceId, null, used.Amount);
                }

                break;
            case ReceivableMoneyKind.Refund:
                await foreach (var refund in db.Refunds.AsNoTracking()
                    .Where(refund => refund.RefundDate <= asOf)
                    .Select(refund => new { refund.Id, refund.InvoiceId, refund.Amount })
                    .AsAsyncEnumerable()
                    .WithCancellation(cancellationToken))
                {
                    yield return new ReceivableMoney(refund.Id.Value, refund.InvoiceId, null, -refund.Amount);
                }

                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(kind), kind, null);
        }
    }

    public async Task<IReadOnlyList<OpeningDebtInfo>> OpeningDebtsAsync(DateOnly asOf, CancellationToken cancellationToken)
    {
        db.Database.SetCommandTimeout(TimeSpan.FromSeconds(60));
        var debts = await db.CustomerOpeningDebts.AsNoTracking().Where(debt => debt.EntryDate <= asOf).ToListAsync(cancellationToken);
        return
        [
            .. debts.Select(debt => new OpeningDebtInfo(
                debt.Id.Value,
                (debt.ReversesDebtId ?? debt.Id).Value,
                debt.CustomerId,
                debt.DueDate ?? debt.DocumentDate,
                debt.Currency,
                debt.Amount)),
        ];
    }

    public async Task<IReadOnlyList<OpeningAdvancesHeld>> OpeningAdvancesAsync(DateOnly asOf, CancellationToken cancellationToken) =>
    [
        .. (await OpeningAdvanceMoney.ListAsync(db, null, asOf, cancellationToken))
            .GroupBy(row => row.Advance.CustomerId)
            .Select(customer => new OpeningAdvancesHeld(customer.Key, customer.Sum(row => row.Left)))
            .Where(customer => customer.Amount != 0m),
    ];

    public async Task<ReceivableTotals> TotalsAsOfAsync(DateOnly asOf, CancellationToken cancellationToken)
    {
        // One balance per invoice or old debt, each document and each payment taken into it as it is read: this figure is asked for all
        // day, beside reports that need the memory. The two are matched here and not in the database: they belong to two modules.
        var balances = new Dictionary<Guid, (DateOnly? Due, decimal Amount)>();
        await foreach (var document in invoices.DebtsAsync(asOf, cancellationToken).WithCancellation(cancellationToken))
        {
            Add(document.InvoiceId, document.Due, document.Amount);
        }

        foreach (var debt in await OpeningDebtsAsync(asOf, cancellationToken))
        {
            Add(debt.DebtId, debt.Due, debt.Amount);
        }

        foreach (var kind in Enum.GetValues<ReceivableMoneyKind>())
        {
            await foreach (var money in MoneyAsync(kind, asOf, cancellationToken).WithCancellation(cancellationToken))
            {
                if ((money.InvoiceId ?? money.OpeningDebtId) is { } owed && balances.TryGetValue(owed, out var balance))
                {
                    balances[owed] = (balance.Due, balance.Amount - money.Amount);
                }
            }
        }

        var open = 0m;
        var overdue = 0m;
        foreach (var (due, amount) in balances.Values)
        {
            // Without a day there is no invoice of that time, only a credit note to it.
            if (due is { } day && amount > 0m)
            {
                open += amount;
                overdue += day < asOf ? amount : 0m;
            }
        }

        return new ReceivableTotals(open, overdue);

        void Add(Guid owed, DateOnly? due, decimal amount)
        {
            var balance = balances.GetValueOrDefault(owed);
            balances[owed] = (balance.Due ?? due, balance.Amount + amount);
        }
    }
}
