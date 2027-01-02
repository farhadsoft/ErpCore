using ErpCore.Modules.Payments.Contracts;
using ErpCore.SharedKernel;

namespace ErpCore.Modules.Payments.Application;

/// <summary>
/// The kinds of row the payment list and its file hold: money of an invoice, and money of a customer order before its invoice. An undo has
/// a kind of its own, so a reader that keeps one kind never mixes money that moved with a correction; the net money needs all of them. A
/// client reads a row without a kind (an old replayed answer) as a payment.
/// </summary>
internal static class PaymentKinds
{
    public const string Payment = "payment";

    public const string Refund = "refund";

    public const string PaymentUndo = "payment_undo";

    public const string RefundUndo = "refund_undo";

    public const string Advance = "advance";

    public const string AdvanceRefund = "advance_refund";

    public const string AdvanceUndo = "advance_undo";

    public const string AdvanceRefundUndo = "advance_refund_undo";

    /// <summary>Whether a row that is no undo is money taken in; otherwise it is money given back.</summary>
    public static bool IsTaken(string kind) => kind is Payment or Advance;
}

/// <summary>
/// What a payment or a refund looks like to its own endpoints; amounts stay decimal until the wire layer turns them into strings. A
/// refund carries its refund date in <see cref="PaymentDate"/> and a NEGATIVE amount, so a reader that adds the column gets the net money.
/// An undone row names its undo in <see cref="ReversedById"/>; the undo has the kind of an undo, names the row in <see cref="ReversesId"/>, has the
/// opposite sign and says why. A row of a customer order's money names the order and its customer instead of an invoice. A payment of an
/// old debt names no invoice either: it carries the debt, the old document number and the customer; money
/// given back from an old advance names no order and carries the advance the same way. The fields from
/// <see cref="ReversesId"/> on are optional because an answer stored before them is still replayed.
/// </summary>
internal sealed record PaymentView(
    Guid Id,
    Guid? InvoiceId,
    DateOnly PaymentDate,
    string Method,
    decimal Amount,
    string Currency,
    DateTimeOffset CreatedAt,
    Guid? CreatedBy,
    string Kind,
    Guid? WarehouseId,
    Guid? ReversesId = null,
    Guid? ReversedById = null,
    string? Reason = null,
    Guid? EmployeeId = null,
    string? EmployeeName = null,
    Guid? OrderId = null,
    string? OrderNumber = null,
    Guid? CustomerId = null,
    Guid? OpeningDebtId = null,
    string? OldNumber = null,
    string? CustomerName = null,
    Guid? OpeningAdvanceId = null);

/// <summary>Money of one customer order: what it holds, or what its invoices used of it on a day.</summary>
internal sealed record OrderAmount(Guid OrderId, string? Number, Guid CustomerId, decimal Amount);

/// <summary>An advance from the old program: it has a customer and an old document, and no order.</summary>
internal sealed record OpeningAdvanceAmount(Guid Id, string Number, Guid CustomerId, decimal Amount);

/// <summary>The customer orders that hold money at the end of <paramref name="Date"/>, and the old advances that stand then.</summary>
internal sealed record HeldMoney(
    DateOnly Date, string Currency, IReadOnlyList<OrderAmount> Orders, IReadOnlyList<OpeningAdvanceAmount> OpeningAdvances);

/// <summary>The body of a payment: which invoice or old debt, when, how, how much, and the till and the employee when the request names them.</summary>
internal sealed record PaymentInput(
    Guid? InvoiceId,
    DateOnly? PaymentDate,
    string Method,
    decimal Amount,
    Guid? WarehouseId = null,
    Guid? EmployeeId = null,
    Guid? OpeningDebtId = null)
{
    private const string AmountMessage = "An amount is a decimal string with at most two decimals.";

    private const string DateMessage = "A payment date is yyyy-MM-dd.";

    /// <summary>The refusal of an amount that cannot be read; it says nothing of the date (GH #1411).</summary>
    public static readonly Error AmountUnreadable = new("payments.amount_format", AmountMessage)
    {
        Fields = new Dictionary<string, IReadOnlyList<string>> { ["/amount"] = [AmountMessage] },
    };

    /// <summary>The refusal of a date that cannot be read, and of a date left out by a member who has to send one.</summary>
    public static readonly Error DateUnreadable = new("payments.date_invalid", DateMessage)
    {
        Fields = new Dictionary<string, IReadOnlyList<string>> { ["/paymentDate"] = [DateMessage] },
    };

    /// <summary>Both at once: one code can name only the amount, so the fields name the two.</summary>
    public static readonly Error AmountAndDateUnreadable = new("payments.amount_format", $"{AmountMessage} {DateMessage}")
    {
        Fields = new Dictionary<string, IReadOnlyList<string>> { ["/amount"] = [AmountMessage], ["/paymentDate"] = [DateMessage] },
    };
}

