using ErpCore.Modules.Payments.Contracts;
using ErpCore.SharedKernel;

namespace ErpCore.Modules.Payments.Application;

/// <summary>
/// The kinds of row the payment list and its file hold. An undo has a kind of its own, so a reader that keeps one kind never mixes money
/// that moved with a correction; the net money needs all four. A client reads a row without a kind (an old replayed answer) as a payment.
/// </summary>
internal static class PaymentKinds
{
    public const string Payment = "payment";

    public const string Refund = "refund";

    public const string PaymentUndo = "payment_undo";

    public const string RefundUndo = "refund_undo";
}

/// <summary>
/// What a payment or a refund looks like to its own endpoints; amounts stay decimal until the wire layer turns them into strings. A
/// refund carries its refund date in <see cref="PaymentDate"/> and a NEGATIVE amount, so a reader that adds the column gets the net money.
/// An undone row names its undo in <see cref="ReversedById"/>; the undo has the kind of an undo, names the row in <see cref="ReversesId"/>, has the
/// opposite sign and says why. The last five are optional because an answer stored before them is still replayed.
/// </summary>
internal sealed record PaymentView(
    Guid Id,
    Guid InvoiceId,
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
    string? EmployeeName = null);

/// <summary>The body of a payment: which invoice, when, how, how much, and the till and the employee when the request names them.</summary>
internal sealed record PaymentInput(
    Guid InvoiceId,
    DateOnly? PaymentDate,
    string Method,
    decimal Amount,
    Guid? WarehouseId = null,
    Guid? EmployeeId = null)
{
    /// <summary>The refusal of an amount or a date that cannot be read, and of a date left out by a member who has to send one.</summary>
    public static readonly Error FormatInvalid = new(
        "payments.amount_format",
        "An amount is a decimal string and a payment date is yyyy-MM-dd.");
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

internal interface IPaymentsService
{
    Task<Result<PaymentView>> RecordAsync(PaymentInput input, CancellationToken cancellationToken);

    /// <summary>Gives money back to the buyer of an invoice that owes them, up to what it owes and what was paid.</summary>
    Task<Result<PaymentView>> RecordRefundAsync(RefundInput input, CancellationToken cancellationToken);

    /// <summary>Takes a wrongly recorded payment back with a second row, unless money was given back that would then have no cover.</summary>
    Task<Result<PaymentView>> ReverseAsync(ReversalInput input, CancellationToken cancellationToken);

    /// <summary>Takes a wrongly recorded refund back with a second row; the buyer is owed the money again.</summary>
    Task<Result<PaymentView>> ReverseRefundAsync(ReversalInput input, CancellationToken cancellationToken);

    /// <summary>The payments and refunds, newest date first; <paramref name="from"/> and <paramref name="to"/> bound that date, inclusive.</summary>
    Task<Result<IReadOnlyList<PaymentView>>> ListAsync(
        Guid? invoiceId,
        CancellationToken cancellationToken,
        DateOnly? from = null,
        DateOnly? to = null);

    /// <summary>
    /// The money recorded for one date (yyyy-MM-dd, the company's today when null), of one till or, without
    /// <paramref name="warehouseId"/>, of the whole company.
    /// </summary>
    Task<Result<DayTotals>> DayTotalsAsync(string? date, Guid? warehouseId, CancellationToken cancellationToken);

    Task<Result<ReceivableInfo>> ReceivableAsync(Guid invoiceId, CancellationToken cancellationToken);
}
