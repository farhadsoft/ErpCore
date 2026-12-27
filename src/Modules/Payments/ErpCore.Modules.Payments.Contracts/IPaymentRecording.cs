using System.Data.Common;
using ErpCore.SharedKernel;

namespace ErpCore.Modules.Payments.Contracts;

/// <summary>
/// Records the payment of an invoice that is posted in the same transaction: a counter sale is posted and paid in one step, or not at all.
/// Sales asks while it posts, after the order's money was used (<see cref="IAdvanceApplier"/>). It asks no right: the caller did.
/// </summary>
public interface IPaymentRecording
{
    /// <summary>
    /// Writes the payment on the caller's transaction, never commits it, and records no idempotency key; the caller publishes the event with
    /// its own. It takes the company's closing date lock and then the invoice's <c>ReceivableLock</c>, so the caller takes the first of them
    /// before any other lock of its own. A refusal is a result, and nothing was written then: the method or the amount, a date in the closed
    /// period or before the start date, more than the invoice still owes. Whether the date suits the invoice and today is the caller's to check.
    /// </summary>
    Task<Result<PaymentRecorded>> RecordAsync(InvoicePayment payment, DbTransaction transaction, CancellationToken cancellationToken);
}

/// <summary>
/// The payment and what the invoice's own row says, which no other connection can read yet. <paramref name="WarehouseId"/> is the invoice's
/// shop: the money goes into its till.
/// </summary>
public sealed record InvoicePayment(
    Guid InvoiceId,
    Money Total,
    Guid WarehouseId,
    string Method,
    decimal Amount,
    DateOnly Date,
    Guid EmployeeId,
    string EmployeeName);
