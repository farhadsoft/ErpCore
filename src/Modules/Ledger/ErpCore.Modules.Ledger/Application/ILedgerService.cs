using ErpCore.Modules.Ledger.Contracts;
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

    /// <summary>Whether this request's trial balance is added up from a few rows of day totals, not from the whole journal.</summary>
    bool TrialBalanceIsSmall { get; }

    Task<Result<TrialBalanceView>> TrialBalanceAsync(DateOnly? from, DateOnly? to, CancellationToken cancellationToken);

    Task<Result<AccountCardView>> AccountCardAsync(
        string code,
        DateOnly? from,
        DateOnly? to,
        int offset,
        int limit,
        CancellationToken cancellationToken);

    Task<Result<EntryView>> EntryAsync(Guid id, CancellationToken cancellationToken);

    Task<Result<EntryView>> ReverseAsync(Guid id, DateOnly date, CancellationToken cancellationToken);

    /// <summary>
    /// The entries one posted document produced: its own entry (source type and id on the unique source index) and the chain of
    /// reversals that follows it, oldest first. A draft, a posting still in the queue, or a refused one has none yet.
    /// </summary>
    Task<Result<IReadOnlyList<EntryView>>> EntriesForSourceAsync(string sourceType, Guid sourceId, CancellationToken cancellationToken);

    Task<Result<IReadOnlyList<PostingFailureView>>> ListFailuresAsync(bool unresolvedOnly, CancellationToken cancellationToken);

    /// <summary>
    /// The company's documents without a journal entry after <see cref="JournalDelay.Warning"/>, the oldest first. A refused one is
    /// left out: <see cref="ListFailuresAsync"/> has it.
    /// </summary>
    Task<Result<UnpostedView>> ListUnpostedAsync(CancellationToken cancellationToken);

    /// <summary>Re-posts a recorded failure after the chart was fixed; success sets its resolution.</summary>
    Task<Result<PostingFailureView>> RetryAsync(Guid failureId, CancellationToken cancellationToken);

    /// <summary>
    /// Retries every open failure of the company, one after another. One that fails again stays open and is counted; it does not stop
    /// the others.
    /// </summary>
    Task<Result<RetryAllView>> RetryAllAsync(CancellationToken cancellationToken);
}

internal sealed record AccountInput(string Code, string Name, string Type, string? ParentCode);

internal sealed record AccountUpdate(string Name, bool IsActive);

internal sealed record AccountView(Guid Id, string Code, string Name, string Type, string? ParentCode, bool IsActive);

internal sealed record RoleView(string Role, string AccountCode);

/// <summary>
/// One account over a period. <c>Balance</c> is the period's debit minus credit; the opening and closing balances are debit positive.
/// </summary>
internal sealed record TrialBalanceRow(
    string Code,
    string Name,
    decimal Debit,
    decimal Credit,
    decimal Balance,
    decimal OpeningBalance,
    decimal ClosingBalance);

internal sealed record TrialBalanceView(
    IReadOnlyList<TrialBalanceRow> Rows,
    decimal TotalDebit,
    decimal TotalCredit,
    decimal TotalOpeningDebit,
    decimal TotalOpeningCredit,
    decimal TotalClosingDebit,
    decimal TotalClosingCredit,
    int UnresolvedPostingFailures,
    string Currency);

internal sealed record CardRow(Guid EntryId, DateOnly Date, string Description, decimal Debit, decimal Credit, decimal Balance);

/// <summary>
/// One page of an account card. The opening balance, the turnover, the closing <c>Balance</c> and <c>LineCount</c> are of the whole
/// period, whatever page <c>Rows</c> holds.
/// </summary>
internal sealed record AccountCardView(
    string Code,
    string Name,
    IReadOnlyList<CardRow> Rows,
    decimal OpeningBalance,
    decimal TotalDebit,
    decimal TotalCredit,
    decimal Balance,
    int LineCount,
    int Offset,
    int UnresolvedPostingFailures,
    string Currency);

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

/// <summary>What a retry of every open failure did: <c>Total</c> is <c>Posted</c> plus <c>Failed</c>, the ones that stay open.</summary>
internal sealed record RetryAllView(int Total, int Posted, int Failed);

/// <summary>The documents without a journal entry: how many there are, and the oldest of them.</summary>
internal sealed record UnpostedView(int Total, IReadOnlyList<UnpostedDocumentView> Documents);

internal sealed record UnpostedDocumentView(string SourceType, Guid SourceEventId, string? Number, DateTimeOffset RecordedAt);

internal sealed record PostingFailureView(
    Guid Id,
    string SourceType,
    Guid SourceEventId,
    string ErrorCode,
    string ErrorMessage,
    DateTimeOffset OccurredAt,
    DateTimeOffset? ResolvedAt);
