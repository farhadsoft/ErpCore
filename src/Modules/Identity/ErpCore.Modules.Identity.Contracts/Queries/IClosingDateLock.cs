using System.Data.Common;

namespace ErpCore.Modules.Identity.Contracts;

/// <summary>
/// The company's "closed until" date as read under the lock of <see cref="IClosingDateLock"/>; null when nothing is closed. Only that port
/// makes one, so a date read without the lock does not reach <see cref="ClosedPeriod.Refusal"/>.
/// </summary>
public readonly record struct LockedClosingDate(DateOnly? Until);

/// <summary>
/// The closing date for a command that writes a dated document. The company row stays locked <c>FOR SHARE</c> until the caller's transaction
/// ends: a closing waits for the documents in flight, and a document that comes while a closing runs or waits comes after it and reads the new date.
/// </summary>
public interface IClosingDateLock
{
    /// <summary>
    /// Reads the closing date of the current company on <paramref name="transaction"/> and holds the company row until it ends. It is the
    /// first database lock of that transaction, before any document, advisory, series or balance lock, and outside any savepoint: a
    /// rollback to a savepoint would release it. The holder must not update the company row.
    /// </summary>
    Task<LockedClosingDate> LockAsync(DbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>
    /// The same for a command that decides from what every module already wrote: it waits for the documents in flight, and a document that
    /// comes later waits for it. What is read after this call, on any connection, is therefore everything written before, and nothing is
    /// added until the transaction ends. The company row itself is not changed under it.
    /// </summary>
    Task<LockedClosingDate> LockExclusiveAsync(DbTransaction transaction, CancellationToken cancellationToken);
}
