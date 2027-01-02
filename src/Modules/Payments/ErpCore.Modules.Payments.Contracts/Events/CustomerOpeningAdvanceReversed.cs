using ErpCore.SharedKernel;

namespace ErpCore.Modules.Payments.Contracts;

/// <summary>
/// An old advance typed by mistake, taken back, published in the transaction that recorded the counter-row. The ledger books the opposite
/// of the advance's own entry from this and names the user who reversed it.
///
/// <see cref="Amount"/> is positive while the counter-row carries it negative, and the reason the user typed is not here, both as in
/// <see cref="PaymentReversed"/>.
/// </summary>
public sealed record CustomerOpeningAdvanceReversed(
    Guid ReversalId,
    TenantId TenantId,
    Guid OriginalAdvanceId,
    DateOnly ReversalDate,
    Money Amount,
    Guid? ActorUserId) : ICompanyEvent;
