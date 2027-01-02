using System.Globalization;
using ErpCore.Infrastructure.Authorization;
using ErpCore.Infrastructure.Idempotency;
using ErpCore.Infrastructure.Tenancy;
using ErpCore.Modules.Identity.Contracts;
using ErpCore.Modules.Parties.Contracts;
using ErpCore.Modules.Payments.Application;
using ErpCore.Modules.Payments.Contracts;
using ErpCore.Modules.Payments.Domain;
using ErpCore.Modules.Sales.Contracts;
using ErpCore.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Wolverine.EntityFrameworkCore;

namespace ErpCore.Modules.Payments.Infrastructure;

/// <summary>
/// Records payments and refunds, and takes wrong ones back. One transaction covers the balance check, the row and the outbox envelope: a write that loses the
/// advisory lock re-reads the balance under it, so two concurrent payments cannot both take the last of it, nor two refunds.
/// </summary>
internal sealed class PaymentsService(
    PaymentsDbContext db,
    ITenantContext tenant,
    IClock clock,
    ISalesInvoiceQuery invoices,
    ITenantProfileQuery profiles,
    IClosingDateLock closingDate,
    IReceivableQuery receivables,
    TillReader tills,
    StartDates startDates,
    AdvanceRegister advances,
    IDbContextOutbox<PaymentsDbContext> outbox,
    IIdempotencyRecorder idempotency,
    IDataScope dataScope,
    IEmployeeDirectory employees,
    ITenantAccessResolver access,
    TenantContext caller,
    IPartyQuery parties,
    TillCover cover) : IPaymentsService
{
    private const int MaxReasonLength = 500;

    private const int FirstDayTotalsYear = 2000;

    private const int LastDayTotalsYear = 2100;

    internal static readonly Error TenantRequired = new("payments.tenant_required", "Payments live inside a company.");

    internal static readonly Error ActorRequired = new(
        "payments.actor_required",
        "Recording a payment needs the user who records it; the event carries that user to the ledger.");

    internal static readonly Error DateInvalid = new("payments.date_invalid", "A date is yyyy-MM-dd.");

    internal static readonly Error AmountInvalid = new(
        "payments.amount_invalid",
        "The amount is positive, at most 9999999999999999.99, with at most two decimals.");

    /// <summary>The largest amount a payment, a refund or an expense may have: what a numeric(18,2) column holds.</summary>
    internal const decimal MaxAmount = MoneyAmounts.Max;

    private static readonly Error DateOutOfRange = new(
        "payments.date_invalid",
        $"A day total is of a date from {FirstDayTotalsYear} to {LastDayTotalsYear}.");

    internal static readonly Error PaymentNotFound = new("payments.payment_not_found", "This record was not found.");

    private static readonly Error RefundNotFound = new("payments.refund_not_found", "This record was not found.");

    internal static readonly Error AlreadyReversed = new("payments.already_reversed", "This record is already undone.");

    internal static readonly Error NotReversible = new("payments.not_reversible", "An undo cannot be undone.");

    internal static readonly Error UndoRefundFirst = new(
        "payments.undo_refund_first",
        "Money was given back on this invoice. Undo that first.");

    internal static readonly Error ReasonInvalid = new(
        "payments.reason_invalid",
        "Give a reason of 1 to 500 characters on one line.");

    internal static readonly Error MethodInvalid = new(
        "payments.method_invalid",
        $"The method is one of: {string.Join(", ", PaymentMethods.All)}.");

    private static readonly Error TargetInvalid = new(
        "payments.target_invalid",
        "Name the invoice or the old debt the payment pays, one of the two.");

    private static readonly Error DebtNotFound = new("payments.opening_debt_not_found", "This old debt was not found.");

    private static readonly Error DebtReversed = new("payments.opening_debt_reversed", "This old debt is already reversed.");

    internal static readonly Error OutOfScope = new(DataScopeMiddleware.OutOfScopeCode, "Outside your locations");

    internal const string DateNotToday = "payments.date_not_today";


    public Task<Result<PaymentView>> RecordAsync(PaymentInput input, CancellationToken cancellationToken) =>
        (input.InvoiceId, input.OpeningDebtId) switch
        {
            ({ } invoiceId, null) => RecordOnInvoiceAsync(input, invoiceId, cancellationToken),
            (null, { } debtId) => RecordOnDebtAsync(input, debtId, cancellationToken),
            _ => Task.FromResult(Result.Failure<PaymentView>(TargetInvalid)),
        };

    private async Task<Result<PaymentView>> RecordOnInvoiceAsync(PaymentInput input, Guid invoiceId, CancellationToken cancellationToken)
    {
        var prepared = await PrepareAsync(invoiceId, input.Method, input.Amount, input.WarehouseId, input.EmployeeId, cancellationToken);
        if (prepared.IsFailure)
        {
            return Result.Failure<PaymentView>(prepared.Error!);
        }

        var write = prepared.Value;
        var scope = await dataScope.GetAsync(cancellationToken);
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        // The company row first, before the receivable's key below: a closing waits for this payment, or this payment sees its date.
        var closing = await closingDate.LockAsync(transaction.GetDbTransaction(), cancellationToken);
        // "Today" is the company's (GH #53). A member limited to shops need not send a date: the server writes today (decision 149).
        var today = CompanyTime.Today(clock.UtcNow, write.TimeZone);
        if ((input.PaymentDate ?? (scope.IsRestricted ? today : null)) is not { } date)
        {
            return Result.Failure<PaymentView>(PaymentInput.DateUnreadable);
        }

        if (ClosedPeriod.Refusal(date, closing, "/paymentDate") is { } closed)
        {
            return Result.Failure<PaymentView>(closed);
        }

        if (await startDates.RefusalAsync(input.Method, write.Till, date, "/paymentDate", cancellationToken) is { } early)
        {
            return Result.Failure<PaymentView>(early);
        }

        // Money is recorded when it arrived, not planned.
        if (date > today)
        {
            return Result.Failure<PaymentView>(DateFuture(date, today));
        }

        if (scope.DateRefusal(date, today, DateNotToday, "/paymentDate") is { } backDated)
        {
            return Result.Failure<PaymentView>(backDated);
        }

        await LockAsync(invoiceId, cancellationToken);

        var balance = await receivables.GetAsync(invoiceId, cancellationToken);
        if (balance is null)
        {
            return Result.Failure<PaymentView>(InvoiceNotFound(invoiceId));
        }

        if (input.Amount > balance.Outstanding.Amount)
        {
            return Result.Failure<PaymentView>(new Error(
                "payments.exceeds_outstanding",
                $"The invoice owes {balance.Outstanding.Amount:0.00} and the payment is {input.Amount:0.00}."));
        }

        // Whoever walked in never owes: after an undo the invoice takes all it owes again, or nothing (ERPCO-512).
        if (input.Amount != balance.Outstanding.Amount
            && (await parties.GetAsync(write.CustomerId, cancellationToken))?.RetailWarehouseId is not null)
        {
            return Result.Failure<PaymentView>(new Error(
                "payments.retail_buyer_full_amount_required",
                $"{write.Number} owes {balance.Outstanding.Amount:0.00} and the payment is {input.Amount:0.00}. An invoice for the retail buyer of a shop is paid in full: take the whole amount.",
                Extensions: new Dictionary<string, object?>
                {
                    ["number"] = write.Number,
                    ["owed"] = DecimalText.Amount(balance.Outstanding.Amount),
                }));
        }

        var payment = Payment.Record(
            write.TenantId,
            invoiceId,
            date,
            input.Method,
            input.Amount,
            write.Currency,
            write.Till,
            write.Employee.Id,
            write.Employee.Name,
            clock.UtcNow,
            write.Actor);

        return await SaveAsync(payment, View(payment), cancellationToken);
    }

    /// <summary>A payment of an old debt: no invoice, so no shop to fall back on and nothing to copy from.</summary>
    private async Task<Result<PaymentView>> RecordOnDebtAsync(PaymentInput input, Guid debtId, CancellationToken cancellationToken)
    {
        var accepted = await AcceptWriteAsync(input.Method, input.Amount, cancellationToken);
        if (accepted.IsFailure)
        {
            return Result.Failure<PaymentView>(accepted.Error!);
        }

        var writer = accepted.Value;

        // A debt belongs to no shop, so to a member limited to some locations there is none: the same answer as for an unknown id.
        var rowId = new CustomerOpeningDebtId(debtId);
        var debt = (await dataScope.GetAsync(cancellationToken)).IsRestricted
            ? null
            : await db.CustomerOpeningDebts.AsNoTracking()
                .SingleOrDefaultAsync(row => row.Id == rowId && row.ReversesDebtId == null, cancellationToken);
        if (debt is null)
        {
            return Result.Failure<PaymentView>(DebtNotFound);
        }

        var currency = new Currency(debt.Currency);
        if (currency != writer.BaseCurrency)
        {
            return Result.Failure<PaymentView>(new Error(
                "payments.base_currency_invalid",
                $"The old debt is in {currency} and the company's base currency is {writer.BaseCurrency}."));
        }

        var till = await tills.ResolveAsync(input.Method, input.WarehouseId, documentShop: null, cancellationToken);
        if (till.IsFailure)
        {
            return Result.Failure<PaymentView>(till.Error!);
        }

        // Last before the lock, for the reason PrepareAsync gives.
        var employee = await EmployeeStamp.ResolveAsync(employees, input.EmployeeId, cancellationToken);
        if (employee.IsFailure)
        {
            return Result.Failure<PaymentView>(employee.Error!);
        }

        var names = await parties.GetNamesAsync([debt.CustomerId], cancellationToken);
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var closing = await closingDate.LockAsync(transaction.GetDbTransaction(), cancellationToken);
        if (input.PaymentDate is not { } date)
        {
            return Result.Failure<PaymentView>(PaymentInput.DateUnreadable);
        }

        if (ClosedPeriod.Refusal(date, closing, "/paymentDate") is { } closed)
        {
            return Result.Failure<PaymentView>(closed);
        }

        if (await startDates.RefusalAsync(input.Method, till.Value, date, "/paymentDate", cancellationToken) is { } early)
        {
            return Result.Failure<PaymentView>(early);
        }

        // Cash of a till with no opening figure has no start day, so the debt's own date is checked too. It is the company's start date,
        // which cannot move while the debt stands.
        if (date < debt.EntryDate)
        {
            return Result.Failure<PaymentView>(DateBeforeDebt(debt.EntryDate));
        }

        var today = CompanyTime.Today(clock.UtcNow, writer.TimeZone);
        if (date > today)
        {
            return Result.Failure<PaymentView>(DateFuture(date, today));
        }

        // The key the debt's own reversal takes too.
        await LockAsync(debtId, cancellationToken);
        if (await db.CustomerOpeningDebts.AnyAsync(row => row.ReversesDebtId == rowId, cancellationToken))
        {
            return Result.Failure<PaymentView>(DebtReversed);
        }

        var paid = await db.Payments.Where(row => row.OpeningDebtId == rowId).SumAsync(row => row.Amount, cancellationToken);
        if (input.Amount > debt.Amount - paid)
        {
            return Result.Failure<PaymentView>(new Error(
                "payments.exceeds_outstanding",
                $"The old debt owes {debt.Amount - paid:0.00} and the payment is {input.Amount:0.00}."));
        }

        var payment = Payment.RecordOnDebt(
            writer.TenantId,
            rowId,
            date,
            input.Method,
            input.Amount,
            currency,
            till.Value,
            employee.Value.Id,
            employee.Value.Name,
            clock.UtcNow,
            writer.Actor);

        return await SaveAsync(payment, WithDebt(View(payment), debt, names), cancellationToken);
    }

    private async Task<Result<PaymentView>> SaveAsync(Payment payment, PaymentView view, CancellationToken cancellationToken)
    {
        db.Payments.Add(payment);
        await outbox.PublishAsync(new PaymentRecorded(
            payment.Id.Value,
            payment.TenantId,
            payment.InvoiceId,
            payment.PaymentDate,
            payment.Method,
            new Money(payment.Amount, new Currency(payment.Currency)),
            payment.CreatedBy,
            payment.OpeningDebtId?.Value));

        return await CommitAsync(view, cancellationToken);
    }

    public async Task<Result<PaymentView>> RecordRefundAsync(RefundInput input, CancellationToken cancellationToken)
    {
        var prepared = await PrepareAsync(input.InvoiceId, input.Method, input.Amount, input.WarehouseId, input.EmployeeId, cancellationToken);
        if (prepared.IsFailure)
        {
            return Result.Failure<PaymentView>(prepared.Error!);
        }

        var write = prepared.Value;
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        // The company row first, as for a payment; the date it is checked with is known only after the balance is read.
        var closing = await closingDate.LockAsync(transaction.GetDbTransaction(), cancellationToken);

        // Cash counts the money of the invoice's customer order too, whose lock comes before the invoice's.
        var orders = input.Method == PaymentMethods.Cash
            ? await InvoiceCash.LockOrdersAsync(db, input.InvoiceId, cancellationToken)
            : [];
        await LockAsync(input.InvoiceId, cancellationToken);

        // The money and the dates both come from this read. A credit note committed while the lock was awaited would otherwise count in
        // the one and not in the other.
        var balance = await receivables.GetAsync(input.InvoiceId, cancellationToken);
        if (balance is null)
        {
            return Result.Failure<PaymentView>(InvoiceNotFound(input.InvoiceId));
        }

        var scope = await dataScope.GetAsync(cancellationToken);
        var date = RefundDate(input, balance.LatestDocumentDate, CompanyTime.Today(clock.UtcNow, write.TimeZone), scope);
        if (date.IsFailure)
        {
            return Result.Failure<PaymentView>(date.Error!);
        }

        if (ClosedPeriod.Refusal(date.Value, closing, input.RefundDate is null ? null : "/refundDate") is { } closed)
        {
            return Result.Failure<PaymentView>(closed);
        }

        if (await startDates.RefusalAsync(input.Method, write.Till, date.Value, input.RefundDate is null ? null : "/refundDate", cancellationToken) is { } early)
        {
            return Result.Failure<PaymentView>(early);
        }

        if (input.Amount > balance.Refundable.Amount)
        {
            return Result.Failure<PaymentView>(new Error(
                "payments.exceeds_overpaid",
                $"At most {balance.Refundable.Amount:0.00} can be given back and the refund is {input.Amount:0.00}."));
        }

        // Money that came by card or bank and leaves a till as cash needs whoever may undo payments (decision 159).
        if (input.Method == PaymentMethods.Cash)
        {
            var left = await InvoiceCash.LeftAsync(db, input.InvoiceId, orders, cancellationToken);
            if (input.Amount > left && !await AuthorizationSetup.HasPermissionAsync(access, caller, PaymentsPermissions.Reverse, cancellationToken))
            {
                var told = await AuthorizationSetup.HasPermissionAsync(access, caller, PaymentsPermissions.Read, cancellationToken);
                return Result.Failure<PaymentView>(InvoiceCash.AboveTaken("invoice", told ? left : null, write.Currency.Code));
            }
        }

        if (await cover.RefusalAsync(input.Method, write.Till, input.Amount, write.Currency.Code, cancellationToken) is { } uncovered)
        {
            return Result.Failure<PaymentView>(uncovered);
        }

        var refund = Refund.Record(
            write.TenantId,
            input.InvoiceId,
            date.Value,
            input.Method,
            input.Amount,
            write.Currency,
            write.Till,
            write.Employee.Id,
            write.Employee.Name,
            clock.UtcNow,
            write.Actor);

        db.Refunds.Add(refund);
        await outbox.PublishAsync(new PaymentRefunded(
            refund.Id.Value,
            write.TenantId,
            input.InvoiceId,
            date.Value,
            input.Method,
            new Money(input.Amount, write.Currency),
            write.Actor));

        return await CommitAsync(View(refund), cancellationToken);
    }

    public async Task<Result<PaymentView>> ReverseAsync(ReversalInput input, CancellationToken cancellationToken)
    {
        var accepted = Accept(tenant, input);
        if (accepted.IsFailure)
        {
            return Result.Failure<PaymentView>(accepted.Error!);
        }

        var undo = accepted.Value;

        // A payment row never changes, so what is read here is still true under the lock.
        var id = new PaymentId(input.Id);
        var original = await db.Payments.AsNoTracking().FirstOrDefaultAsync(payment => payment.Id == id, cancellationToken);
        if (original is null || !await SeesPaymentAsync(original, cancellationToken))
        {
            return Result.Failure<PaymentView>(PaymentNotFound);
        }

        // The undo changes the total of the till the money went through, which need not be the invoice's shop.
        if (original.WarehouseId is { } till && !await SeesAsync(till, cancellationToken))
        {
            return Result.Failure<PaymentView>(OutOfScope);
        }

        if (original.ReversesPaymentId is not null)
        {
            return Result.Failure<PaymentView>(NotReversible);
        }

        if (await UndoDateRefusalAsync(undo.Date, original.PaymentDate, cancellationToken) is { } refused)
        {
            return Result.Failure<PaymentView>(refused);
        }

        // Read before the transaction: the names come over the Parties module's own connection.
        var debt = original.OpeningDebtId is { } debtId
            ? await db.CustomerOpeningDebts.AsNoTracking().SingleAsync(row => row.Id == debtId, cancellationToken)
            : null;
        var names = debt is null ? null : await parties.GetNamesAsync([debt.CustomerId], cancellationToken);

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        // The company row first, as for a payment.
        var closing = await closingDate.LockAsync(transaction.GetDbTransaction(), cancellationToken);
        if (ClosedPeriod.Refusal(undo.Date, closing, "/date") is { } closed)
        {
            return Result.Failure<PaymentView>(closed);
        }

        if (original.InvoiceId is { } invoiceId)
        {
            if (await InvoiceUndoRefusalAsync(original, invoiceId, undo.Date, cancellationToken) is { } covered)
            {
                return Result.Failure<PaymentView>(covered);
            }
        }
        else
        {
            // Nothing is given back on an old debt, so only the second undo is refused.
            await LockAsync(original.OpeningDebtId!.Value.Value, cancellationToken);
            if (await db.Payments.AnyAsync(payment => payment.ReversesPaymentId == id, cancellationToken))
            {
                return Result.Failure<PaymentView>(AlreadyReversed);
            }
        }

        var reversal = original.Reverse(undo.Date, undo.Reason, clock.UtcNow, undo.Actor);
        db.Payments.Add(reversal);
        await outbox.PublishAsync(new PaymentReversed(
            reversal.Id.Value,
            undo.TenantId,
            original.Id.Value,
            original.InvoiceId,
            undo.Date,
            original.Method,
            new Money(original.Amount, new Currency(original.Currency)),
            undo.Actor,
            original.OpeningDebtId?.Value));

        return await CommitAsync(debt is null ? View(reversal) : WithDebt(View(reversal), debt, names!), cancellationToken);
    }

    /// <summary>Takes the locks of an invoice payment's undo and says why it is refused, or null.</summary>
    private async Task<Error?> InvoiceUndoRefusalAsync(Payment original, Guid invoiceId, DateOnly date, CancellationToken cancellationToken)
    {
        // Cash undone here can leave less to give back on another invoice of the same order, so a refund there waits too.
        if (original.Method == PaymentMethods.Cash)
        {
            await InvoiceCash.LockOrdersAsync(db, invoiceId, cancellationToken);
        }

        await LockAsync(invoiceId, cancellationToken);

        if (await db.Payments.AnyAsync(payment => payment.ReversesPaymentId == original.Id, cancellationToken))
        {
            return AlreadyReversed;
        }

        // Until its undo's date a refund still counts. A payment gone before that would leave a past report with money given back that
        // nobody had paid.
        var lastRefundUndo = await db.Refunds.AsNoTracking()
            .Where(refund => refund.InvoiceId == invoiceId && refund.ReversesRefundId != null)
            .MaxAsync(refund => (DateOnly?)refund.RefundDate, cancellationToken);
        if (date < lastRefundUndo)
        {
            return new Error("payments.reverse_date_early", "The date cannot be before the last undo of a refund of this invoice.");
        }

        var balance = await receivables.GetAsync(invoiceId, cancellationToken);
        if (balance is null)
        {
            return InvoiceNotFound(invoiceId);
        }

        var givenBack = await db.Refunds.AsNoTracking()
            .Where(refund => refund.InvoiceId == invoiceId)
            .SumAsync(refund => refund.Amount, cancellationToken);

        // Undone pairs add up to zero, so what was paid before refunds, less this payment, is what the other payments still hold.
        var otherPayments = balance.Paid.Amount + givenBack - original.Amount;
        return RefundsStayCovered(givenBack, otherPayments, balance.Credited.Amount, balance.Gross.Amount) ? null : UndoRefundFirst;
    }

    public async Task<Result<PaymentView>> ReverseRefundAsync(ReversalInput input, CancellationToken cancellationToken)
    {
        var accepted = Accept(tenant, input);
        if (accepted.IsFailure)
        {
            return Result.Failure<PaymentView>(accepted.Error!);
        }

        var undo = accepted.Value;

        // A refund row never changes, so what is read here is still true under the lock.
        var id = new RefundId(input.Id);
        var original = await db.Refunds.AsNoTracking().FirstOrDefaultAsync(refund => refund.Id == id, cancellationToken);
        if (original is null || !await SeesInvoiceAsync(original.InvoiceId, cancellationToken))
        {
            return Result.Failure<PaymentView>(RefundNotFound);
        }

        // The undo changes the total of the till the money went through, which need not be the invoice's shop.
        if (original.WarehouseId is { } till && !await SeesAsync(till, cancellationToken))
        {
            return Result.Failure<PaymentView>(OutOfScope);
        }

        if (original.ReversesRefundId is not null)
        {
            return Result.Failure<PaymentView>(NotReversible);
        }

        if (await UndoDateRefusalAsync(undo.Date, original.RefundDate, cancellationToken) is { } refused)
        {
            return Result.Failure<PaymentView>(refused);
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        // The company row first, as for a payment.
        var closing = await closingDate.LockAsync(transaction.GetDbTransaction(), cancellationToken);
        if (ClosedPeriod.Refusal(undo.Date, closing, "/date") is { } closed)
        {
            return Result.Failure<PaymentView>(closed);
        }

        await LockAsync(original.InvoiceId, cancellationToken);

        if (await db.Refunds.AnyAsync(refund => refund.ReversesRefundId == id, cancellationToken))
        {
            return Result.Failure<PaymentView>(AlreadyReversed);
        }

        // The balance has no say: taking a refund back only raises what was paid.
        var reversal = original.Reverse(undo.Date, undo.Reason, clock.UtcNow, undo.Actor);
        db.Refunds.Add(reversal);
        await outbox.PublishAsync(new RefundReversed(
            reversal.Id.Value,
            undo.TenantId,
            original.Id.Value,
            original.InvoiceId,
            undo.Date,
            original.Method,
            new Money(original.Amount, new Currency(original.Currency)),
            undo.Actor));

        return await CommitAsync(View(reversal), cancellationToken);
    }

    public async Task<Result<IReadOnlyList<PaymentView>>> ListAsync(
        Guid? invoiceId,
        CancellationToken cancellationToken,
        DateOnly? from = null,
        DateOnly? to = null,
        Guid? openingDebtId = null,
        string? method = null)
    {
        if (MethodFilter.Refusal(method, PaymentMethods.All) is { } refused)
        {
            return Result.Failure<IReadOnlyList<PaymentView>>(refused);
        }

        var (payments, refunds) = Asked(invoiceId, from, to, openingDebtId, method);

        // Joined to the whole table and not to the filtered rows: an undo dated outside the period still marks its row.
        var recorded = await payments.ToListAsync(cancellationToken);
        var undone = await payments
            .Join(
                db.Payments.AsNoTracking(),
                payment => (PaymentId?)payment.Id,
                reversal => reversal.ReversesPaymentId,
                (payment, reversal) => new { payment.Id, ReversedBy = reversal.Id })
            .ToDictionaryAsync(pair => pair.Id, pair => pair.ReversedBy.Value, cancellationToken);
        var givenBack = await refunds.ToListAsync(cancellationToken);
        var undoneRefunds = await refunds
            .Join(
                db.Refunds.AsNoTracking(),
                refund => (RefundId?)refund.Id,
                reversal => reversal.ReversesRefundId,
                (refund, reversal) => new { refund.Id, ReversedBy = reversal.Id })
            .ToDictionaryAsync(pair => pair.Id, pair => pair.ReversedBy.Value, cancellationToken);

        var rows = recorded
            .Select(payment => View(payment) with { ReversedById = undone.TryGetValue(payment.Id, out var by) ? by : null })
            .Concat(givenBack.Select(refund => View(refund) with { ReversedById = undoneRefunds.TryGetValue(refund.Id, out var by) ? by : null }));

        // A payment or refund belongs to the shop of its invoice, and a payment of an old debt to the shop of its till. This list is not
        // paged, so filtering what was read filters what is counted; ListPageAsync filters before it cuts.
        var scope = await dataScope.GetAsync(cancellationToken);
        if (scope.IsRestricted)
        {
            var own = await invoices.InWarehousesAsync(
                [.. recorded.Select(payment => payment.InvoiceId).OfType<Guid>().Concat(givenBack.Select(refund => refund.InvoiceId)).Distinct()],
                scope.WarehouseIds,
                cancellationToken);
            rows = rows.Where(row => row.InvoiceId is { } invoice
                ? own.Contains(invoice)
                : row.WarehouseId is { } shop && scope.Allows(shop));
        }

        // Asked for one invoice or old debt, the list holds its money only: an order's money belongs to neither.
        if (invoiceId is null && openingDebtId is null)
        {
            rows = rows.Concat(await advances.ListAsync(from, to, method, scope, cancellationToken));
        }

        return Result.Success(await NamedAsync(
            [.. rows.OrderByDescending(row => row.PaymentDate).ThenByDescending(row => row.CreatedAt)],
            cancellationToken));
    }

    public async Task<Result<PaymentPage>> ListPageAsync(
        int size,
        PaymentCursor? after,
        CancellationToken cancellationToken,
        Guid? invoiceId = null,
        DateOnly? from = null,
        DateOnly? to = null,
        Guid? openingDebtId = null,
        string? method = null)
    {
        if (MethodFilter.Refusal(method, PaymentMethods.All) is { } refused)
        {
            return Result.Failure<PaymentPage>(refused);
        }

        var (payments, refunds) = Asked(invoiceId, from, to, openingDebtId, method);
        var scope = await dataScope.GetAsync(cancellationToken);
        var wanted = size + 1;

        // A member limited to shops sees only some of what is read, and the shop of an invoice is Sales' to say: read on until the page
        // and the row that proves there is another one are full. One more row of each kind is enough for the merge below.
        var chunk = scope.IsRestricted ? Math.Max(wanted, ScopedChunk) : wanted;
        var paid = await FirstAsync(
            (cursor, take) => PaymentsBehindAsync(payments, cursor, take, cancellationToken),
            read => InScopeAsync(read, payment => payment.InvoiceId, payment => payment.WarehouseId, scope, cancellationToken),
            payment => new PaymentCursor(payment.PaymentDate, payment.CreatedAt, payment.Id.Value),
            after,
            wanted,
            chunk);
        var givenBack = await FirstAsync(
            (cursor, take) => RefundsBehindAsync(refunds, cursor, take, cancellationToken),
            read => InScopeAsync(read, refund => refund.InvoiceId, refund => refund.WarehouseId, scope, cancellationToken),
            refund => new PaymentCursor(refund.RefundDate, refund.CreatedAt, refund.Id.Value),
            after,
            wanted,
            chunk);
        IReadOnlyList<PaymentView> ofOrders = invoiceId is null && openingDebtId is null
            ? await advances.PageAsync(from, to, method, scope, after, wanted, cancellationToken)
            : [];

        var found = paid.Select(View)
            .Concat(givenBack.Select(View))
            .Concat(ofOrders)
            .OrderByDescending(row => row.PaymentDate)
            .ThenByDescending(row => row.CreatedAt)
            .ThenByDescending(row => row.Id)
            .Take(wanted)
            .ToList();
        var rows = found.Take(size).ToList();
        var next = found.Count > size ? new PaymentCursor(rows[^1].PaymentDate, rows[^1].CreatedAt, rows[^1].Id) : null;
        return Result.Success(new PaymentPage(await NamedAsync(await MarkedAsync(rows, cancellationToken), cancellationToken), next));
    }

    public async Task<Result<MethodTotals>> TotalsAsync(
        CancellationToken cancellationToken,
        Guid? invoiceId = null,
        DateOnly? from = null,
        DateOnly? to = null,
        Guid? openingDebtId = null,
        string? method = null)
    {
        if (MethodFilter.Refusal(method, PaymentMethods.All) is { } refused)
        {
            return Result.Failure<MethodTotals>(refused);
        }

        if (await profiles.GetCurrentAsync(cancellationToken) is not { } profile)
        {
            return Result.Failure<MethodTotals>(TenantRequired);
        }

        var (payments, refunds) = Asked(invoiceId, from, to, openingDebtId, method);
        var scope = await dataScope.GetAsync(cancellationToken);

        // Money given back is stored as a positive amount, and its undo as a negative one: both change sign here, as in the list.
        var money = payments
            .Select(payment => new { payment.InvoiceId, payment.WarehouseId, payment.Method, payment.Amount })
            .Concat(refunds.Select(refund => new { InvoiceId = (Guid?)refund.InvoiceId, refund.WarehouseId, refund.Method, Amount = -refund.Amount }));
        List<MethodTotal> parts;
        if (scope.IsRestricted)
        {
            // Whose shop an invoice is, is Sales' to say, so a limited member's money is added up per invoice and till first.
            var perInvoice = await money
                .GroupBy(row => new { row.InvoiceId, row.WarehouseId, row.Method })
                .Select(group => new { group.Key.InvoiceId, group.Key.WarehouseId, group.Key.Method, Count = group.Count(), Amount = group.Sum(row => row.Amount) })
                .ToListAsync(cancellationToken);
            var own = await InScopeAsync(perInvoice, row => row.InvoiceId, row => row.WarehouseId, scope, cancellationToken);
            parts = [.. own.Select(row => new MethodTotal(row.Method, row.Count, row.Amount))];
        }
        else
        {
            var perMethod = await money
                .GroupBy(row => row.Method)
                .Select(group => new { Method = group.Key, Count = group.Count(), Amount = group.Sum(row => row.Amount) })
                .ToListAsync(cancellationToken);
            parts = [.. perMethod.Select(row => new MethodTotal(row.Method, row.Count, row.Amount))];
        }

        // As in the list: an order's money belongs to no invoice and no old debt.
        if (invoiceId is null && openingDebtId is null)
        {
            parts.AddRange(await advances.TotalsAsync(from, to, method, scope, cancellationToken));
        }

        return Result.Success(MethodTotals.Of(profile.BaseCurrency.Code, PaymentMethods.All, parts));
    }

    /// <summary>How many rows a member limited to shops is read at a time.</summary>
    private const int ScopedChunk = 500;

    /// <summary>The payments and the refunds the filters of the list ask for, before the member's shops are applied.</summary>
    private (IQueryable<Payment> Payments, IQueryable<Refund> Refunds) Asked(
        Guid? invoiceId, DateOnly? from, DateOnly? to, Guid? openingDebtId, string? method)
    {
        var payments = db.Payments.AsNoTracking();
        var refunds = db.Refunds.AsNoTracking();
        if (openingDebtId is { } debtId)
        {
            var debt = new CustomerOpeningDebtId(debtId);
            payments = payments.Where(payment => payment.OpeningDebtId == debt);
            refunds = refunds.Where(refund => false);
        }

        if (invoiceId is { } id)
        {
            payments = payments.Where(payment => payment.InvoiceId == id);
            refunds = refunds.Where(refund => refund.InvoiceId == id);
        }

        if (from is { } start)
        {
            payments = payments.Where(payment => payment.PaymentDate >= start);
            refunds = refunds.Where(refund => refund.RefundDate >= start);
        }

        if (to is { } end)
        {
            payments = payments.Where(payment => payment.PaymentDate <= end);
            refunds = refunds.Where(refund => refund.RefundDate <= end);
        }

        if (method is not null)
        {
            payments = payments.Where(payment => payment.Method == method);
            refunds = refunds.Where(refund => refund.Method == method);
        }

        return (payments, refunds);
    }

    /// <summary>The first <paramref name="wanted"/> rows behind <paramref name="after"/> that the member may see, or all there are.</summary>
    private static async Task<List<T>> FirstAsync<T>(
        Func<PaymentCursor?, int, Task<List<T>>> behind,
        Func<List<T>, Task<List<T>>> seen,
        Func<T, PaymentCursor> place,
        PaymentCursor? after,
        int wanted,
        int chunk)
    {
        var found = new List<T>();
        while (found.Count < wanted)
        {
            var read = await behind(after, chunk);
            found.AddRange(await seen(read));
            if (read.Count < chunk)
            {
                break;
            }

            after = place(read[^1]);
        }

        return [.. found.Take(wanted)];
    }

    private static async Task<List<Payment>> PaymentsBehindAsync(
        IQueryable<Payment> payments,
        PaymentCursor? after,
        int take,
        CancellationToken cancellationToken)
    {
        // Rows entered in the same moment as the last one shown are told apart by their id here, not in the query.
        var tied = new List<Payment>();
        if (after is not null)
        {
            tied = [.. (await payments.Where(payment => payment.PaymentDate == after.Date && payment.CreatedAt == after.CreatedAt).ToListAsync(cancellationToken))
                .Where(payment => payment.Id.Value.CompareTo(after.Id) < 0)
                .OrderByDescending(payment => payment.Id.Value)
                .Take(take)];
            payments = payments.Where(payment => payment.PaymentDate <= after.Date && (payment.PaymentDate < after.Date || payment.CreatedAt < after.CreatedAt));
        }

        tied.AddRange(await payments
            .OrderByDescending(payment => payment.PaymentDate)
            .ThenByDescending(payment => payment.CreatedAt)
            .ThenByDescending(payment => payment.Id)
            .Take(take - tied.Count)
            .ToListAsync(cancellationToken));
        return tied;
    }

    private static async Task<List<Refund>> RefundsBehindAsync(
        IQueryable<Refund> refunds,
        PaymentCursor? after,
        int take,
        CancellationToken cancellationToken)
    {
        var tied = new List<Refund>();
        if (after is not null)
        {
            tied = [.. (await refunds.Where(refund => refund.RefundDate == after.Date && refund.CreatedAt == after.CreatedAt).ToListAsync(cancellationToken))
                .Where(refund => refund.Id.Value.CompareTo(after.Id) < 0)
                .OrderByDescending(refund => refund.Id.Value)
                .Take(take)];
            refunds = refunds.Where(refund => refund.RefundDate <= after.Date && (refund.RefundDate < after.Date || refund.CreatedAt < after.CreatedAt));
        }

        tied.AddRange(await refunds
            .OrderByDescending(refund => refund.RefundDate)
            .ThenByDescending(refund => refund.CreatedAt)
            .ThenByDescending(refund => refund.Id)
            .Take(take - tied.Count)
            .ToListAsync(cancellationToken));
        return tied;
    }

    /// <summary>The rows of the member's shops: by the invoice, and for a payment of an old debt, which has none, by the till.</summary>
    private async Task<List<T>> InScopeAsync<T>(
        List<T> rows,
        Func<T, Guid?> invoiceOf,
        Func<T, Guid?> tillOf,
        DataScope scope,
        CancellationToken cancellationToken)
    {
        if (!scope.IsRestricted)
        {
            return rows;
        }

        var own = await invoices.InWarehousesAsync(
            [.. rows.Select(invoiceOf).OfType<Guid>().Distinct()],
            scope.WarehouseIds,
            cancellationToken);
        return [.. rows.Where(row => invoiceOf(row) is { } invoice ? own.Contains(invoice) : tillOf(row) is { } shop && scope.Allows(shop))];
    }

    /// <summary>Puts on each row of a page the undo that took it back, whatever page or period that one is on.</summary>
    private async Task<IReadOnlyList<PaymentView>> MarkedAsync(List<PaymentView> rows, CancellationToken cancellationToken)
    {
        var paid = rows.Where(row => row.Kind == PaymentKinds.Payment).Select(row => (PaymentId?)new PaymentId(row.Id)).ToList();
        var givenBack = rows.Where(row => row.Kind == PaymentKinds.Refund).Select(row => (RefundId?)new RefundId(row.Id)).ToList();
        var ofOrders = rows.Where(row => row.Kind is PaymentKinds.Advance or PaymentKinds.AdvanceRefund).Select(row => (OrderAdvanceId?)new OrderAdvanceId(row.Id)).ToList();

        var undone = new Dictionary<Guid, Guid>();
        foreach (var pair in await db.Payments.AsNoTracking()
            .Where(undo => paid.Contains(undo.ReversesPaymentId))
            .Select(undo => new { undo.ReversesPaymentId, undo.Id })
            .ToListAsync(cancellationToken))
        {
            undone[pair.ReversesPaymentId!.Value.Value] = pair.Id.Value;
        }

        foreach (var pair in await db.Refunds.AsNoTracking()
            .Where(undo => givenBack.Contains(undo.ReversesRefundId))
            .Select(undo => new { undo.ReversesRefundId, undo.Id })
            .ToListAsync(cancellationToken))
        {
            undone[pair.ReversesRefundId!.Value.Value] = pair.Id.Value;
        }

        foreach (var pair in await db.OrderAdvances.AsNoTracking()
            .Where(undo => ofOrders.Contains(undo.ReversesId))
            .Select(undo => new { undo.ReversesId, undo.Id })
            .ToListAsync(cancellationToken))
        {
            undone[pair.ReversesId!.Value.Value] = pair.Id.Value;
        }

        return [.. rows.Select(row => undone.TryGetValue(row.Id, out var by) ? row with { ReversedById = by } : row)];
    }

    public async Task<Result<DayTotals>> DayTotalsAsync(string? date, Guid? warehouseId, CancellationToken cancellationToken)
    {
        if (await profiles.GetCurrentAsync(cancellationToken) is not { } profile)
        {
            return Result.Failure<DayTotals>(TenantRequired);
        }

        // A member limited to some shops names one of their own: the money of the other tills is not theirs to read.
        var scope = await dataScope.GetAsync(cancellationToken);
        if (scope.IsRestricted && !(warehouseId is { } own && scope.Allows(own)))
        {
            return Result.Failure<DayTotals>(OutOfScope);
        }

        var asked = AskedDay(date, profile, clock.UtcNow);
        if (asked.IsFailure)
        {
            return Result.Failure<DayTotals>(asked.Error!);
        }

        var day = asked.Value;

        var payments = db.Payments.AsNoTracking();
        var refunds = db.Refunds.AsNoTracking();
        if (warehouseId is { } till)
        {
            payments = payments.Where(payment => payment.WarehouseId == till);
            refunds = refunds.Where(refund => refund.WarehouseId == till);
        }

        var paid = await payments.Where(payment => payment.PaymentDate == day).ToListAsync(cancellationToken);
        var givenBack = await refunds.Where(refund => refund.RefundDate == day).ToListAsync(cancellationToken);

        // Entered during the company's day, dated another one.
        var start = CompanyTime.StartOfDayUtc(day, profile.TimeZone);
        var end = CompanyTime.StartOfDayUtc(day.AddDays(1), profile.TimeZone);
        var paidOther = await payments
            .Where(payment => payment.CreatedAt >= start && payment.CreatedAt < end && payment.PaymentDate != day)
            .ToListAsync(cancellationToken);
        var givenBackOther = await refunds
            .Where(refund => refund.CreatedAt >= start && refund.CreatedAt < end && refund.RefundDate != day)
            .ToListAsync(cancellationToken);

        return Result.Success(DayTotals.Of(
            day,
            profile.BaseCurrency.Code,
            await NamedAsync(NewestFirst(paid, givenBack, await advances.OfDayAsync(day, warehouseId, scope, cancellationToken)), cancellationToken),
            await NamedAsync(
                NewestFirst(paidOther, givenBackOther, await advances.EnteredForOtherDaysAsync(day, start, end, warehouseId, scope, cancellationToken)),
                cancellationToken),
            await advances.UsedOnAsync(day, warehouseId, cancellationToken),
            await advances.OpeningUsedOnAsync(day, warehouseId, scope, cancellationToken)));
    }

    public async Task<Result<HeldMoney>> HeldAsync(string? date, CancellationToken cancellationToken)
    {
        if (await profiles.GetCurrentAsync(cancellationToken) is not { } profile)
        {
            return Result.Failure<HeldMoney>(TenantRequired);
        }

        var asked = AskedDay(date, profile, clock.UtcNow);
        if (asked.IsFailure)
        {
            return Result.Failure<HeldMoney>(asked.Error!);
        }

        var scope = await dataScope.GetAsync(cancellationToken);
        return Result.Success(new HeldMoney(
            asked.Value,
            profile.BaseCurrency.Code,
            await advances.HeldAsync(asked.Value, scope, cancellationToken),
            await advances.OpeningHeldAsync(asked.Value, scope, cancellationToken)));
    }

    /// <summary>The date a day's figures are asked for: the company's today when none is named. The bound also keeps the day after from running past the calendar.</summary>
    internal static Result<DateOnly> AskedDay(string? date, TenantProfile profile, DateTimeOffset now)
    {
        var day = CompanyTime.Today(now, profile.TimeZone);
        if (date is not null && !TryParseDate(date, out day))
        {
            return Result.Failure<DateOnly>(DateInvalid);
        }

        return day.Year is < FirstDayTotalsYear or > LastDayTotalsYear
            ? Result.Failure<DateOnly>(DateOutOfRange)
            : Result.Success(day);
    }

    public async Task<Result<ReceivableInfo>> ReceivableAsync(Guid invoiceId, CancellationToken cancellationToken)
    {
        var invoice = await invoices.GetAsync(invoiceId, cancellationToken);
        var balance = invoice is not null && await SeesAsync(invoice.WarehouseId, cancellationToken)
            ? await receivables.GetAsync(invoiceId, cancellationToken)
            : null;
        return balance is null
            ? Result.Failure<ReceivableInfo>(InvoiceNotFound(invoiceId))
            : Result.Success(balance);
    }

    /// <summary>What every undo checks alike before it reads the row: who undoes, a readable date and a reason on one line.</summary>
    internal static Result<UndoRequest> Accept(ITenantContext tenant, ReversalInput input)
    {
        if (tenant.Current is not { } tenantId)
        {
            return Result.Failure<UndoRequest>(TenantRequired);
        }

        if (tenant.UserId is not { } actor)
        {
            return Result.Failure<UndoRequest>(ActorRequired);
        }

        if (!TryParseDate(input.Date, out var date))
        {
            return Result.Failure<UndoRequest>(DateInvalid);
        }

        return Reason(input.Reason) is { } reason
            ? Result.Success(new UndoRequest(tenantId, actor, date, reason))
            : Result.Failure<UndoRequest>(ReasonInvalid);
    }

    /// <summary>The reason a row keeps, trimmed, or null when it is not 1 to 500 characters on one line.</summary>
    internal static string? Reason(string? text)
    {
        var reason = text?.Trim() ?? string.Empty;
        return reason.Length is < 1 or > MaxReasonLength || reason.Any(char.IsControl) ? null : reason;
    }

    /// <summary>Why an undo may not carry its date, or null; "today" is the company's. The closed period is checked under its lock.</summary>
    private async Task<Error?> UndoDateRefusalAsync(DateOnly date, DateOnly recordedOn, CancellationToken cancellationToken)
    {
        var profile = await profiles.GetCurrentAsync(cancellationToken);
        return profile is null
            ? TenantRequired
            : ReversalDateError(date, recordedOn, CompanyTime.Today(clock.UtcNow, profile.TimeZone), await dataScope.GetAsync(cancellationToken));
    }

    /// <summary>True for an amount a payment, a refund and an expense accept: positive, at most two decimals, not above what a row can hold.</summary>
    internal static bool IsAmount(decimal amount) => MoneyAmounts.IsAmount(amount);

    /// <summary>What every payment and refund checks first, whatever it pays: who writes and the shape of the amount and method.</summary>
    private async Task<Result<Writer>> AcceptWriteAsync(string method, decimal amount, CancellationToken cancellationToken)
    {
        if (tenant.Current is not { } tenantId)
        {
            return Result.Failure<Writer>(TenantRequired);
        }

        if (tenant.UserId is not { } actor)
        {
            return Result.Failure<Writer>(ActorRequired);
        }

        var profile = await profiles.GetCurrentAsync(cancellationToken);
        if (profile is null)
        {
            return Result.Failure<Writer>(TenantRequired);
        }

        if (!IsAmount(amount))
        {
            return Result.Failure<Writer>(AmountInvalid);
        }

        return PaymentMethods.All.Contains(method)
            ? Result.Success(new Writer(tenantId, actor, profile.BaseCurrency, profile.TimeZone))
            : Result.Failure<Writer>(MethodInvalid);
    }

    /// <summary>
    /// What a payment and a refund check alike before the lock: who writes, the shape of the amount and method, the invoice, its
    /// currency, the till and the employee. A posted invoice's currency and warehouse cannot change, so nothing here goes stale while
    /// the lock is awaited.
    /// </summary>
    private async Task<Result<MoneyWrite>> PrepareAsync(
        Guid invoiceId,
        string method,
        decimal amount,
        Guid? namedTill,
        Guid? namedEmployee,
        CancellationToken cancellationToken)
    {
        var accepted = await AcceptWriteAsync(method, amount, cancellationToken);
        if (accepted.IsFailure)
        {
            return Result.Failure<MoneyWrite>(accepted.Error!);
        }

        var writer = accepted.Value;

        // Another shop's invoice does not exist to a member limited to some locations: the same answer as no invoice (GH #620).
        var invoice = await invoices.GetAsync(invoiceId, cancellationToken);
        if (invoice is null || !await SeesAsync(invoice.WarehouseId, cancellationToken))
        {
            return Result.Failure<MoneyWrite>(InvoiceNotFound(invoiceId));
        }

        if (invoice.Gross.Currency != writer.BaseCurrency)
        {
            return Result.Failure<MoneyWrite>(new Error(
                "payments.base_currency_invalid",
                $"The invoice is in {invoice.Gross.Currency} and the company's base currency is {writer.BaseCurrency}."));
        }

        var till = await tills.ResolveAsync(method, namedTill, invoice.WarehouseId, cancellationToken);
        if (till.IsFailure)
        {
            return Result.Failure<MoneyWrite>(till.Error!);
        }

        // The money goes into or out of the till's shop, so that shop has to be the member's as well.
        if (till.Value is { } shop && !await SeesAsync(shop, cancellationToken))
        {
            return Result.Failure<MoneyWrite>(OutOfScope);
        }

        // Last, because a first use writes the user's own employee on Identity's connection: a request refused above leaves no trace.
        var employee = await EmployeeStamp.ResolveAsync(employees, namedEmployee, cancellationToken);
        return employee.IsFailure
            ? Result.Failure<MoneyWrite>(employee.Error!)
            : Result.Success(new MoneyWrite(writer.TenantId, writer.Actor, invoice.Gross.Currency, invoice.CustomerId, invoice.Number, writer.TimeZone, till.Value, employee.Value));
    }

    /// <summary>The date a refund is written with, or the first date rule it breaks. A refund is never dated before what it gives back.</summary>
    private static Result<DateOnly> RefundDate(RefundInput input, DateOnly? latestDocument, DateOnly today, DataScope scope)
    {
        if (latestDocument > today)
        {
            return Result.Failure<DateOnly>(new Error(
                "payments.refund_later_document",
                "The invoice has a payment or credit note dated after today; money can be given back from that date."));
        }

        if (input.Method == PaymentMethods.Cash)
        {
            return input.RefundDate is null
                ? Result.Success(today)
                : Result.Failure<DateOnly>(new Error(
                    "payments.refund_cash_date",
                    "Cash is given back with today's date, which the server writes; send no refund date."));
        }

        // A member limited to shops need not send a date: the server writes today, as for cash (decision 149).
        var date = today;
        if ((input.RefundDate is not null || !scope.IsRestricted) && !TryParseDate(input.RefundDate, out date))
        {
            return Result.Failure<DateOnly>(DateInvalid);
        }

        if (date > today)
        {
            return Result.Failure<DateOnly>(new Error("payments.refund_date_future", "A refund cannot be dated after today."));
        }

        if (scope.DateRefusal(date, today, DateNotToday, "/refundDate") is { } backDated)
        {
            return Result.Failure<DateOnly>(backDated);
        }

        return date < latestDocument
            ? Result.Failure<DateOnly>(new Error(
                "payments.refund_date_early",
                "A refund cannot be dated before the last payment, credit note or undo of a refund of its invoice."))
            : Result.Success(date);
    }

    /// <summary>
    /// The date rule an undo breaks, or null. It is never dated before the row it takes back, and not after the company's today unless
    /// that row is: a payment recorded with a later date is taken back on that date. A member limited to shops has the latest of
    /// those days only (decision 94).
    /// </summary>
    internal static Error? ReversalDateError(DateOnly date, DateOnly recordedOn, DateOnly today, DataScope scope)
    {
        if (date < recordedOn)
        {
            return new Error("payments.reverse_date_early", "The date cannot be before the date of the record.");
        }

        var latest = recordedOn > today ? recordedOn : today;
        return date > latest
            ? new Error("payments.reverse_date_future", "The date is too late.")
            : scope.DateRefusal(date, latest, DateNotToday, "/date");
    }

    /// <summary>
    /// Whether the money given back is still money the buyer paid and was owed once a payment, or an advance used on the invoice, is
    /// gone. It compares totals, not dates. Bounded by the payments as well, should the credited total ever exceed the invoice.
    /// </summary>
    internal static bool RefundsStayCovered(decimal givenBack, decimal otherPayments, decimal credited, decimal gross) =>
        givenBack <= Math.Max(0m, Math.Min(otherPayments, otherPayments + credited - gross));

    internal static bool TryParseDate(string? text, out DateOnly date) =>
        DateOnly.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out date);

    /// <summary>
    /// One receivable change at a time per invoice or old debt — a payment, a refund, the undo of either, a credit note or a debt's reversal — because the balance read after this
    /// is only true under the key all of them take (ReceivableLock).
    /// </summary>
    private Task<int> LockAsync(Guid receivableId, CancellationToken cancellationToken) =>
        db.Database.ExecuteSqlAsync(
            $"SELECT pg_advisory_xact_lock(hashtext({ReceivableLock.Key(receivableId)}))",
            cancellationToken);

    private async Task<Result<PaymentView>> CommitAsync(PaymentView view, CancellationToken cancellationToken)
    {
        // A keyed request's answer joins this transaction, so the row and the key that remembers it commit together.
        await idempotency.RecordAsync(db, view);

        // The flush saves the row, the key and the envelope, then commits this transaction.
        await outbox.SaveChangesAndFlushMessagesAsync(cancellationToken);
        return Result.Success(view);
    }

    internal static Error InvoiceNotFound(Guid invoiceId) => new(
        "payments.invoice_not_found",
        $"No posted invoice has the id {invoiceId}.");

    private static IReadOnlyList<PaymentView> NewestFirst(
        IEnumerable<Payment> payments,
        IEnumerable<Refund> refunds,
        IEnumerable<PaymentView> orderMoney) =>
        [.. payments.Select(View).Concat(refunds.Select(View)).Concat(orderMoney).OrderByDescending(row => row.CreatedAt).ThenBy(row => row.Id)];

    /// <summary>The same code and shape as a date before the start, which the debt's date is.</summary>
    private static Error DateBeforeDebt(DateOnly entry)
    {
        var message = $"The old debt is dated {entry:yyyy-MM-dd}: choose that day or a later one.";
        return new Error(
            MoneyStart.Code,
            message,
            new Dictionary<string, IReadOnlyList<string>> { ["/paymentDate"] = [message] },
            new Dictionary<string, object?> { ["startDate"] = entry.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture) });
    }

    private static Error DateFuture(DateOnly date, DateOnly today) =>
        new("payments.date_future", $"The payment date {date:yyyy-MM-dd} is after today ({today:yyyy-MM-dd}).");

    /// <summary>Whether the member may see a payment: its invoice's shop, or for an old debt, which has no shop, the till's.</summary>
    private async ValueTask<bool> SeesPaymentAsync(Payment payment, CancellationToken cancellationToken) =>
        payment.InvoiceId is { } invoiceId
            ? await SeesInvoiceAsync(invoiceId, cancellationToken)
            : await SeesAsync(payment.WarehouseId, cancellationToken);

    /// <summary>
    /// Puts on each payment of an old debt, and on money given back from an old advance, the old number and the customer, read in one batch.
    /// A row whose advance was left out for a limited member stays without both.
    /// </summary>
    private async Task<IReadOnlyList<PaymentView>> NamedAsync(IReadOnlyList<PaymentView> rows, CancellationToken cancellationToken)
    {
        var ids = rows.Select(row => row.OpeningDebtId).OfType<Guid>().Distinct().Select(id => new CustomerOpeningDebtId(id)).ToList();
        var advanceIds = rows.Select(row => row.OpeningAdvanceId).OfType<Guid>().Distinct().Select(id => new CustomerOpeningAdvanceId(id)).ToList();
        if (ids.Count == 0 && advanceIds.Count == 0)
        {
            return rows;
        }

        var debts = ids.Count == 0
            ? []
            : await db.CustomerOpeningDebts.AsNoTracking().Where(debt => ids.Contains(debt.Id)).ToListAsync(cancellationToken);
        var oldAdvances = advanceIds.Count == 0
            ? []
            : await db.CustomerOpeningAdvances.AsNoTracking().Where(advance => advanceIds.Contains(advance.Id)).ToListAsync(cancellationToken);
        var names = await parties.GetNamesAsync(
            [.. debts.Select(debt => debt.CustomerId).Concat(oldAdvances.Select(advance => advance.CustomerId)).Distinct()], cancellationToken);
        var debtsById = debts.ToDictionary(debt => debt.Id.Value);
        var advancesById = oldAdvances.ToDictionary(advance => advance.Id.Value);
        return
        [
            .. rows.Select(row => row.OpeningDebtId is { } debt ? WithDebt(row, debtsById[debt], names)
                : row.OpeningAdvanceId is { } advance ? WithAdvance(row, advancesById[advance], names)
                : row),
        ];
    }

    private static PaymentView WithAdvance(PaymentView row, CustomerOpeningAdvance advance, IReadOnlyDictionary<Guid, string> names) => row with
    {
        OldNumber = advance.OldNumber,
        CustomerName = names.GetValueOrDefault(advance.CustomerId, advance.CustomerId.ToString()),
    };

    private static PaymentView WithDebt(PaymentView row, CustomerOpeningDebt debt, IReadOnlyDictionary<Guid, string> names) => row with
    {
        OldNumber = debt.OldNumber,
        CustomerId = debt.CustomerId,
        CustomerName = names.GetValueOrDefault(debt.CustomerId, debt.CustomerId.ToString()),
    };

    /// <summary>Whether the member may see the shop of a payment's or refund's invoice; the row itself names only the till.</summary>
    private async ValueTask<bool> SeesInvoiceAsync(Guid invoiceId, CancellationToken cancellationToken) =>
        !(await dataScope.GetAsync(cancellationToken)).IsRestricted
        || (await invoices.GetAsync(invoiceId, cancellationToken) is { } invoice && await SeesAsync(invoice.WarehouseId, cancellationToken));

    private async ValueTask<bool> SeesAsync(Guid? warehouseId, CancellationToken cancellationToken)
    {
        var scope = await dataScope.GetAsync(cancellationToken);
        return !scope.IsRestricted || (warehouseId is { } id && scope.Allows(id));
    }

    private static PaymentView View(Payment payment) => new(
        payment.Id.Value,
        payment.InvoiceId,
        payment.PaymentDate,
        payment.Method,
        payment.Amount,
        payment.Currency,
        payment.CreatedAt,
        payment.CreatedBy,
        payment.ReversesPaymentId is null ? PaymentKinds.Payment : PaymentKinds.PaymentUndo,
        payment.WarehouseId,
        payment.ReversesPaymentId?.Value,
        Reason: payment.Reason,
        EmployeeId: payment.EmployeeId,
        EmployeeName: payment.EmployeeName,
        OpeningDebtId: payment.OpeningDebtId?.Value);

    private static PaymentView View(Refund refund) => new(
        refund.Id.Value,
        refund.InvoiceId,
        refund.RefundDate,
        refund.Method,
        -refund.Amount,
        refund.Currency,
        refund.CreatedAt,
        refund.CreatedBy,
        refund.ReversesRefundId is null ? PaymentKinds.Refund : PaymentKinds.RefundUndo,
        refund.WarehouseId,
        refund.ReversesRefundId?.Value,
        Reason: refund.Reason,
        EmployeeId: refund.EmployeeId,
        EmployeeName: refund.EmployeeName);

    /// <summary>Who writes a payment or a refund, and the company's currency and time zone.</summary>
    private sealed record Writer(TenantId TenantId, Guid Actor, Currency BaseCurrency, string TimeZone);

    /// <summary>What a payment or a refund of an invoice knows once its request is accepted and before it takes the lock.</summary>
    private sealed record MoneyWrite(TenantId TenantId, Guid Actor, Currency Currency, Guid CustomerId, string Number, string TimeZone, Guid? Till, EmployeeSummary Employee);

    /// <summary>What an undo knows once its request is accepted.</summary>
    internal sealed record UndoRequest(TenantId TenantId, Guid Actor, DateOnly Date, string Reason);
}
