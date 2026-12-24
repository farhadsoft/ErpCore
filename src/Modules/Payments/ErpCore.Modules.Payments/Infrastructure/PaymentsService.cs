using ErpCore.Infrastructure.Idempotency;
using ErpCore.Infrastructure.Tenancy;
using ErpCore.Modules.Identity.Contracts;
using ErpCore.Modules.Payments.Application;
using ErpCore.Modules.Payments.Contracts;
using ErpCore.Modules.Payments.Domain;
using ErpCore.Modules.Sales.Contracts;
using ErpCore.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Wolverine.EntityFrameworkCore;

namespace ErpCore.Modules.Payments.Infrastructure;

/// <summary>
/// Records payments. One transaction covers the outstanding check, the row and the outbox envelope: a payment that loses the
/// advisory lock re-reads the balance under it, so two concurrent payments cannot both take the last of it.
/// </summary>
internal sealed class PaymentsService(
    PaymentsDbContext db,
    ITenantContext tenant,
    IClock clock,
    ISalesInvoiceQuery invoices,
    ITenantProfileQuery profiles,
    IReceivableQuery receivables,
    IDbContextOutbox<PaymentsDbContext> outbox,
    IIdempotencyRecorder idempotency) : IPaymentsService
{
    private static readonly Error TenantRequired = new("payments.tenant_required", "Payments live inside a company.");

    private static readonly Error ActorRequired = new(
        "payments.actor_required",
        "Recording a payment needs the user who records it; the event carries that user to the ledger.");

    public async Task<Result<PaymentView>> RecordAsync(PaymentInput input, CancellationToken cancellationToken)
    {
        if (tenant.Current is not { } tenantId)
        {
            return Result.Failure<PaymentView>(TenantRequired);
        }

        if (tenant.UserId is null)
        {
            return Result.Failure<PaymentView>(ActorRequired);
        }

        var profile = await profiles.GetCurrentAsync(cancellationToken);
        if (profile is null)
        {
            return Result.Failure<PaymentView>(TenantRequired);
        }

        if (input.Amount <= 0m || decimal.Round(input.Amount, 2) != input.Amount)
        {
            return Result.Failure<PaymentView>(new Error(
                "payments.amount_invalid",
                "A payment is a positive amount with at most two decimals."));
        }

        if (input.Method is not ("cash" or "bank"))
        {
            return Result.Failure<PaymentView>(new Error(
                "payments.method_invalid",
                "A payment is 'cash' or 'bank'."));
        }

        if (ClosedPeriod.Refusal(input.PaymentDate, profile.ClosedUntil, "/paymentDate") is { } closed)
        {
            return Result.Failure<PaymentView>(closed);
        }

        var invoice = await invoices.GetAsync(input.InvoiceId, cancellationToken);
        if (invoice is null)
        {
            return Result.Failure<PaymentView>(new Error(
                "payments.invoice_not_found",
                $"No posted invoice has the id {input.InvoiceId}."));
        }

        if (invoice.Gross.Currency != profile.BaseCurrency)
        {
            return Result.Failure<PaymentView>(new Error(
                "payments.base_currency_invalid",
                $"The invoice is in {invoice.Gross.Currency} and the company's base currency is {profile.BaseCurrency}."));
        }

        // Money is recorded when it arrived, not planned. "Today" is the company's (GH #53).
        var today = CompanyTime.Today(clock.UtcNow, profile.TimeZone);
        if (input.PaymentDate > today)
        {
            return Result.Failure<PaymentView>(new Error(
                "payments.date_future",
                $"The payment date {input.PaymentDate:yyyy-MM-dd} is after today ({today:yyyy-MM-dd})."));
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        // One receivable change at a time per invoice — a payment or a credit note — because the outstanding balance below is only
        // true under the key both commands take (ReceivableLock).
        await db.Database.ExecuteSqlAsync(
            $"SELECT pg_advisory_xact_lock(hashtext({ReceivableLock.Key(input.InvoiceId)}))",
            cancellationToken);

        var balance = await receivables.GetAsync(input.InvoiceId, cancellationToken);
        if (balance is null)
        {
            return Result.Failure<PaymentView>(new Error(
                "payments.invoice_not_found",
                $"No posted invoice has the id {input.InvoiceId}."));
        }

        if (input.Amount > balance.Outstanding.Amount)
        {
            return Result.Failure<PaymentView>(new Error(
                "payments.exceeds_outstanding",
                $"The invoice owes {balance.Outstanding.Amount:0.00} and the payment is {input.Amount:0.00}."));
        }

        var payment = Payment.Record(
            tenantId,
            input.InvoiceId,
            input.PaymentDate,
            input.Method,
            input.Amount,
            invoice.Gross.Currency,
            clock.UtcNow,
            tenant.UserId);

        db.Payments.Add(payment);
        await outbox.PublishAsync(new PaymentRecorded(
            payment.Id.Value,
            tenantId,
            input.InvoiceId,
            input.PaymentDate,
            input.Method,
            new Money(input.Amount, invoice.Gross.Currency),
            tenant.UserId));

        // A keyed request's answer joins this transaction, so the payment and the key that remembers it commit together.
        var view = View(payment);
        await idempotency.RecordAsync(db, view);

        // The flush saves the row, the key and the envelope, then commits this transaction.
        await outbox.SaveChangesAndFlushMessagesAsync(cancellationToken);
        return Result.Success(view);
    }

    public async Task<Result<IReadOnlyList<PaymentView>>> ListAsync(
        Guid? invoiceId,
        CancellationToken cancellationToken,
        DateOnly? from = null,
        DateOnly? to = null)
    {
        var query = db.Payments.AsNoTracking();
        if (invoiceId is { } id)
        {
            query = query.Where(payment => payment.InvoiceId == id);
        }

        if (from is { } start)
        {
            query = query.Where(payment => payment.PaymentDate >= start);
        }

        if (to is { } end)
        {
            query = query.Where(payment => payment.PaymentDate <= end);
        }

        var payments = await query
            .OrderByDescending(payment => payment.PaymentDate)
            .ThenByDescending(payment => payment.CreatedAt)
            .ToListAsync(cancellationToken);
        return Result.Success<IReadOnlyList<PaymentView>>([.. payments.Select(View)]);
    }

    public async Task<Result<ReceivableInfo>> ReceivableAsync(Guid invoiceId, CancellationToken cancellationToken)
    {
        var balance = await receivables.GetAsync(invoiceId, cancellationToken);
        return balance is null
            ? Result.Failure<ReceivableInfo>(new Error(
                "payments.invoice_not_found",
                $"No posted invoice has the id {invoiceId}."))
            : Result.Success(balance);
    }

    private static PaymentView View(Payment payment) => new(
        payment.Id.Value,
        payment.InvoiceId,
        payment.PaymentDate,
        payment.Method,
        payment.Amount,
        payment.Currency,
        payment.CreatedAt,
        payment.CreatedBy);
}
