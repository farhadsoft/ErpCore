using ErpCore.SharedKernel;

namespace ErpCore.Modules.Payments.Contracts;

/// <summary>
/// A payment against an invoice or an old debt (exactly one of the two ids is set), published in the transaction that recorded it: cash or bank in, receivables down. The ledger posts
/// the entry from this, and it names the user who recorded it so the trail does (Q21).
/// </summary>
public sealed record PaymentRecorded(
    Guid PaymentId,
    TenantId TenantId,
    Guid? InvoiceId,
    DateOnly PaymentDate,
    string Method,
    Money Amount,
    Guid? ActorUserId,
    Guid? OpeningDebtId = null) : ICompanyEvent;
