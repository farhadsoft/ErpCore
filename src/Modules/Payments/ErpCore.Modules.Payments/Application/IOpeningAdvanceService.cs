using ErpCore.SharedKernel;

namespace ErpCore.Modules.Payments.Application;

/// <summary>One old advance as it is typed; without a number or a date it stands for all the customer had paid.</summary>
internal sealed record OpeningAdvanceLine(Guid CustomerId, string? Number, string? DocumentDate, decimal Amount);

/// <summary>
/// One old advance that stands, or the row just written; the row that takes an advance back has a negative amount. <paramref name="Left"/>
/// is what is neither used on an invoice nor given back, <paramref name="Uses"/> are the uses that are not taken back and
/// <paramref name="GiveBacks"/> the money given back that is not undone. An answer stored before one of the three existed has none of it.
/// </summary>
internal sealed record OpeningAdvanceView(
    Guid Id,
    Guid CustomerId,
    string CustomerName,
    string Number,
    DateOnly DocumentDate,
    DateOnly EntryDate,
    decimal Amount,
    string Currency,
    Guid? ReversesId,
    string Books,
    decimal? Left = null,
    IReadOnlyList<OpeningAdvanceUseView>? Uses = null,
    IReadOnlyList<OpeningAdvanceGiveBackView>? GiveBacks = null);

/// <summary>What one invoice used of an old advance and still keeps.</summary>
internal sealed record OpeningAdvanceUseView(Guid Id, Guid InvoiceId, string InvoiceNumber, DateOnly Date, decimal Amount);

/// <summary>Money given back from an old advance: when, how, how much (positive), and the till it left.</summary>
internal sealed record OpeningAdvanceGiveBackView(Guid Id, DateOnly Date, string Method, decimal Amount, Guid? WarehouseId);

/// <summary>Money to give back from an old advance; the server dates it.</summary>
internal sealed record OpeningAdvanceRefundInput(
    Guid AdvanceId, string? Method, decimal Amount, string? Reason, Guid? WarehouseId, Guid? EmployeeId);

/// <summary>What one saving wrote, in the order it was typed.</summary>
internal sealed record OpeningAdvancesSaved(IReadOnlyList<OpeningAdvanceView> Rows);

/// <summary>
/// What customers had paid in advance before the company started to keep its books here (decision 227). Typed in batches, all or none; a
/// wrong one is taken back and typed again.
/// </summary>
internal interface IOpeningAdvanceService
{
    /// <summary>Every advance that is not taken back, of one customer or of all.</summary>
    Task<Result<IReadOnlyList<OpeningAdvanceView>>> ListAsync(Guid? customerId, CancellationToken cancellationToken);

    Task<Result<OpeningAdvancesSaved>> RecordAsync(IReadOnlyList<OpeningAdvanceLine> lines, CancellationToken cancellationToken);

    Task<Result<OpeningAdvanceView>> ReverseAsync(Guid id, string? reason, CancellationToken cancellationToken);
}

/// <summary>Pays an invoice from an old advance of its customer (decision 227). The use is taken back through <see cref="IAdvanceService"/>.</summary>
internal interface IOpeningAdvanceUses
{
    Task<Result<AdvanceApplicationView>> UseAsync(Guid advanceId, Guid invoiceId, decimal amount, CancellationToken cancellationToken);
}

/// <summary>Gives an old advance of a customer back as money (decision 227). It is undone through <see cref="IAdvanceService"/>.</summary>
internal interface IOpeningAdvanceGiveBacks
{
    Task<Result<AdvanceView>> GiveBackAsync(OpeningAdvanceRefundInput input, CancellationToken cancellationToken);
}
