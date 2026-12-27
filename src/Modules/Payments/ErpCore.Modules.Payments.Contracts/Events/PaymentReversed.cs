using ErpCore.SharedKernel;

namespace ErpCore.Modules.Payments.Contracts;

/// <summary>
/// A payment taken back, published in the transaction that recorded the reversal row. The ledger books the opposite of the original
/// payment's own entry from this and names the user who reversed it.
///
/// <see cref="Amount"/> is the amount taken back and is positive, while the reversal row itself carries it negative: the ledger mirrors
/// the lines it stored for the original and never negates an amount, so nothing is negated twice. The reason the user typed is not
/// here: it stays on the payment and goes into no message.
/// </summary>
public sealed record PaymentReversed(
    Guid ReversalId,
    TenantId TenantId,
    Guid OriginalPaymentId,
    Guid? InvoiceId,
    DateOnly ReversalDate,
    string Method,
    Money Amount,
    Guid? ActorUserId,
    Guid? OpeningDebtId = null) : ICompanyEvent;
