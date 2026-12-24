using ErpCore.SharedKernel;

namespace ErpCore.Modules.Payments.Contracts;

/// <summary>
/// Money given back to the buyer of an invoice, published in the transaction that recorded it: cash or bank out, receivables up. The
/// ledger posts the entry from this. <see cref="Amount"/> is positive, and the event names the user who gave the money back.
/// </summary>
public sealed record PaymentRefunded(
    Guid RefundId,
    TenantId TenantId,
    Guid InvoiceId,
    DateOnly RefundDate,
    string Method,
    Money Amount,
    Guid? ActorUserId) : ICompanyEvent;
