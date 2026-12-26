using ErpCore.SharedKernel;

namespace ErpCore.Modules.Payments.Contracts;

/// <summary>
/// An opening figure taken back, published in the transaction that recorded the reversal row. The ledger books the opposite of the
/// original's own entry. <see cref="ReversalDate"/> is always the original's date: an opening that was wrong was wrong from the start.
///
/// <see cref="Amount"/> is positive while the reversal row carries it negative, and the reason the user typed is not here, both as in
/// <see cref="PaymentReversed"/>.
/// </summary>
public sealed record OpeningMoneyReversed(
    Guid ReversalId,
    TenantId TenantId,
    Guid OriginalOpeningId,
    DateOnly ReversalDate,
    string Method,
    Money Amount,
    Guid? ActorUserId) : ICompanyEvent;
