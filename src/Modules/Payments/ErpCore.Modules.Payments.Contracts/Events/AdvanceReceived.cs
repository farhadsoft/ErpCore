using ErpCore.SharedKernel;

namespace ErpCore.Modules.Payments.Contracts;

/// <summary>
/// Money taken from the buyer of a customer order before its invoice, published in the transaction that recorded it: cash or bank in,
/// customer advances up. The ledger posts the entry from this, and it names the user who recorded it.
/// </summary>
public sealed record AdvanceReceived(
    Guid AdvanceId,
    TenantId TenantId,
    Guid OrderId,
    DateOnly AdvanceDate,
    string Method,
    Money Amount,
    Guid? ActorUserId) : ICompanyEvent;
