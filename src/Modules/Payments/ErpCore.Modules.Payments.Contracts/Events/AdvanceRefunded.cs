using ErpCore.SharedKernel;

namespace ErpCore.Modules.Payments.Contracts;

/// <summary>
/// Advance money given back to the buyer of a customer order, published in the transaction that recorded it: customer advances down,
/// cash or bank out. <see cref="Amount"/> is positive, and the event names the user who gave the money back.
/// </summary>
public sealed record AdvanceRefunded(
    Guid RefundId,
    TenantId TenantId,
    Guid OrderId,
    DateOnly RefundDate,
    string Method,
    Money Amount,
    Guid? ActorUserId) : ICompanyEvent;
