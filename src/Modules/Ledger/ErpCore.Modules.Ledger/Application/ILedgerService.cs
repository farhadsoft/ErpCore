using ErpCore.SharedKernel;

namespace ErpCore.Modules.Ledger.Application;

/// <summary>The ledger as the endpoints use it: the chart, the roles, the trial balance, the cards, and the corrections.</summary>
internal interface ILedgerService
{
    Task<Result<IReadOnlyList<AccountView>>> ListAccountsAsync(CancellationToken cancellationToken);

    Task<Result<AccountView>> CreateAccountAsync(AccountInput input, CancellationToken cancellationToken);

    Task<Result<AccountView>> UpdateAccountAsync(string code, AccountUpdate input, CancellationToken cancellationToken);

    Task<Result<IReadOnlyList<RoleView>>> ListRolesAsync(CancellationToken cancellationToken);

    Task<Result<RoleView>> SetRoleAsync(string role, string accountCode, CancellationToken cancellationToken);

    Task<Result<TrialBalanceView>> TrialBalanceAsync(DateOnly? from, DateOnly? to, CancellationToken cancellationToken);

    Task<Result<AccountCardView>> AccountCardAsync(string code, DateOnly? from, DateOnly? to, int limit, CancellationToken cancellationToken);

    Task<Result<EntryView>> EntryAsync(Guid id, CancellationToken cancellationToken);

    Task<Result<EntryView>> ReverseAsync(Guid id, DateOnly date, CancellationToken cancellationToken);

    /// <summary>
    /// The entries one posted document produced: its own entry (source type and id on the unique source index) and the chain of
    /// reversals that follows it, oldest first. A draft, a posting still in the queue, or a refused one has none yet.
    /// </summary>
    Task<Result<IReadOnlyList<EntryView>>> EntriesForSourceAsync(string sourceType, Guid sourceId, CancellationToken cancellationToken);

    Task<Result<IReadOnlyList<PostingFailureView>>> ListFailuresAsync(bool unresolvedOnly, CancellationToken cancellationToken);

    /// <summary>Re-posts a recorded failure after the chart was fixed; success sets its resolution.</summary>
    Task<Result<PostingFailureView>> RetryAsync(Guid failureId, CancellationToken cancellationToken);
}

internal sealed record AccountInput(string Code, string Name, string Type, string? ParentCode);

internal sealed record AccountUpdate(string Name, bool IsActive);

internal sealed record AccountView(Guid Id, string Code, string Name, string Type, string? ParentCode, bool IsActive);

internal sealed record RoleView(string Role, string AccountCode);

internal sealed record TrialBalanceRow(string Code, string Name, decimal Debit, decimal Credit, decimal Balance);

internal sealed record TrialBalanceView(
    IReadOnlyList<TrialBalanceRow> Rows,
    decimal TotalDebit,
    decimal TotalCredit,
    int UnresolvedPostingFailures,
    string Currency);

internal sealed record CardRow(Guid EntryId, DateOnly Date, string Description, decimal Debit, decimal Credit, decimal Balance);

internal sealed record AccountCardView(string Code, string Name, IReadOnlyList<CardRow> Rows, decimal Balance, string Currency);

internal sealed record EntryLineView(int LineNo, string AccountCode, string AccountName, decimal Debit, decimal Credit);

internal sealed record EntryView(
    Guid Id,
    DateOnly Date,
    string Description,
    string SourceType,
    Guid SourceEventId,
    Guid? ReversesEntryId,
    IReadOnlyList<EntryLineView> Lines,
    decimal TotalDebit,
    decimal TotalCredit,
    string Currency);

internal sealed record PostingFailureView(
    Guid Id,
    string SourceType,
    Guid SourceEventId,
    string ErrorCode,
    string ErrorMessage,
    DateTimeOffset OccurredAt,
    DateTimeOffset? ResolvedAt);
