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
}
