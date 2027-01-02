using ErpCore.SharedKernel;

namespace ErpCore.Modules.Payments.Application;

/// <summary>
/// One row of an order's money, or money given back from an old advance, which has no order. <paramref name="Amount"/> is its effect on what is held, as in the payment list: positive for money
/// taken, negative for money given back, and the opposite for the undo of either.
/// </summary>
internal sealed record AdvanceView(
    Guid Id,
    Guid? OrderId,
    string Kind,
    DateOnly Date,
    string Method,
    decimal Amount,
    string Currency,
    Guid? WarehouseId,
    Guid? ReversesId,
    string? Reason,
    Guid EmployeeId,
    string EmployeeName,
    DateTimeOffset CreatedAt,
    Guid CreatedBy,
    Guid? ReversedById = null,
    Guid? OpeningAdvanceId = null);

/// <summary>Advance money of an order or of an old advance used on one invoice, or the taking back of that use (negative).</summary>
internal sealed record AdvanceApplicationView(
    Guid Id,
    Guid? OrderId,
    Guid InvoiceId,
    DateOnly Date,
    decimal Amount,
    Guid? ReversesId,
    string? Reason,
    DateTimeOffset CreatedAt,
    Guid CreatedBy,
    Guid? ReversedById = null,
    Guid? OpeningAdvanceId = null);

/// <summary>The money of one order: what is held, how much more may be taken, and the rows, newest first.</summary>
internal sealed record OrderAdvancesView(
    Guid OrderId,
    string Currency,
    decimal Held,
    decimal CanTake,
    IReadOnlyList<AdvanceView> Rows,
    IReadOnlyList<AdvanceApplicationView> Applications);

/// <summary>Money taken on an order. Without a date it is today's.</summary>
internal sealed record AdvanceInput(Guid OrderId, string? Date, string? Method, decimal Amount, Guid? WarehouseId, Guid? EmployeeId);

/// <summary>Money given back from an order, always with today's date.</summary>
internal sealed record AdvanceRefundInput(Guid OrderId, string? Method, decimal Amount, string? Reason, Guid? WarehouseId, Guid? EmployeeId);

/// <summary>Money taken in advance on customer orders: take it, give it back, undo a wrong row of either, take it back from an invoice, read it.</summary>
internal interface IAdvanceService
{
    Task<Result<AdvanceView>> TakeAsync(AdvanceInput input, CancellationToken cancellationToken);

    Task<Result<AdvanceView>> GiveBackAsync(AdvanceRefundInput input, CancellationToken cancellationToken);

    Task<Result<AdvanceView>> UndoAsync(Guid id, string? reason, CancellationToken cancellationToken);

    /// <summary>Takes the money an invoice used back to its order: the invoice owes it again and the order holds it again.</summary>
    Task<Result<AdvanceApplicationView>> TakeBackAsync(Guid applicationId, string? reason, CancellationToken cancellationToken);

    Task<Result<OrderAdvancesView>> ReadAsync(Guid orderId, CancellationToken cancellationToken);
}
