using ErpCore.SharedKernel;

namespace ErpCore.Modules.Payments.Contracts;

/// <summary>
/// Advance money given back to a customer, of a customer order or of an advance from the old program, published in the transaction that
/// recorded it: customer advances down, cash or bank out. <see cref="Amount"/> is positive, and the event names the user who gave the
/// money back. Exactly one of <see cref="OrderId"/> and <see cref="OpeningAdvanceId"/> is set; an event stored before the second existed
/// names the order.
/// </summary>
public sealed record AdvanceRefunded(
    Guid RefundId,
    TenantId TenantId,
    Guid? OrderId,
    DateOnly RefundDate,
    string Method,
    Money Amount,
    Guid? ActorUserId,
    Guid? OpeningAdvanceId = null) : ICompanyEvent;
