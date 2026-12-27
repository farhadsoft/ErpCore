using ErpCore.SharedKernel;

namespace ErpCore.Modules.Payments.Contracts;

/// <summary>
/// A transfer between a till and the bank taken back. The ledger books the opposite of the original's own entry from this.
///
/// The methods are the original's and <see cref="Amount"/> is positive while the reversal row carries it negative; the reason the user
/// typed is not here, both as in <see cref="ExpenseReversed"/>.
/// </summary>
public sealed record MoneyTransferReversed(
    Guid ReversalId,
    TenantId TenantId,
    Guid OriginalTransferId,
    DateOnly ReversalDate,
    string FromMethod,
    string ToMethod,
    Money Amount,
    Guid? ActorUserId) : ICompanyEvent;
