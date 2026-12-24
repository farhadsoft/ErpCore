using ErpCore.SharedKernel;

namespace ErpCore.Modules.Payments.Contracts;

/// <summary>
/// A refund taken back, published in the transaction that recorded the reversal row. The ledger books the opposite of the original
/// refund's own entry from this and names the user who reversed it.
///
/// <see cref="Amount"/> is positive while the reversal row carries it negative, and the reason the user typed is not here, both as in
/// <see cref="PaymentReversed"/>.
/// </summary>
public sealed record RefundReversed(
    Guid ReversalId,
    TenantId TenantId,
    Guid OriginalRefundId,
    Guid InvoiceId,
    DateOnly ReversalDate,
    string Method,
    Money Amount,
    Guid? ActorUserId) : ICompanyEvent;
