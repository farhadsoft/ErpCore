using ErpCore.Modules.Inventory.Contracts;
using ErpCore.Modules.Payments.Contracts;
using ErpCore.Modules.Sales.Contracts;

namespace ErpCore.Modules.Ledger.Application;

/// <summary>
/// Every message the ledger posts from, with the source types its entries are stored under. The check for documents without an entry
/// looks each one up here; <c>JournalMessagesTests</c> fails when a handler takes a message that has no line.
/// </summary>
internal static class JournalMessages
{
    public static IReadOnlyDictionary<Type, IReadOnlyList<string>> SourceTypes { get; } = new Dictionary<Type, IReadOnlyList<string>>
    {
        [typeof(SalesInvoicePosted)] = [PostingRules.SalesInvoice],
        [typeof(SalesCreditNotePosted)] = [PostingRules.SalesCreditNote],
        [typeof(StockMoved)] = [PostingRules.InventoryMovement, PostingRules.InventoryOpening],
        [typeof(PaymentRecorded)] = [PostingRules.Payment],
        [typeof(PaymentRefunded)] = [PostingRules.Refund],
        [typeof(PaymentReversed)] = [PostingRules.PaymentReversal],
        [typeof(RefundReversed)] = [PostingRules.RefundReversal],
        [typeof(ExpenseRecorded)] = [PostingRules.Expense],
        [typeof(ExpenseReversed)] = [PostingRules.ExpenseReversal],
        [typeof(OpeningMoneyRecorded)] = [PostingRules.Opening],
        [typeof(OpeningMoneyReversed)] = [PostingRules.OpeningReversal],
        [typeof(MoneyTransferred)] = [PostingRules.Transfer],
        [typeof(MoneyTransferReversed)] = [PostingRules.TransferReversal],
        [typeof(OwnerMoneyRecorded)] = [PostingRules.OwnerMoney],
        [typeof(OwnerMoneyReversed)] = [PostingRules.OwnerMoneyReversal],
        [typeof(SupplierPaid)] = [PostingRules.SupplierPayment],
        [typeof(SupplierPaymentReversed)] = [PostingRules.SupplierPaymentReversal],
        [typeof(AdvanceReceived)] = [PostingRules.Advance],
        [typeof(AdvanceRefunded)] = [PostingRules.AdvanceRefund],
        [typeof(AdvanceReversed)] = [PostingRules.AdvanceReversal],
        [typeof(AdvanceApplied)] = [PostingRules.AdvanceApplication],
        [typeof(AdvanceApplicationReversed)] = [PostingRules.AdvanceUnapply],
        [typeof(CustomerOpeningDebtRecorded)] = [PostingRules.OpeningReceivable],
        [typeof(CustomerOpeningDebtReversed)] = [PostingRules.OpeningReceivableReversal],
        [typeof(CustomerOpeningAdvanceRecorded)] = [PostingRules.OpeningAdvance],
        [typeof(CustomerOpeningAdvanceReversed)] = [PostingRules.OpeningAdvanceReversal],
        [typeof(SupplierOpeningDebtRecorded)] = [PostingRules.OpeningPayable],
        [typeof(SupplierOpeningDebtReversed)] = [PostingRules.OpeningPayableReversal],
    };
}
