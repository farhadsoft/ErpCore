namespace ErpCore.Modules.Payments.Contracts;

/// <summary>
/// What payments to a supplier have closed. Nothing is stored per receipt: payments close the debts in one order, the opening debt first
/// and then the receipts as they were posted.
/// </summary>
public interface ISupplierDebtQuery
{
    /// <summary>
    /// The part of a posted receipt that is paid: zero, some of it, or all. Null when the receipt is not one of this supplier's debts,
    /// which is not the same as unpaid. It holds only while the caller has the supplier's <see cref="SupplierDebtLock"/>, and it reads
    /// on a connection of its own: ask before the caller writes anything that changes the answer.
    /// </summary>
    Task<decimal?> PaidPartOfReceiptAsync(Guid supplierId, Guid receiptDocumentId, CancellationToken cancellationToken);

    /// <summary>
    /// The payments to take back before nothing of a posted receipt is paid, newest first and no more than it takes; empty when nothing of
    /// it is paid or it is not one of this supplier's debts. It holds under the same lock as <see cref="PaidPartOfReceiptAsync"/>. The
    /// caller shows them only to who has <see cref="PaymentsPermissions.Out"/>.
    /// </summary>
    Task<IReadOnlyList<SupplierPaymentName>> PaymentsToReverseAsync(Guid supplierId, Guid receiptDocumentId, CancellationToken cancellationToken);
}

/// <summary>A payment to a supplier as a refusal names it; the amount is left out on purpose.</summary>
public sealed record SupplierPaymentName(Guid Id, string Number, DateOnly Date);
