using ErpCore.SharedKernel;

namespace ErpCore.Modules.Payments.Contracts;

/// <summary>
/// An opening debt to a supplier typed by mistake, taken back. The ledger books the opposite of the debt's own entry, on the same date.
/// 
/// <see cref="Amount"/> is positive while the counter-row carries it negative, and the reason the user typed is not here, both as in
/// <see cref="CustomerOpeningDebtReversed"/>.
/// </summary>
public sealed record SupplierOpeningDebtReversed(
    Guid ReversalId,
    TenantId TenantId,
    Guid OriginalDebtId,
    DateOnly ReversalDate,
    Money Amount,
    Guid? ActorUserId) : ICompanyEvent;
