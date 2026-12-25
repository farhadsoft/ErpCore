using ErpCore.SharedKernel;

namespace ErpCore.Modules.Payments.Contracts;

/// <summary>
/// Advance money of a customer order used to pay an invoice made from it, published in the transaction that recorded it. No money moves:
/// customer advances and receivables both go down. <see cref="Amount"/> is positive.
/// </summary>
public sealed record AdvanceApplied(
    Guid ApplicationId,
    TenantId TenantId,
    Guid OrderId,
    Guid InvoiceId,
    DateOnly ApplicationDate,
    Money Amount,
    Guid? ActorUserId) : ICompanyEvent;
