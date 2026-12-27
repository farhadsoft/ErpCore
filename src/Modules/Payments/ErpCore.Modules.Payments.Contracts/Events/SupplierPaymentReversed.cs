using ErpCore.SharedKernel;

namespace ErpCore.Modules.Payments.Contracts;

/// <summary>
/// A payment to a supplier taken back. The ledger books the opposite of the payment's own entry from this.
/// 
/// <see cref="Amount"/> is positive while the reversal row carries it negative, and the reason the user typed is not here, both as in
/// <see cref="ExpenseReversed"/>.
/// </summary>
public sealed record SupplierPaymentReversed(
    Guid ReversalId,
    TenantId TenantId,
    Guid OriginalPaymentId,
    Guid SupplierId,
    DateOnly ReversalDate,
    string Method,
    Money Amount,
    Guid? ActorUserId) : ICompanyEvent;
