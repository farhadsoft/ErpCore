using ErpCore.SharedKernel;

namespace ErpCore.Modules.Payments.Contracts;

/// <summary>
/// Advance money used to pay an invoice: of the customer order it was made from, or of an advance from the old program. Published in the
/// transaction that recorded it. No money moves: customer advances and receivables both go down. <see cref="Amount"/> is positive.
/// Exactly one of <see cref="OrderId"/> and <see cref="OpeningAdvanceId"/> is set; an event stored before the second existed names the order.
/// </summary>
public sealed record AdvanceApplied(
    Guid ApplicationId,
    TenantId TenantId,
    Guid? OrderId,
    Guid InvoiceId,
    DateOnly ApplicationDate,
    Money Amount,
    Guid? ActorUserId,
    Guid? OpeningAdvanceId = null) : ICompanyEvent;
