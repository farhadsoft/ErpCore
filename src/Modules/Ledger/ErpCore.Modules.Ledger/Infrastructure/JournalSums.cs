using ErpCore.Infrastructure.Tenancy;
using Microsoft.EntityFrameworkCore;

namespace ErpCore.Modules.Ledger.Infrastructure;

/// <summary>
/// Where a report's sums come from, decided here and nowhere else: the day totals when the last comparison found them equal to the
/// journal, and in every other case (different, not compared yet, could not be compared) the journal itself, slower and always right.
/// One instance serves one request and decides once, so a report never mixes the two.
/// </summary>
internal sealed class JournalSums(LedgerDbContext db, ITenantContext tenant, JournalTotalsStatus status)
{
    private bool? _fromDays;

    /// <summary>Whether this request reads the day totals.</summary>
    public bool FromDays => _fromDays ??= tenant.Current is { } company && status.IsClean(company);

    /// <summary>Debit and credit with their day and account: one row per account and day, or one per journal line.</summary>
    public IQueryable<JournalSum> Dated() => FromDays
        ? Days()
        : from line in db.JournalLines.AsNoTracking()
          join entry in db.JournalEntries.AsNoTracking() on line.EntryId equals entry.Id
          select new JournalSum
          {
              Date = entry.Date, AccountCode = line.AccountCode, Debit = line.Debit, Credit = line.Credit, Lines = 1L,
          };

    /// <summary>The same rows for a sum over all days. The journal's lines do not know their day, so <see cref="JournalSum.Date"/> is not filled.</summary>
    public IQueryable<JournalSum> Undated() => FromDays
        ? Days()
        : db.JournalLines.AsNoTracking().Select(line => new JournalSum
        {
            AccountCode = line.AccountCode, Debit = line.Debit, Credit = line.Credit, Lines = 1L,
        });

    private IQueryable<JournalSum> Days() =>
        db.AccountDays.AsNoTracking().Select(day => new JournalSum
        {
            Date = day.Date, AccountCode = day.AccountCode, Debit = day.Debit, Credit = day.Credit, Lines = day.Lines,
        });
}

/// <summary>What <see cref="JournalSums"/> gives a report to add up.</summary>
internal sealed class JournalSum
{
    public DateOnly Date { get; init; }

    public required string AccountCode { get; init; }

    public decimal Debit { get; init; }

    public decimal Credit { get; init; }

    /// <summary>How many journal lines are in it.</summary>
    public long Lines { get; init; }
}
