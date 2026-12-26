using ErpCore.SharedKernel;

namespace ErpCore.Modules.Payments.Application;

/// <summary>The body of an opening figure: a till's cash or the money in the bank. The bank's date is the company's.</summary>
internal sealed record OpeningInput(string? Method, decimal Amount, string? Date = null, Guid? WarehouseId = null);

/// <summary>One opening figure or the row that takes it back, whose amount is negative.</summary>
internal sealed record OpeningView(
    Guid Id,
    string Method,
    Guid? WarehouseId,
    string? WarehouseName,
    DateOnly Date,
    decimal Amount,
    string Currency,
    Guid? ReversesId,
    Guid? ReversedById,
    string? Reason,
    string Books,
    DateTimeOffset CreatedAt,
    Guid CreatedBy);

/// <summary>The company's start date, null until it is set, and every opening figure, newest first.</summary>
internal sealed record OpeningsView(DateOnly? StartDate, string Currency, IReadOnlyList<OpeningView> Rows);

/// <summary>
/// The day a company starts to keep its money here and what it had then. Each figure is written once; a wrong one is taken back and written
/// again.
/// </summary>
internal interface IOpeningService
{
    Task<Result<OpeningsView>> ReadAsync(CancellationToken cancellationToken);

    /// <summary>Sets the company's date, or moves it while no figure and no row relies on it.</summary>
    Task<Result<DateOnly>> SetStartAsync(string? date, CancellationToken cancellationToken);

    Task<Result<OpeningView>> RecordAsync(OpeningInput input, CancellationToken cancellationToken);

    Task<Result<OpeningView>> ReverseAsync(Guid id, string? reason, CancellationToken cancellationToken);
}
