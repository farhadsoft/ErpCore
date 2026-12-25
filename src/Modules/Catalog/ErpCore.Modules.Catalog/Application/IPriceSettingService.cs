using ErpCore.SharedKernel;

namespace ErpCore.Modules.Catalog.Application;

/// <summary>
/// The price-setting document, draft side (GH #775 PR B1): create, read, change and delete a draft, the journal, and the company's
/// back-dating switch. Posting and unposting are PR B2. Prices travel as decimal strings with at most four decimals.
/// </summary>
internal interface IPriceSettingService
{
    Task<Result<IReadOnlyList<PriceSettingRow>>> ListAsync(DateOnly? from, DateOnly? to, CancellationToken cancellationToken);

    Task<Result<PriceSettingView>> GetAsync(Guid id, CancellationToken cancellationToken);

    Task<Result<PriceSettingView>> CreateAsync(PriceSettingInput input, CancellationToken cancellationToken);

    Task<Result<PriceSettingView>> UpdateAsync(Guid id, PriceSettingInput input, CancellationToken cancellationToken);

    Task<Result> DeleteAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>
    /// Posts a draft: writes its prices into the lists, takes the number, and freezes the document (GH #775 PR B2).
    /// <paramref name="version"/> is the draft's as the caller saw it: a draft changed since is refused.
    /// </summary>
    Task<Result<PriceSettingView>> PostAsync(Guid id, int? version, CancellationToken cancellationToken);

    /// <summary>Unposts a posted document: puts back what it replaced, or removes what it added, unless a later price replaced one of its rows.</summary>
    Task<Result<PriceSettingView>> UnpostAsync(Guid id, CancellationToken cancellationToken);

    Task<Result<PriceSettingsView>> GetSettingsAsync(CancellationToken cancellationToken);

    Task<Result<PriceSettingsView>> SetSettingsAsync(PriceSettingsInput input, CancellationToken cancellationToken);
}

/// <summary>The body of a draft. <c>Version</c> is read from the draft and sent back on a change; a create needs none.</summary>
internal sealed record PriceSettingInput(
    DateOnly? DocumentDate,
    string? Comment,
    bool? ZeroPricesOff,
    IReadOnlyList<Guid>? PriceListIds,
    IReadOnlyList<PriceSettingLineInput>? Lines,
    int? Version);

/// <summary>The optional body of a post: the version of the draft the caller saw. Without one nothing is compared.</summary>
internal sealed record PriceSettingPostInput(int? Version = null);

internal sealed record PriceSettingLineInput(Guid ProductId, IReadOnlyList<PriceSettingCellInput>? Cells);

internal sealed record PriceSettingCellInput(Guid PriceListId, string? NewUnitPrice);

internal sealed record PriceSettingRow(
    Guid Id,
    string? Number,
    DateOnly DocumentDate,
    string Status,
    string Comment,
    Guid? CreatedBy,
    int ListCount,
    int ProductCount);

internal sealed record PriceSettingView(
    Guid Id,
    string? Number,
    DateOnly DocumentDate,
    string Status,
    string Comment,
    bool ZeroPricesOff,
    Guid? CreatedBy,
    DateTimeOffset CreatedAt,
    DateTimeOffset? PostedAt,
    DateTimeOffset? UnpostedAt,
    int Version,
    IReadOnlyList<PriceSettingListView> Lists,
    IReadOnlyList<PriceSettingLineView> Lines);

internal sealed record PriceSettingListView(Guid PriceListId, string Name, int Position);

internal sealed record PriceSettingLineView(
    Guid ProductId,
    string Code,
    string Name,
    string UnitCode,
    IReadOnlyList<PriceSettingCellView> Cells);

internal sealed record PriceSettingCellView(Guid PriceListId, string? NewUnitPrice);

internal sealed record PriceSettingsInput(bool? AllowPastDates);

internal sealed record PriceSettingsView(bool AllowPastDates);
