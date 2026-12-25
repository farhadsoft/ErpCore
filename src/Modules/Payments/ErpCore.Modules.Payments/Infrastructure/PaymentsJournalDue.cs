using ErpCore.Modules.Ledger.Contracts;
using ErpCore.Modules.Payments.Contracts;
using Microsoft.EntityFrameworkCore;

namespace ErpCore.Modules.Payments.Infrastructure;

/// <summary>
/// The payments, refunds and expenses the journal should have, each undo as a row of its own. <c>created_at</c> is the clock time in all
/// of them; the payment's own date may be days earlier. Advances are not answered, because nothing records one yet
/// (the architecture test <c>JournalDueTests</c> fails when that changes).
/// </summary>
internal sealed class PaymentsJournalDue(PaymentsDbContext db) : IJournalDueQuery
{
    public async Task<IReadOnlyList<JournalDue>> DueAsync(DateTimeOffset? from, DateTimeOffset before, CancellationToken cancellationToken)
    {
        // Plan I: bound the read so a runaway query is cancelled, not left holding a connection.
        db.Database.SetCommandTimeout(TimeSpan.FromSeconds(60));
        var payments = await db.Payments.AsNoTracking()
            .Where(payment => payment.CreatedAt < before && (from == null || payment.CreatedAt >= from))
            .Select(payment => new { payment.Id, payment.CreatedAt, Undo = payment.ReversesPaymentId != null })
            .ToListAsync(cancellationToken);
        var refunds = await db.Refunds.AsNoTracking()
            .Where(refund => refund.CreatedAt < before && (from == null || refund.CreatedAt >= from))
            .Select(refund => new { refund.Id, refund.CreatedAt, Undo = refund.ReversesRefundId != null })
            .ToListAsync(cancellationToken);
        var expenses = await db.MoneyOut.AsNoTracking()
            .Where(money => money.CreatedAt < before && (from == null || money.CreatedAt >= from))
            .Select(money => new { money.Id, money.CreatedAt, money.Number, Undo = money.ReversesId != null })
            .ToListAsync(cancellationToken);

        return
        [
            .. payments.Select(row => row.Undo
                ? new JournalDue(typeof(PaymentReversed), LedgerSourceTypes.PaymentReversal, row.Id.Value, row.CreatedAt)
                : new JournalDue(typeof(PaymentRecorded), LedgerSourceTypes.Payment, row.Id.Value, row.CreatedAt)),
            .. refunds.Select(row => row.Undo
                ? new JournalDue(typeof(RefundReversed), LedgerSourceTypes.RefundReversal, row.Id.Value, row.CreatedAt)
                : new JournalDue(typeof(PaymentRefunded), LedgerSourceTypes.Refund, row.Id.Value, row.CreatedAt)),
            .. expenses.Select(row => row.Undo
                ? new JournalDue(typeof(ExpenseReversed), LedgerSourceTypes.ExpenseReversal, row.Id.Value, row.CreatedAt, row.Number)
                : new JournalDue(typeof(ExpenseRecorded), LedgerSourceTypes.Expense, row.Id.Value, row.CreatedAt, row.Number)),
        ];
    }
}
