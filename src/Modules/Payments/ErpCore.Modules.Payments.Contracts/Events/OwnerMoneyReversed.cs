using ErpCore.SharedKernel;

namespace ErpCore.Modules.Payments.Contracts;

/// <summary>
/// A record of the owner's money taken back. The ledger books the opposite of the original's own entry from this.
///
/// <see cref="MoneyIn"/> is the original's and <see cref="Amount"/> is positive while the reversal row carries it negative; the reason
/// the user typed is not here, both as in <see cref="ExpenseReversed"/>.
/// </summary>
public sealed record OwnerMoneyReversed(
    Guid ReversalId,
    TenantId TenantId,
    Guid OriginalOwnerMoneyId,
    DateOnly ReversalDate,
    bool MoneyIn,
    string Method,
    Money Amount,
    Guid? ActorUserId) : ICompanyEvent;
