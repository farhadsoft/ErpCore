using ErpCore.SharedKernel;

namespace ErpCore.Modules.Ledger.Contracts;

/// <summary>
/// The ledger as a report reconciles against: the turnover of the accounts a role maps, and the documents the journal has or has not
/// posted. Read-only; it never posts, repairs or retries anything.
/// </summary>
public interface ILedgerBalanceQuery
{
    /// <summary>
    /// Debit and credit turnover of the accounts mapped by every role whose name is <paramref name="role"/> or starts with it followed by
    /// <c>_</c> or <c>.</c> (the <c>revenue</c> family, for example, includes <c>revenue_goods</c> and its per-rate overrides). Entries
    /// dated in [<paramref name="from"/>, <paramref name="until"/>]; either bound null means unbounded. An unmapped role contributes
    /// nothing rather than failing: a company may run without revenue roles while it has not posted a sale.
    /// </summary>
    Task<LedgerTurnover> TurnoverAsync(string role, DateOnly? from, DateOnly? until, CancellationToken cancellationToken);

    /// <summary>The source event ids the journal has an entry for, of one source type, dated in the same range.</summary>
    Task<IReadOnlySet<Guid>> PostedSourceIdsAsync(
        string sourceType,
        DateOnly? from,
        DateOnly? until,
        CancellationToken cancellationToken);

    /// <summary>
    /// Of <paramref name="sourceIds"/>, those the journal has an entry for under one of <paramref name="sourceTypes"/>, dated up to
    /// <paramref name="until"/>. For a caller that asks about a few documents and not about the whole journal.
    /// </summary>
    Task<IReadOnlySet<Guid>> PostedAmongAsync(
        IReadOnlyCollection<string> sourceTypes,
        IReadOnlyCollection<Guid> sourceIds,
        DateOnly? until,
        CancellationToken cancellationToken);

    /// <summary>
    /// Every document of the current company recorded before this moment has its journal entry: proven by the check that runs every
    /// minute, by the time a document was recorded and never by its date. Stock counts from before counts were posted are the exception.
    /// Null while it is not known: in the first minutes after a start, and after a check that failed. It reads no database.
    /// </summary>
    DateTimeOffset? PostedBefore();

    /// <summary>
    /// The source event ids whose posting failed and has not been resolved, of one source type. A failure carries no document date — it
    /// happened when the message was handled — so there is no range: the caller intersects the result with the documents it reports on.
    /// </summary>
    Task<IReadOnlySet<Guid>> FailedSourceIdsAsync(
        string sourceType,
        CancellationToken cancellationToken);

    /// <summary>How many postings the ledger has refused and nobody has retried since, across the whole company.</summary>
    Task<int> UnresolvedFailureCountAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Of <paramref name="sourceIds"/>, the source event ids of <paramref name="sourceType"/> whose journal entry has been reversed
    /// (another entry of the company names it as <c>reverses_entry_id</c>). Read-only; an empty list returns an empty set without
    /// querying the database.
    /// </summary>
    Task<IReadOnlySet<Guid>> ReversedSourceIdsAsync(
        string sourceType,
        IReadOnlyCollection<Guid> sourceIds,
        CancellationToken cancellationToken);
}

/// <summary>One role family's turnover in the company's base currency.</summary>
public sealed record LedgerTurnover(decimal Debit, decimal Credit, string Currency);

/// <summary>
/// The source types journal entries and posting failures are stored under. They are the reconciliation's vocabulary: the document
/// that produced a source id names the type it was posted as, and a module that writes one of these strings must use these constants.
/// </summary>
public static class LedgerSourceTypes
{
    public const string SalesInvoice = "sales.invoice";

    public const string SalesCreditNote = "sales.credit_note";

    public const string InventoryMovement = "inventory.movement";

    /// <summary>
    /// An opening stock movement or its cancellation. A type of its own, so the journal refuses to reverse such an entry by hand: that
    /// would take the value out and leave the quantity. A report on stock movements reads this type and <see cref="InventoryMovement"/>.
    /// </summary>
    public const string InventoryOpening = "inventory.opening";

    public const string Payment = "payments.payment";

    public const string Refund = "payments.refund";

    /// <summary>
    /// The booking that takes a payment back; its source id is the reversal row. Not <c>payments.reversal</c>: a name that ends in
    /// <c>.reversal</c> is an entry reversed by hand.
    /// </summary>
    public const string PaymentReversal = "payments.payment_reversal";

    /// <summary>The booking that takes a refund back; its source id is the reversal row.</summary>
    public const string RefundReversal = "payments.refund_reversal";

    public const string Expense = "payments.expense";

    /// <summary>The booking that takes an expense back; its source id is the reversal row.</summary>
    public const string ExpenseReversal = "payments.expense_reversal";

    /// <summary>The cash or bank money a company starts with.</summary>
    public const string Opening = "payments.opening";

    /// <summary>The booking that takes an opening figure back; its source id is the reversal row.</summary>
    public const string OpeningReversal = "payments.opening_reversal";

    /// <summary>Cash taken to the bank or fetched from it. Cash moved between two tills has no entry.</summary>
    public const string Transfer = "payments.transfer";

    /// <summary>The booking that takes such a transfer back; its source id is the reversal row.</summary>
    public const string TransferReversal = "payments.transfer_reversal";

    /// <summary>Money the owner put into the company or took out of it.</summary>
    public const string OwnerMoney = "payments.owner_money";

    /// <summary>The booking that takes the owner's money back; its source id is the reversal row.</summary>
    public const string OwnerMoneyReversal = "payments.owner_money_reversal";

    /// <summary>Money paid to a supplier for goods received.</summary>
    public const string SupplierPayment = "payments.supplier_payment";

    /// <summary>The booking that takes such a payment back; its source id is the reversal row.</summary>
    public const string SupplierPaymentReversal = "payments.supplier_payment_reversal";

    /// <summary>Money received on a customer order before its invoice.</summary>
    public const string Advance = "payments.advance";

    /// <summary>Advance money given back to the customer.</summary>
    public const string AdvanceRefund = "payments.advance_refund";

    /// <summary>The booking that undoes a received or given-back advance; its source id is the reversal row.</summary>
    public const string AdvanceReversal = "payments.advance_reversal";

    /// <summary>Advance money used to pay an invoice.</summary>
    public const string AdvanceApplication = "payments.advance_application";

    /// <summary>
    /// The booking that takes advance money back from an invoice. Not <see cref="AdvanceReversal"/>: a refused posting is retried by its
    /// source type, and the two are stored with different events.
    /// </summary>
    public const string AdvanceUnapply = "payments.advance_unapply";

    /// <summary>A customer's debt from before the company started keeping money here.</summary>
    public const string OpeningReceivable = "payments.opening_receivable";

    /// <summary>The booking that takes such a debt back; its source id is the counter-row.</summary>
    public const string OpeningReceivableReversal = "payments.opening_receivable_reversal";

    /// <summary>Money a customer had paid in advance before the company started keeping money here.</summary>
    public const string OpeningAdvance = "payments.opening_advance";

    /// <summary>The booking that takes such an advance back; its source id is the counter-row.</summary>
    public const string OpeningAdvanceReversal = "payments.opening_advance_reversal";

    /// <summary>What the company owed a supplier before it started keeping money here.</summary>
    public const string OpeningPayable = "payments.opening_payable";

    /// <summary>The booking that takes such a debt back; its source id is the counter-row.</summary>
    public const string OpeningPayableReversal = "payments.opening_payable_reversal";
}
