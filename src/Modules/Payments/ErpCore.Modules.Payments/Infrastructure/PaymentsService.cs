using System.Globalization;
using ErpCore.Infrastructure.Authorization;
using ErpCore.Infrastructure.Idempotency;
using ErpCore.Infrastructure.Tenancy;
using ErpCore.Modules.Identity.Contracts;
using ErpCore.Modules.Inventory.Contracts;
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
    IWarehouseQuery warehouses,
    IDbContextOutbox<PaymentsDbContext> outbox,
    IIdempotencyRecorder idempotency,
    IDataScope dataScope) : IPaymentsService
{
    private const int MaxReasonLength = 500;

    private const int FirstDayTotalsYear = 2000;

    private const int LastDayTotalsYear = 2100;

    private static readonly Error TenantRequired = new("payments.tenant_required", "Payments live inside a company.");

    private static readonly Error ActorRequired = new(
        "payments.actor_required",
        "Recording a payment needs the user who records it; the event carries that user to the ledger.");

    private static readonly Error DateInvalid = new("payments.date_invalid", "A date is yyyy-MM-dd.");

    private static readonly Error DateOutOfRange = new(
        "payments.date_invalid",
        $"A day total is of a date from {FirstDayTotalsYear} to {LastDayTotalsYear}.");

    private static readonly Error PaymentNotFound = new("payments.payment_not_found", "This record was not found.");

    private static readonly Error RefundNotFound = new("payments.refund_not_found", "This record was not found.");

    private static readonly Error AlreadyReversed = new("payments.already_reversed", "This record is already undone.");

    private static readonly Error NotReversible = new("payments.not_reversible", "An undo cannot be undone.");

    private static readonly Error UndoRefundFirst = new(
        "payments.undo_refund_first",
        "Money was given back on this invoice. Undo that first.");

    private static readonly Error ReasonInvalid = new(
        "payments.reason_invalid",
        "Give a reason of 1 to 500 characters on one line.");

    private static readonly Error OutOfScope = new(DataScopeMiddleware.OutOfScopeCode, "Outside your locations");

    private static readonly Error TillInvalid = new(
        "payments.till_invalid",
        "The till is an active warehouse of this company, and a bank payment names none.");

    private static readonly Error TillRequired = new(
        "payments.till_required",
        "Name the till: the invoice's warehouse is not active and the company has several.");

    public async Task<Result<PaymentView>> RecordAsync(PaymentInput input, CancellationToken cancellationToken)
    {
        var prepared = await PrepareAsync(input.InvoiceId, input.Method, input.Amount, input.WarehouseId, cancellationToken);
        if (prepared.IsFailure)
        {
            return Result.Failure<PaymentView>(prepared.Error!);
        }

        var write = prepared.Value;
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        // The company row first, before the receivable's key below: a closing waits for this payment, or this payment sees its date.
        var closing = await closingDate.LockAsync(transaction.GetDbTransaction(), cancellationToken);
        if (ClosedPeriod.Refusal(input.PaymentDate, closing, "/paymentDate") is { } closed)
        {
            return Result.Failure<PaymentView>(closed);
        }

        // Money is recorded when it arrived, not planned. "Today" is the company's (GH #53).
        var today = CompanyTime.Today(clock.UtcNow, write.TimeZone);
        if (input.PaymentDate > today)
        {
            return Result.Failure<PaymentView>(new Error(
                "payments.date_future",
                $"The payment date {input.PaymentDate:yyyy-MM-dd} is after today ({today:yyyy-MM-dd})."));
        }

        await LockAsync(input.InvoiceId, cancellationToken);

        var balance = await receivables.GetAsync(input.InvoiceId, cancellationToken);
        if (balance is null)
        {
            return Result.Failure<PaymentView>(InvoiceNotFound(input.InvoiceId));
        }

        if (input.Amount > balance.Outstanding.Amount)
        {
            return Result.Failure<PaymentView>(new Error(
                "payments.exceeds_outstanding",
                $"The invoice owes {balance.Outstanding.Amount:0.00} and the payment is {input.Amount:0.00}."));
        }

        var payment = Payment.Record(
            write.TenantId,
            input.InvoiceId,
            input.PaymentDate,
            input.Method,
            input.Amount,
            write.Currency,
            write.Till,
            clock.UtcNow,
            write.Actor);

        db.Payments.Add(payment);
        await outbox.PublishAsync(new PaymentRecorded(
            payment.Id.Value,
            write.TenantId,
            input.InvoiceId,
            input.PaymentDate,
            input.Method,
            new Money(input.Amount, write.Currency),
            write.Actor));

        return await CommitAsync(View(payment), cancellationToken);
    }

    public async Task<Result<PaymentView>> RecordRefundAsync(RefundInput input, CancellationToken cancellationToken)
    {
        var prepared = await PrepareAsync(input.InvoiceId, input.Method, input.Amount, input.WarehouseId, cancellationToken);
        if (prepared.IsFailure)
        {
            return Result.Failure<PaymentView>(prepared.Error!);
        }

        var write = prepared.Value;
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        // The company row first, as for a payment; the date it is checked with is known only after the balance is read.
        var closing = await closingDate.LockAsync(transaction.GetDbTransaction(), cancellationToken);
        await LockAsync(input.InvoiceId, cancellationToken);

        // The money and the dates both come from this read. A credit note committed while the lock was awaited would otherwise count in
        // the one and not in the other.
        var balance = await receivables.GetAsync(input.InvoiceId, cancellationToken);
        if (balance is null)
        {
            return Result.Failure<PaymentView>(InvoiceNotFound(input.InvoiceId));
        }

        var date = RefundDate(input, balance.LatestDocumentDate, CompanyTime.Today(clock.UtcNow, write.TimeZone));
        if (date.IsFailure)
        {
            return Result.Failure<PaymentView>(date.Error!);
        }

        if (ClosedPeriod.Refusal(date.Value, closing, input.RefundDate is null ? null : "/refundDate") is { } closed)
        {
            return Result.Failure<PaymentView>(closed);
        }

        if (input.Amount > balance.Refundable.Amount)
        {
            return Result.Failure<PaymentView>(new Error(
                "payments.exceeds_overpaid",
                $"At most {balance.Refundable.Amount:0.00} can be given back and the refund is {input.Amount:0.00}."));
        }

        var refund = Refund.Record(
            write.TenantId,
            input.InvoiceId,
            date.Value,
            input.Method,
            input.Amount,
            write.Currency,
            write.Till,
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
        var accepted = Accept(input);
        if (accepted.IsFailure)
        {
            return Result.Failure<PaymentView>(accepted.Error!);
        }

        var undo = accepted.Value;

        // A payment row never changes, so what is read here is still true under the lock.
        var id = new PaymentId(input.Id);
        var original = await db.Payments.AsNoTracking().FirstOrDefaultAsync(payment => payment.Id == id, cancellationToken);
        if (original is null || !await SeesInvoiceAsync(original.InvoiceId, cancellationToken))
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

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        // The company row first, as for a payment.
        var closing = await closingDate.LockAsync(transaction.GetDbTransaction(), cancellationToken);
        if (ClosedPeriod.Refusal(undo.Date, closing, "/date") is { } closed)
        {
            return Result.Failure<PaymentView>(closed);
        }

        await LockAsync(original.InvoiceId, cancellationToken);

        if (await db.Payments.AnyAsync(payment => payment.ReversesPaymentId == id, cancellationToken))
        {
            return Result.Failure<PaymentView>(AlreadyReversed);
        }

        // Until its undo's date a refund still counts. A payment gone before that would leave a past report with money given back that
        // nobody had paid.
        var lastRefundUndo = await db.Refunds.AsNoTracking()
            .Where(refund => refund.InvoiceId == original.InvoiceId && refund.ReversesRefundId != null)
            .MaxAsync(refund => (DateOnly?)refund.RefundDate, cancellationToken);
        if (undo.Date < lastRefundUndo)
        {
            return Result.Failure<PaymentView>(new Error(
                "payments.reverse_date_early",
                "The date cannot be before the last undo of a refund of this invoice."));
        }

        var balance = await receivables.GetAsync(original.InvoiceId, cancellationToken);
        if (balance is null)
        {
            return Result.Failure<PaymentView>(InvoiceNotFound(original.InvoiceId));
        }

        var givenBack = await db.Refunds.AsNoTracking()
            .Where(refund => refund.InvoiceId == original.InvoiceId)
            .SumAsync(refund => refund.Amount, cancellationToken);

        // Undone pairs add up to zero, so what was paid before refunds, less this payment, is what the other payments still hold.
        var otherPayments = balance.Paid.Amount + givenBack - original.Amount;
        if (!RefundsStayCovered(givenBack, otherPayments, balance.Credited.Amount, balance.Gross.Amount))
        {
            return Result.Failure<PaymentView>(UndoRefundFirst);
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
            undo.Actor));

        return await CommitAsync(View(reversal), cancellationToken);
    }

    public async Task<Result<PaymentView>> ReverseRefundAsync(ReversalInput input, CancellationToken cancellationToken)
    {
        var accepted = Accept(input);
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
        DateOnly? to = null)
    {
        var payments = db.Payments.AsNoTracking();
        var refunds = db.Refunds.AsNoTracking();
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

        // A payment or refund belongs to the shop of its invoice. The list is not paged, so filtering what was read filters what is counted.
        var scope = await dataScope.GetAsync(cancellationToken);
        if (scope.IsRestricted)
        {
            var own = await invoices.InWarehousesAsync(
                [.. recorded.Select(payment => payment.InvoiceId).Concat(givenBack.Select(refund => refund.InvoiceId)).Distinct()],
                scope.WarehouseIds,
                cancellationToken);
            rows = rows.Where(row => own.Contains(row.InvoiceId));
        }

        return Result.Success<IReadOnlyList<PaymentView>>(
        [
            .. rows.OrderByDescending(row => row.PaymentDate).ThenByDescending(row => row.CreatedAt),
        ]);
    }

    public async Task<Result<DayTotals>> DayTotalsAsync(string? date, Guid? warehouseId, CancellationToken cancellationToken)
    {
        if (await profiles.GetCurrentAsync(cancellationToken) is not { } profile)
        {
            return Result.Failure<DayTotals>(TenantRequired);
        }

        var day = CompanyTime.Today(clock.UtcNow, profile.TimeZone);
        if (date is not null && !TryParseDate(date, out day))
        {
            return Result.Failure<DayTotals>(DateInvalid);
        }

        // The bound also keeps the day after from running past the calendar.
        if (day.Year is < FirstDayTotalsYear or > LastDayTotalsYear)
        {
            return Result.Failure<DayTotals>(DateOutOfRange);
        }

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
            NewestFirst(paid, givenBack),
            NewestFirst(paidOther, givenBackOther)));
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

    /// <summary>What both undos check alike before they read the row: who undoes, a readable date and a reason on one line.</summary>
    private Result<UndoRequest> Accept(ReversalInput input)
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

        var reason = input.Reason?.Trim() ?? string.Empty;
        return reason.Length is < 1 or > MaxReasonLength || reason.Any(char.IsControl)
            ? Result.Failure<UndoRequest>(ReasonInvalid)
            : Result.Success(new UndoRequest(tenantId, actor, date, reason));
    }

    /// <summary>Why an undo may not carry its date, or null; "today" is the company's. The closed period is checked under its lock.</summary>
    private async Task<Error?> UndoDateRefusalAsync(DateOnly date, DateOnly recordedOn, CancellationToken cancellationToken)
    {
        var profile = await profiles.GetCurrentAsync(cancellationToken);
        return profile is null
            ? TenantRequired
            : ReversalDateError(date, recordedOn, CompanyTime.Today(clock.UtcNow, profile.TimeZone));
    }

    /// <summary>
    /// What a payment and a refund check alike before the lock: who writes, the shape of the amount and method, the invoice, its
    /// currency and the till. A posted invoice's currency and warehouse cannot change, so nothing here goes stale while the lock is awaited.
    /// </summary>
    private async Task<Result<MoneyWrite>> PrepareAsync(
        Guid invoiceId,
        string method,
        decimal amount,
        Guid? namedTill,
        CancellationToken cancellationToken)
    {
        if (tenant.Current is not { } tenantId)
        {
            return Result.Failure<MoneyWrite>(TenantRequired);
        }

        if (tenant.UserId is not { } actor)
        {
            return Result.Failure<MoneyWrite>(ActorRequired);
        }

        var profile = await profiles.GetCurrentAsync(cancellationToken);
        if (profile is null)
        {
            return Result.Failure<MoneyWrite>(TenantRequired);
        }

        if (amount <= 0m || decimal.Round(amount, 2) != amount)
        {
            return Result.Failure<MoneyWrite>(new Error(
                "payments.amount_invalid",
                "The amount is positive with at most two decimals."));
        }

        if (method is not ("cash" or "card" or "bank"))
        {
            return Result.Failure<MoneyWrite>(new Error(
                "payments.method_invalid",
                "The method is 'cash', 'card' or 'bank'."));
        }

        // Another shop's invoice does not exist to a member limited to some locations: the same answer as no invoice (GH #620).
        var invoice = await invoices.GetAsync(invoiceId, cancellationToken);
        if (invoice is null || !await SeesAsync(invoice.WarehouseId, cancellationToken))
        {
            return Result.Failure<MoneyWrite>(InvoiceNotFound(invoiceId));
        }

        if (invoice.Gross.Currency != profile.BaseCurrency)
        {
            return Result.Failure<MoneyWrite>(new Error(
                "payments.base_currency_invalid",
                $"The invoice is in {invoice.Gross.Currency} and the company's base currency is {profile.BaseCurrency}."));
        }

        var till = await TillAsync(method, namedTill, invoice.WarehouseId, cancellationToken);
        if (till.IsFailure)
        {
            return Result.Failure<MoneyWrite>(till.Error!);
        }

        // The money goes into or out of the till's shop, so that shop has to be the member's as well.
        return till.Value is { } shop && !await SeesAsync(shop, cancellationToken)
            ? Result.Failure<MoneyWrite>(OutOfScope)
            : Result.Success(new MoneyWrite(tenantId, actor, invoice.Gross.Currency, profile.TimeZone, till.Value));
    }

    /// <summary>
    /// The shop whose till took or gave the money. Cash and card: the active warehouse the request names; else the invoice's, if it is
    /// active; else the company's only one; else the request has to say. The bank has no till, so it keeps the invoice's warehouse and
    /// a request may not name one. Null when there is none to name.
    /// </summary>
    private async Task<Result<Guid?>> TillAsync(string method, Guid? named, Guid? invoiceWarehouse, CancellationToken cancellationToken)
    {
        if (method == "bank")
        {
            return named is null ? Result.Success(invoiceWarehouse) : Result.Failure<Guid?>(TillInvalid);
        }

        var active = await warehouses.ListActiveIdsAsync(cancellationToken);
        if (named is { } till)
        {
            return active.Contains(till) ? Result.Success<Guid?>(till) : Result.Failure<Guid?>(TillInvalid);
        }

        if (invoiceWarehouse is { } shop && active.Contains(shop))
        {
            return Result.Success<Guid?>(shop);
        }

        return active.Count switch
        {
            0 => Result.Success<Guid?>(null),
            1 => Result.Success<Guid?>(active[0]),
            _ => Result.Failure<Guid?>(TillRequired),
        };
    }

    /// <summary>The date a refund is written with, or the first date rule it breaks. A refund is never dated before what it gives back.</summary>
    private static Result<DateOnly> RefundDate(RefundInput input, DateOnly? latestDocument, DateOnly today)
    {
        if (latestDocument > today)
        {
            return Result.Failure<DateOnly>(new Error(
                "payments.refund_later_document",
                "The invoice has a payment or credit note dated after today; money can be given back from that date."));
        }

        if (input.Method == "cash")
        {
            return input.RefundDate is null
                ? Result.Success(today)
                : Result.Failure<DateOnly>(new Error(
                    "payments.refund_cash_date",
                    "Cash is given back with today's date, which the server writes; send no refund date."));
        }

        if (!TryParseDate(input.RefundDate, out var date))
        {
            return Result.Failure<DateOnly>(DateInvalid);
        }

        if (date > today)
        {
            return Result.Failure<DateOnly>(new Error("payments.refund_date_future", "A refund cannot be dated after today."));
        }

        return date < latestDocument
            ? Result.Failure<DateOnly>(new Error(
                "payments.refund_date_early",
                "A refund cannot be dated before the last payment, credit note or undo of a refund of its invoice."))
            : Result.Success(date);
    }

    /// <summary>
    /// The date rule an undo breaks, or null. It is never dated before the row it takes back, and not after the company's today unless
    /// that row is: a payment recorded with a later date is taken back on that date.
    /// </summary>
    private static Error? ReversalDateError(DateOnly date, DateOnly recordedOn, DateOnly today)
    {
        if (date < recordedOn)
        {
            return new Error("payments.reverse_date_early", "The date cannot be before the date of the record.");
        }

        var latest = recordedOn > today ? recordedOn : today;
        return date > latest ? new Error("payments.reverse_date_future", "The date is too late.") : null;
    }

    /// <summary>
    /// Whether the money given back is still money the buyer paid and was owed once a payment is gone. It compares totals, not dates.
    /// Bounded by the payments as well, should the credited total ever exceed the invoice.
    /// </summary>
    private static bool RefundsStayCovered(decimal givenBack, decimal otherPayments, decimal credited, decimal gross) =>
        givenBack <= Math.Max(0m, Math.Min(otherPayments, otherPayments + credited - gross));

    private static bool TryParseDate(string? text, out DateOnly date) =>
        DateOnly.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out date);

    /// <summary>
    /// One receivable change at a time per invoice — a payment, a refund, the undo of either or a credit note — because the balance read after this
    /// is only true under the key all of them take (ReceivableLock).
    /// </summary>
    private Task<int> LockAsync(Guid invoiceId, CancellationToken cancellationToken) =>
        db.Database.ExecuteSqlAsync(
            $"SELECT pg_advisory_xact_lock(hashtext({ReceivableLock.Key(invoiceId)}))",
            cancellationToken);

    private async Task<Result<PaymentView>> CommitAsync(PaymentView view, CancellationToken cancellationToken)
    {
        // A keyed request's answer joins this transaction, so the row and the key that remembers it commit together.
        await idempotency.RecordAsync(db, view);

        // The flush saves the row, the key and the envelope, then commits this transaction.
        await outbox.SaveChangesAndFlushMessagesAsync(cancellationToken);
        return Result.Success(view);
    }

    private static Error InvoiceNotFound(Guid invoiceId) => new(
        "payments.invoice_not_found",
        $"No posted invoice has the id {invoiceId}.");

    private static IReadOnlyList<PaymentView> NewestFirst(IEnumerable<Payment> payments, IEnumerable<Refund> refunds) =>
        [.. payments.Select(View).Concat(refunds.Select(View)).OrderByDescending(row => row.CreatedAt).ThenBy(row => row.Id)];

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
        PaymentKinds.Payment,
        payment.WarehouseId,
        payment.ReversesPaymentId?.Value,
        Reason: payment.Reason);

    private static PaymentView View(Refund refund) => new(
        refund.Id.Value,
        refund.InvoiceId,
        refund.RefundDate,
        refund.Method,
        -refund.Amount,
        refund.Currency,
        refund.CreatedAt,
        refund.CreatedBy,
        PaymentKinds.Refund,
        refund.WarehouseId,
        refund.ReversesRefundId?.Value,
        Reason: refund.Reason);

    /// <summary>What both writes know once their request is accepted and before they take the lock.</summary>
    private sealed record MoneyWrite(TenantId TenantId, Guid Actor, Currency Currency, string TimeZone, Guid? Till);

    /// <summary>What both undos know once their request is accepted.</summary>
    private sealed record UndoRequest(TenantId TenantId, Guid Actor, DateOnly Date, string Reason);
}
