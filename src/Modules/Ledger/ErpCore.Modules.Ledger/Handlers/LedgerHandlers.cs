using ErpCore.Modules.Inventory.Contracts;
using ErpCore.Modules.Ledger.Application;
using ErpCore.Modules.Ledger.Contracts;
using ErpCore.Modules.Payments.Contracts;
using ErpCore.Modules.Sales.Contracts;
using ErpCore.SharedKernel;
using Wolverine.Attributes;

// Wolverine only scans assemblies it is told about; the host includes this one in UseErpWolverine.
[assembly: WolverineModule]

namespace ErpCore.Modules.Ledger.Handlers;

/// <summary>
/// The ledger's event handlers. Public, because that is the only kind of handler Wolverine's convention discovers (rule 4's second
/// documented exception, see docs/architecture.md, Layout): an internal handler is invisible, and a public type that matches no
/// naming rule needs its type to be registered one by one, which no longer happens anywhere.
///
/// Each handler runs in the scope Wolverine already opened for the message, where <see cref="ErpCore.Infrastructure.Messaging.MessageTenantMiddleware"/>
/// has set the company from the event before anything connects. It takes <see cref="ILedgerPosting"/> rather than the internal posting
/// service, because a public method cannot name an internal type and Wolverine refuses a service a handler locates itself.
///
/// A business refusal is recorded and the message completes; an infrastructure fault propagates and Wolverine retries it.
/// </summary>
[WolverineHandler]
public static class LedgerHandlers
{
    [NonTransactional]
    public static Task<Result> Handle(SalesInvoicePosted message, ILedgerPosting posting, CancellationToken cancellationToken) =>
        posting.PostAsync(message, cancellationToken);

    [NonTransactional]
    public static Task<Result> Handle(SalesCreditNotePosted message, ILedgerPosting posting, CancellationToken cancellationToken) =>
        posting.PostAsync(message, cancellationToken);

    [NonTransactional]
    public static Task<Result> Handle(StockMoved message, ILedgerPosting posting, CancellationToken cancellationToken) =>
        posting.PostAsync(message, cancellationToken);

    [NonTransactional]
    public static Task<Result> Handle(PaymentRecorded message, ILedgerPosting posting, CancellationToken cancellationToken) =>
        posting.PostAsync(message, cancellationToken);

    [NonTransactional]
    public static Task<Result> Handle(PaymentRefunded message, ILedgerPosting posting, CancellationToken cancellationToken) =>
        posting.PostAsync(message, cancellationToken);

    [NonTransactional]
    public static Task<Result> Handle(PaymentReversed message, ILedgerPosting posting, CancellationToken cancellationToken) =>
        posting.PostAsync(message, cancellationToken);

    [NonTransactional]
    public static Task<Result> Handle(RefundReversed message, ILedgerPosting posting, CancellationToken cancellationToken) =>
        posting.PostAsync(message, cancellationToken);

    [NonTransactional]
    public static Task<Result> Handle(ExpenseRecorded message, ILedgerPosting posting, CancellationToken cancellationToken) =>
        posting.PostAsync(message, cancellationToken);

    [NonTransactional]
    public static Task<Result> Handle(ExpenseReversed message, ILedgerPosting posting, CancellationToken cancellationToken) =>
        posting.PostAsync(message, cancellationToken);

    [NonTransactional]
    public static Task<Result> Handle(OpeningMoneyRecorded message, ILedgerPosting posting, CancellationToken cancellationToken) =>
        posting.PostAsync(message, cancellationToken);

    [NonTransactional]
    public static Task<Result> Handle(OpeningMoneyReversed message, ILedgerPosting posting, CancellationToken cancellationToken) =>
        posting.PostAsync(message, cancellationToken);

    [NonTransactional]
    public static Task<Result> Handle(MoneyTransferred message, ILedgerPosting posting, CancellationToken cancellationToken) =>
        posting.PostAsync(message, cancellationToken);

    [NonTransactional]
    public static Task<Result> Handle(MoneyTransferReversed message, ILedgerPosting posting, CancellationToken cancellationToken) =>
        posting.PostAsync(message, cancellationToken);

    [NonTransactional]
    public static Task<Result> Handle(OwnerMoneyRecorded message, ILedgerPosting posting, CancellationToken cancellationToken) =>
        posting.PostAsync(message, cancellationToken);

    [NonTransactional]
    public static Task<Result> Handle(OwnerMoneyReversed message, ILedgerPosting posting, CancellationToken cancellationToken) =>
        posting.PostAsync(message, cancellationToken);

    [NonTransactional]
    public static Task<Result> Handle(AdvanceReceived message, ILedgerPosting posting, CancellationToken cancellationToken) =>
        posting.PostAsync(message, cancellationToken);

    [NonTransactional]
    public static Task<Result> Handle(AdvanceRefunded message, ILedgerPosting posting, CancellationToken cancellationToken) =>
        posting.PostAsync(message, cancellationToken);

    [NonTransactional]
    public static Task<Result> Handle(AdvanceReversed message, ILedgerPosting posting, CancellationToken cancellationToken) =>
        posting.PostAsync(message, cancellationToken);

    [NonTransactional]
    public static Task<Result> Handle(AdvanceApplied message, ILedgerPosting posting, CancellationToken cancellationToken) =>
        posting.PostAsync(message, cancellationToken);

    [NonTransactional]
    public static Task<Result> Handle(AdvanceApplicationReversed message, ILedgerPosting posting, CancellationToken cancellationToken) =>
        posting.PostAsync(message, cancellationToken);

    [NonTransactional]
    public static Task<Result> Handle(CustomerOpeningDebtRecorded message, ILedgerPosting posting, CancellationToken cancellationToken) =>
        posting.PostAsync(message, cancellationToken);

    [NonTransactional]
    public static Task<Result> Handle(CustomerOpeningDebtReversed message, ILedgerPosting posting, CancellationToken cancellationToken) =>
        posting.PostAsync(message, cancellationToken);

    [NonTransactional]
    public static Task<Result> Handle(CustomerOpeningAdvanceRecorded message, ILedgerPosting posting, CancellationToken cancellationToken) =>
        posting.PostAsync(message, cancellationToken);

    [NonTransactional]
    public static Task<Result> Handle(CustomerOpeningAdvanceReversed message, ILedgerPosting posting, CancellationToken cancellationToken) =>
        posting.PostAsync(message, cancellationToken);

    [NonTransactional]
    public static Task<Result> Handle(SupplierPaid message, ILedgerPosting posting, CancellationToken cancellationToken) =>
        posting.PostAsync(message, cancellationToken);

    [NonTransactional]
    public static Task<Result> Handle(SupplierPaymentReversed message, ILedgerPosting posting, CancellationToken cancellationToken) =>
        posting.PostAsync(message, cancellationToken);

    [NonTransactional]
    public static Task<Result> Handle(SupplierOpeningDebtRecorded message, ILedgerPosting posting, CancellationToken cancellationToken) =>
        posting.PostAsync(message, cancellationToken);

    [NonTransactional]
    public static Task<Result> Handle(SupplierOpeningDebtReversed message, ILedgerPosting posting, CancellationToken cancellationToken) =>
        posting.PostAsync(message, cancellationToken);
}
