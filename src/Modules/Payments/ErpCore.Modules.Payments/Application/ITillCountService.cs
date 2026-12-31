using ErpCore.SharedKernel;

namespace ErpCore.Modules.Payments.Application;

/// <summary>
/// One count of a till. <see cref="Difference"/> is counted less expected. <see cref="CanGiveReason"/> is true for the person who counted,
/// while a difference has no reason yet.
/// </summary>
internal sealed record TillCountView(
    Guid Id,
    Guid? WarehouseId,
    string? WarehouseName,
    DateOnly Date,
    decimal Counted,
    decimal Expected,
    decimal Difference,
    string Currency,
    string? Reason,
    bool CanGiveReason,
    DateTimeOffset CreatedAt,
    Guid CreatedBy);

/// <summary>One page of the counts, newest first; <see cref="Next"/> is null on the last one.</summary>
internal sealed record TillCountPage(IReadOnlyList<TillCountView> Rows, PaymentCursor? Next);

/// <summary>Compares the cash a person counted with what the till should hold, and keeps both. No money moves.</summary>
internal interface ITillCountService
{
    /// <summary>Saves what was counted in the till beside what the program says is in it now.</summary>
    /// <param name="counted">As the wire carries it: the refusals name the till, so the text is read after the till is known.</param>
    Task<Result<TillCountView>> CountAsync(Guid? warehouseId, string? counted, CancellationToken cancellationToken);

    /// <summary>Says once why the count and the program differ.</summary>
    Task<Result<TillCountView>> GiveReasonAsync(Guid id, string? reason, CancellationToken cancellationToken);

    /// <summary>The counts the caller may see: all of a till whose cash they may see, else their own.</summary>
    Task<Result<TillCountPage>> ListAsync(Guid? warehouseId, int size, PaymentCursor? after, CancellationToken cancellationToken);
}
