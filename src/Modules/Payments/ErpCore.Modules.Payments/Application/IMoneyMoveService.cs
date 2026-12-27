using ErpCore.SharedKernel;

namespace ErpCore.Modules.Payments.Application;

/// <summary>
/// The body of a transfer, as the request sent it. <see cref="FromNoShop"/> names the cash that was recorded without a shop, which a
/// missing <see cref="FromWarehouseId"/> alone does not.
/// </summary>
internal sealed record TransferInput(
    string? Date,
    string? FromMethod,
    Guid? FromWarehouseId,
    bool FromNoShop,
    string? ToMethod,
    Guid? ToWarehouseId,
    decimal Amount,
    Guid? EmployeeId = null,
    string? Comment = null);

/// <summary>The body of the owner's money: <see cref="Direction"/> is <c>in</c> or <c>out</c>.</summary>
internal sealed record OwnerMoneyInput(
    string? Date,
    string? Direction,
    string? Method,
    Guid? WarehouseId,
    decimal Amount,
    Guid? EmployeeId = null,
    string? Comment = null);

/// <summary>What a list of moves is narrowed to; every part is optional and the dates are inclusive.</summary>
internal sealed record MoveFilter(DateOnly? From, DateOnly? To, Guid? WarehouseId);

/// <summary>Which way the owner's money went.</summary>
internal static class OwnerDirections
{
    public const string In = "in";

    public const string Out = "out";
}

/// <summary>What the answers of a transfer and of the owner's money have in common; an undo carries its amount negative.</summary>
internal sealed record MoveDetails(
    Guid Id,
    string Number,
    DateOnly Date,
    decimal Amount,
    string Currency,
    Guid EmployeeId,
    string EmployeeName,
    string? Comment,
    Guid? ReversesId,
    Guid? ReversedById,
    string? Reason,
    string Books,
    DateTimeOffset CreatedAt,
    Guid CreatedBy);

/// <summary>One end of a move: a till, the cash of no shop, or the bank.</summary>
internal sealed record MoneyPlace(string Method, Guid? WarehouseId, string? WarehouseName);

internal sealed record TransferView(MoveDetails Details, MoneyPlace From, MoneyPlace To);

internal sealed record OwnerMoneyView(MoveDetails Details, string Direction, MoneyPlace Place);

/// <summary>Money that changes its place without being earned or spent: recorded once, taken back by a second row, never edited.</summary>
internal interface IMoneyMoveService
{
    Task<Result<TransferView>> TransferAsync(TransferInput input, CancellationToken cancellationToken);

    Task<Result<TransferView>> ReverseTransferAsync(ReversalInput input, CancellationToken cancellationToken);

    Task<Result<IReadOnlyList<TransferView>>> ListTransfersAsync(MoveFilter filter, CancellationToken cancellationToken);

    Task<Result<OwnerMoneyView>> RecordOwnerAsync(OwnerMoneyInput input, CancellationToken cancellationToken);

    Task<Result<OwnerMoneyView>> ReverseOwnerAsync(ReversalInput input, CancellationToken cancellationToken);

    Task<Result<IReadOnlyList<OwnerMoneyView>>> ListOwnerAsync(MoveFilter filter, CancellationToken cancellationToken);
}
