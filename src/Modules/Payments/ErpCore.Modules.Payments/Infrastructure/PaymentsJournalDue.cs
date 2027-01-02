using ErpCore.Modules.Ledger.Contracts;
using ErpCore.Modules.Payments.Contracts;
using ErpCore.Modules.Payments.Domain;
using Microsoft.EntityFrameworkCore;

namespace ErpCore.Modules.Payments.Infrastructure;

/// <summary>
/// The payments, refunds, expenses, transfers, owner's money, supplier payments, opening debts to suppliers, advances, uses of an advance on an invoice, opening figures, old debts and old advances of customers the journal should have, each undo as
/// a row of its own. An opening figure of zero books nothing, and neither does cash moved between two tills. <c>created_at</c> is the clock time in all of them; the payment's own date may be days earlier.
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
        var moneyOut = await db.MoneyOut.AsNoTracking()
            .Where(money => (money.Method != PaymentMethods.Cash || money.TargetMethod != PaymentMethods.Cash)
                && money.CreatedAt < before && (from == null || money.CreatedAt >= from))
            .Select(money => new { money.Id, money.CreatedAt, money.Kind, money.Number, Undo = money.ReversesId != null })
            .ToListAsync(cancellationToken);
        var advances = await db.OrderAdvances.AsNoTracking()
            .Where(advance => advance.CreatedAt < before && (from == null || advance.CreatedAt >= from))
            .Select(advance => new { advance.Id, advance.CreatedAt, advance.Kind, Undo = advance.ReversesId != null })
            .ToListAsync(cancellationToken);
        var applications = await db.AdvanceApplications.AsNoTracking()
            .Where(use => use.CreatedAt < before && (from == null || use.CreatedAt >= from))
            .Select(use => new { use.Id, use.CreatedAt, Undo = use.ReversesId != null })
            .ToListAsync(cancellationToken);
        var openings = await db.MoneyOpenings.AsNoTracking()
            .Where(opening => opening.Amount != 0m && opening.CreatedAt < before && (from == null || opening.CreatedAt >= from))
            .Select(opening => new { opening.Id, opening.CreatedAt, Undo = opening.ReversesId != null })
            .ToListAsync(cancellationToken);
        var supplierDebts = await db.SupplierOpeningDebts.AsNoTracking()
            .Where(debt => debt.CreatedAt < before && (from == null || debt.CreatedAt >= from))
            .Select(debt => new { debt.Id, debt.CreatedAt, Undo = debt.ReversesDebtId != null })
            .ToListAsync(cancellationToken);
        var debts = await db.CustomerOpeningDebts.AsNoTracking()
            .Where(debt => debt.CreatedAt < before && (from == null || debt.CreatedAt >= from))
            .Select(debt => new { debt.Id, debt.CreatedAt, debt.OldNumber, Undo = debt.ReversesDebtId != null })
            .ToListAsync(cancellationToken);
        var oldAdvances = await db.CustomerOpeningAdvances.AsNoTracking()
            .Where(advance => advance.CreatedAt < before && (from == null || advance.CreatedAt >= from))
            .Select(advance => new { advance.Id, advance.CreatedAt, advance.OldNumber, Undo = advance.ReversesId != null })
            .ToListAsync(cancellationToken);

        return
        [
            .. payments.Select(row => row.Undo
                ? new JournalDue(typeof(PaymentReversed), LedgerSourceTypes.PaymentReversal, row.Id.Value, row.CreatedAt)
                : new JournalDue(typeof(PaymentRecorded), LedgerSourceTypes.Payment, row.Id.Value, row.CreatedAt)),
            .. refunds.Select(row => row.Undo
                ? new JournalDue(typeof(RefundReversed), LedgerSourceTypes.RefundReversal, row.Id.Value, row.CreatedAt)
                : new JournalDue(typeof(PaymentRefunded), LedgerSourceTypes.Refund, row.Id.Value, row.CreatedAt)),
            .. moneyOut.Select(row => new JournalDue(
                MessageOf(row.Kind, row.Undo),
                MoneyOutBooks.SourceType(row.Kind, row.Undo),
                row.Id.Value,
                row.CreatedAt,
                row.Number)),
            .. advances.Select(row => row.Undo
                ? new JournalDue(typeof(AdvanceReversed), LedgerSourceTypes.AdvanceReversal, row.Id.Value, row.CreatedAt)
                : row.Kind == AdvanceKinds.Refund
                    ? new JournalDue(typeof(AdvanceRefunded), LedgerSourceTypes.AdvanceRefund, row.Id.Value, row.CreatedAt)
                    : new JournalDue(typeof(AdvanceReceived), LedgerSourceTypes.Advance, row.Id.Value, row.CreatedAt)),
            .. applications.Select(row => row.Undo
                ? new JournalDue(typeof(AdvanceApplicationReversed), LedgerSourceTypes.AdvanceUnapply, row.Id.Value, row.CreatedAt)
                : new JournalDue(typeof(AdvanceApplied), LedgerSourceTypes.AdvanceApplication, row.Id.Value, row.CreatedAt)),
            .. openings.Select(row => row.Undo
                ? new JournalDue(typeof(OpeningMoneyReversed), LedgerSourceTypes.OpeningReversal, row.Id.Value, row.CreatedAt)
                : new JournalDue(typeof(OpeningMoneyRecorded), LedgerSourceTypes.Opening, row.Id.Value, row.CreatedAt)),
            .. supplierDebts.Select(row => row.Undo
                ? new JournalDue(typeof(SupplierOpeningDebtReversed), LedgerSourceTypes.OpeningPayableReversal, row.Id.Value, row.CreatedAt)
                : new JournalDue(typeof(SupplierOpeningDebtRecorded), LedgerSourceTypes.OpeningPayable, row.Id.Value, row.CreatedAt)),
            .. debts.Select(row => row.Undo
                ? new JournalDue(typeof(CustomerOpeningDebtReversed), LedgerSourceTypes.OpeningReceivableReversal, row.Id.Value, row.CreatedAt, row.OldNumber)
                : new JournalDue(typeof(CustomerOpeningDebtRecorded), LedgerSourceTypes.OpeningReceivable, row.Id.Value, row.CreatedAt, row.OldNumber)),
            .. oldAdvances.Select(row => row.Undo
                ? new JournalDue(typeof(CustomerOpeningAdvanceReversed), LedgerSourceTypes.OpeningAdvanceReversal, row.Id.Value, row.CreatedAt, row.OldNumber)
                : new JournalDue(typeof(CustomerOpeningAdvanceRecorded), LedgerSourceTypes.OpeningAdvance, row.Id.Value, row.CreatedAt, row.OldNumber)),
        ];
    }

    private static Type MessageOf(string kind, bool undo) => kind switch
    {
        MoneyOutKinds.Expense => undo ? typeof(ExpenseReversed) : typeof(ExpenseRecorded),
        MoneyOutKinds.Supplier => undo ? typeof(SupplierPaymentReversed) : typeof(SupplierPaid),
        MoneyOutKinds.Transfer => undo ? typeof(MoneyTransferReversed) : typeof(MoneyTransferred),
        _ => undo ? typeof(OwnerMoneyReversed) : typeof(OwnerMoneyRecorded),
    };
}