/// <summary>
/// The body of a refund. The date stays as the request sent it, because whether one may be sent at all depends on the method: cash is
/// given back with the company's today, written by the server.
/// </summary>
internal sealed record RefundInput(
    Guid InvoiceId,
    string? RefundDate,
    string Method,
    decimal Amount,
    Guid? WarehouseId = null,
    Guid? EmployeeId = null);

/// <summary>The body of an undo, as the request sent it: the service owns the rules for the date and the reason.</summary>
internal sealed record ReversalInput(Guid Id, string? Date, string? Reason);

/// <summary>The last row of a page of the payment list: the next page starts behind it in the order date, time entered, id.</summary>
internal sealed record PaymentCursor(DateOnly Date, DateTimeOffset CreatedAt, Guid Id);

/// <summary>One page of the payment list; <see cref="Next"/> is null on the last one.</summary>
internal sealed record PaymentPage(IReadOnlyList<PaymentView> Rows, PaymentCursor? Next);

internal interface IPaymentsService
{
    Task<Result<PaymentView>> RecordAsync(PaymentInput input, CancellationToken cancellationToken);

    /// <summary>Gives money back to the buyer of an invoice that owes them, up to what it owes and what was paid.</summary>
    Task<Result<PaymentView>> RecordRefundAsync(RefundInput input, CancellationToken cancellationToken);

    /// <summary>Takes a wrongly recorded payment back with a second row, unless money was given back that would then have no cover.</summary>
    Task<Result<PaymentView>> ReverseAsync(ReversalInput input, CancellationToken cancellationToken);

    /// <summary>Takes a wrongly recorded refund back with a second row; the buyer is owed the money again.</summary>
    Task<Result<PaymentView>> ReverseRefundAsync(ReversalInput input, CancellationToken cancellationToken);

    /// <summary>
    /// The payments and refunds and, unless one invoice is asked for, the money of customer orders, newest date first; <paramref name="from"/> and <paramref name="to"/> bound that date, inclusive.
    /// </summary>
    Task<Result<IReadOnlyList<PaymentView>>> ListAsync(
        Guid? invoiceId,
        CancellationToken cancellationToken,
        DateOnly? from = null,
        DateOnly? to = null,
        Guid? openingDebtId = null,
        string? method = null);

    /// <summary>
    /// The rows of <see cref="ListAsync"/> behind <paramref name="after"/>, at most <paramref name="size"/> of them. A page is short
    /// only when it is the last one, also for a member limited to some shops.
    /// </summary>
    Task<Result<PaymentPage>> ListPageAsync(
        int size,
        PaymentCursor? after,
        CancellationToken cancellationToken,
        Guid? invoiceId = null,
        DateOnly? from = null,
        DateOnly? to = null,
        Guid? openingDebtId = null,
        string? method = null);

    /// <summary>
    /// What the rows of <see cref="ListAsync"/> with the same filters add up to, by method. A member limited to some shops gets the sum
    /// of the rows that member sees.
    /// </summary>
    Task<Result<MethodTotals>> TotalsAsync(
        CancellationToken cancellationToken,
        Guid? invoiceId = null,
        DateOnly? from = null,
        DateOnly? to = null,
        Guid? openingDebtId = null,
        string? method = null);

    /// <summary>
    /// The money recorded for one date (yyyy-MM-dd, the company's today when null), of one till or, without
    /// <paramref name="warehouseId"/>, of the whole company.
    /// </summary>
    Task<Result<DayTotals>> DayTotalsAsync(string? date, Guid? warehouseId, CancellationToken cancellationToken);

    /// <summary>
    /// What each customer order holds at the end of a date (yyyy-MM-dd, the company's today when null). A member limited to some shops
    /// sees their orders; over all shops the sum is the balance of the account of customer advances.
    /// </summary>
    Task<Result<HeldMoney>> HeldAsync(string? date, CancellationToken cancellationToken);

    Task<Result<ReceivableInfo>> ReceivableAsync(Guid invoiceId, CancellationToken cancellationToken);
}
