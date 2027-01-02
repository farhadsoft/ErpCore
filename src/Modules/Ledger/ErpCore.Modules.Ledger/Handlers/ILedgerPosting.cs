using ErpCore.Modules.Inventory.Contracts;
using ErpCore.Modules.Payments.Contracts;
using ErpCore.Modules.Sales.Contracts;
using ErpCore.SharedKernel;

namespace ErpCore.Modules.Ledger.Handlers;

/// <summary>
/// Posts a business event to the journal: the one dependency the handlers take, and nothing more.
///
/// It is public for the same reason the handlers are (rule 4's handler exception): a public method cannot take an internal parameter,
/// and Wolverine resolves a handler dependency through dependency injection instead of letting the handler locate a service, which the
/// default policy refuses. It lives beside the handlers, not in <c>Ledger.Contracts</c>, because a contracts assembly references only
/// the shared kernel and this port names other modules' events.
///
/// Every method is idempotent per (source type, source event id), so a redelivered event posts once.
/// </summary>
public interface ILedgerPosting
{
    Task<Result> PostAsync(SalesInvoicePosted message, CancellationToken cancellationToken);

    Task<Result> PostAsync(SalesCreditNotePosted message, CancellationToken cancellationToken);

    Task<Result> PostAsync(StockMoved message, CancellationToken cancellationToken);

    Task<Result> PostAsync(PaymentRecorded message, CancellationToken cancellationToken);

    Task<Result> PostAsync(PaymentRefunded message, CancellationToken cancellationToken);

    Task<Result> PostAsync(PaymentReversed message, CancellationToken cancellationToken);

    Task<Result> PostAsync(RefundReversed message, CancellationToken cancellationToken);

    Task<Result> PostAsync(ExpenseRecorded message, CancellationToken cancellationToken);

    Task<Result> PostAsync(ExpenseReversed message, CancellationToken cancellationToken);

    Task<Result> PostAsync(OpeningMoneyRecorded message, CancellationToken cancellationToken);

    Task<Result> PostAsync(OpeningMoneyReversed message, CancellationToken cancellationToken);

    Task<Result> PostAsync(MoneyTransferred message, CancellationToken cancellationToken);

    Task<Result> PostAsync(MoneyTransferReversed message, CancellationToken cancellationToken);

    Task<Result> PostAsync(OwnerMoneyRecorded message, CancellationToken cancellationToken);

    Task<Result> PostAsync(OwnerMoneyReversed message, CancellationToken cancellationToken);

    Task<Result> PostAsync(AdvanceReceived message, CancellationToken cancellationToken);

    Task<Result> PostAsync(AdvanceRefunded message, CancellationToken cancellationToken);

    Task<Result> PostAsync(AdvanceReversed message, CancellationToken cancellationToken);

    Task<Result> PostAsync(AdvanceApplied message, CancellationToken cancellationToken);

    Task<Result> PostAsync(AdvanceApplicationReversed message, CancellationToken cancellationToken);

    Task<Result> PostAsync(CustomerOpeningDebtRecorded message, CancellationToken cancellationToken);

    Task<Result> PostAsync(CustomerOpeningDebtReversed message, CancellationToken cancellationToken);

    Task<Result> PostAsync(CustomerOpeningAdvanceRecorded message, CancellationToken cancellationToken);

    Task<Result> PostAsync(CustomerOpeningAdvanceReversed message, CancellationToken cancellationToken);

    Task<Result> PostAsync(SupplierPaid message, CancellationToken cancellationToken);

    Task<Result> PostAsync(SupplierPaymentReversed message, CancellationToken cancellationToken);

    Task<Result> PostAsync(SupplierOpeningDebtRecorded message, CancellationToken cancellationToken);

    Task<Result> PostAsync(SupplierOpeningDebtReversed message, CancellationToken cancellationToken);
}
