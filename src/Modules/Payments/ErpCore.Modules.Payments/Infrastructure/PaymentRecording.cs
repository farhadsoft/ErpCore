using System.Data.Common;
using ErpCore.Infrastructure.Tenancy;
using ErpCore.Modules.Identity.Contracts;
using ErpCore.Modules.Payments.Contracts;
using ErpCore.Modules.Payments.Domain;
using ErpCore.Modules.Sales.Contracts;
using ErpCore.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace ErpCore.Modules.Payments.Infrastructure;

/// <summary>
/// The <see cref="IPaymentRecording"/>. Like <see cref="AdvanceApplier"/> it writes only the <c>payments</c> schema and never asks
/// Sales back: Sales depends on it while it posts, and the invoice is not posted yet for anyone else.
/// </summary>
internal sealed class PaymentRecording(
    DbContextOptions<PaymentsDbContext> options,
    ITenantContext tenant,
    IClock clock,
    TillReader tills,
    IClosingDateLock closingDate) : IPaymentRecording
{
    private const string DateField = "/payment/date";

    public async Task<Result<PaymentRecorded>> RecordAsync(InvoicePayment payment, DbTransaction transaction, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(payment);
        ArgumentNullException.ThrowIfNull(transaction);
        if (tenant.Current is not { } tenantId)
        {
            return Result.Failure<PaymentRecorded>(PaymentsService.TenantRequired);
        }

        if (tenant.UserId is not { } actor)
        {
            return Result.Failure<PaymentRecorded>(PaymentsService.ActorRequired);
        }

        if (!PaymentsService.IsAmount(payment.Amount))
        {
            return Result.Failure<PaymentRecorded>(PaymentsService.AmountInvalid);
        }

        if (!PaymentMethods.All.Contains(payment.Method))
        {
            return Result.Failure<PaymentRecorded>(PaymentsService.MethodInvalid);
        }

        var till = await tills.ResolveAsync(payment.Method, null, payment.WarehouseId, cancellationToken);
        if (till.IsFailure)
        {
            return Result.Failure<PaymentRecorded>(till.Error!);
        }

        var connection = transaction.Connection
            ?? throw new ArgumentException("The transaction is not attached to a connection.", nameof(transaction));

        // The company row first. The caller already holds it; taken again here, the dates below are read under it whoever calls.
        var closing = await closingDate.LockAsync(transaction, cancellationToken);
        if (ClosedPeriod.Refusal(payment.Date, closing, DateField) is { } closed)
        {
            return Result.Failure<PaymentRecorded>(closed);
        }

        // A context of its own on the caller's connection and transaction: the row lands with the posting or not at all. Its one save runs
        // under a savepoint, which EF sets inside a transaction it did not begin.
        await using var joined = new PaymentsDbContext(options);
        joined.Database.SetDbConnection(connection, contextOwnsConnection: false);
        _ = await joined.Database.UseTransactionAsync(transaction, cancellationToken)
            ?? throw new ArgumentException("The transaction could not be joined.", nameof(transaction));

        var early = await new StartDates(joined, new MoneyStartQuery(joined))
            .RefusalAsync(payment.Method, till.Value, payment.Date, DateField, cancellationToken);
        if (early is not null)
        {
            return Result.Failure<PaymentRecorded>(early);
        }

        await joined.Database.ExecuteSqlAsync(
            $"SELECT pg_advisory_xact_lock(hashtext({ReceivableLock.Key(payment.InvoiceId)}))",
            cancellationToken);

        // An invoice that is being posted has no credit note and no refund yet, so what it owes is its total less these two.
        var owed = payment.Total.Amount
            - await joined.Payments.Where(row => row.InvoiceId == payment.InvoiceId).SumAsync(row => row.Amount, cancellationToken)
            - await joined.AdvanceApplications.Where(row => row.InvoiceId == payment.InvoiceId).SumAsync(row => row.Amount, cancellationToken);
        if (payment.Amount > owed)
        {
            return Result.Failure<PaymentRecorded>(new Error("payments.exceeds_outstanding", "The payment is more than the invoice still owes."));
        }

        var recorded = Payment.Record(
            tenantId,
            payment.InvoiceId,
            payment.Date,
            payment.Method,
            payment.Amount,
            payment.Total.Currency,
            till.Value,
            payment.EmployeeId,
            payment.EmployeeName,
            clock.UtcNow,
            actor);
        joined.Payments.Add(recorded);
        await joined.SaveChangesAsync(cancellationToken);
        return Result.Success(new PaymentRecorded(
            recorded.Id.Value,
            tenantId,
            payment.InvoiceId,
            payment.Date,
            payment.Method,
            new Money(payment.Amount, payment.Total.Currency),
            actor));
    }
}
