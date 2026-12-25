namespace ErpCore.Modules.Ledger.Contracts;

/// <summary>
/// What a module has recorded that the journal should have an entry for. Every module that publishes a message the ledger posts from
/// answers for its own documents; the ledger takes away what it has booked and warns about the rest. Read-only, for the current company.
/// </summary>
public interface IJournalDueQuery
{
    /// <summary>
    /// The documents recorded before <paramref name="before"/> that should have an entry. One that rightly has none is left out: a
    /// document that posts nothing, a transfer, a stock issue its invoice books. <paramref name="from"/> spares a second read of what
    /// is known to be booked: what was recorded earlier may be left out, except stock counts, which are always all answered.
    /// </summary>
    Task<IReadOnlyList<JournalDue>> DueAsync(DateTimeOffset? from, DateTimeOffset before, CancellationToken cancellationToken);
}

/// <summary>
/// One document, or one stock movement, that should be in the journal. <paramref name="Message"/> is the type of the integration event
/// published for it. <paramref name="RecordedAt"/> is the clock time it was recorded at, never a date somebody chose.
/// </summary>
/// <param name="Message">The integration event the ledger posts it from.</param>
/// <param name="SourceType">One of <see cref="LedgerSourceTypes"/>.</param>
/// <param name="SourceId">The id the entry carries as its source.</param>
/// <param name="RecordedAt">When it was recorded.</param>
/// <param name="Number">The document's number, when it has one.</param>
/// <param name="IsCount">A stock count's difference: those from before counts were posted have no entry and never will.</param>
public sealed record JournalDue(
    Type Message,
    string SourceType,
    Guid SourceId,
    DateTimeOffset RecordedAt,
    string? Number = null,
    bool IsCount = false);

/// <summary>
/// How long a document may be without its journal entry. Both limits stand here, so that the stock report has stopped calling a count
/// "being posted" by the time the warning names it.
/// </summary>
public static class JournalDelay
{
    /// <summary>
    /// The stock report counts a stock count without an entry as still being posted for this long. After it, the count is "not in the
    /// journal": it was recorded before counts were posted, or its message was given up on without a recorded failure.
    /// </summary>
    public static readonly TimeSpan Pending = TimeSpan.FromMinutes(10);

    /// <summary>A document without an entry for this long is warned about.</summary>
    public static readonly TimeSpan Warning = TimeSpan.FromMinutes(15);
}
