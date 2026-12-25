using ErpCore.SharedKernel;

namespace ErpCore.Modules.Sales.Application;

/// <summary>The company's VAT status as the settings screen reads and records it (GH #89, step 3).</summary>
internal interface IVatStatusService
{
    /// <summary>The status today, since when, and the next recorded day on which it changes. Null without a company.</summary>
    Task<VatStatusToday?> GetTodayAsync(CancellationToken cancellationToken);

    /// <summary>Every recorded row, the latest effective date first, and of one date the latest recorded first.</summary>
    Task<IReadOnlyList<VatStatusEntry>> ListAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Appends one row under the exclusive status lock, so it never lands between a posting's check of the status and its commit.
    /// </summary>
    Task<Result<VatStatusEntry>> RecordAsync(DateOnly effectiveFrom, bool isVatPayer, CancellationToken cancellationToken);
}

internal sealed record VatStatusToday(
    DateOnly Today,
    bool IsVatPayer,
    DateOnly? Since,
    DateOnly? NextFrom);

/// <summary><c>Replaced</c>: a later record with the same effective date counts instead of this one.</summary>
internal sealed record VatStatusEntry(
    Guid Id,
    DateOnly EffectiveFrom,
    bool IsVatPayer,
    DateTimeOffset RecordedAt,
    Guid? RecordedBy,
    bool Replaced);
