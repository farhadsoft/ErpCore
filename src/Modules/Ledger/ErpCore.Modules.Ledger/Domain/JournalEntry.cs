using ErpCore.Infrastructure.Persistence;
using ErpCore.SharedKernel;

namespace ErpCore.Modules.Ledger.Domain;

/// <summary>
/// A balanced double-entry journal entry. Entries are append-only: there is no way to change one after it was created
/// (architecture rule 7). A correction is a reversal (storno) entry made with <see cref="Reverse"/>.
///
/// Every entry names what produced it: <see cref="SourceType"/> (<c>sales.invoice</c>, <c>inventory.movement</c>, …) and
/// <see cref="SourceEventId"/> (the invoice's or movement's id). The pair is unique per company, which is what makes a redelivered
/// event idempotent: the second attempt finds the entry instead of writing a second one.
/// </summary>
internal sealed class JournalEntry : ITenantOwned
{
    private JournalEntry()
    {
        Lines = [];
        Description = string.Empty;
        SourceType = string.Empty;
    }

    private JournalEntry(
        JournalEntryId id,
        TenantId tenantId,
        DateOnly date,
        JournalLine[] lines,
        JournalEntryId? reversesEntryId,
        string description,
        string sourceType,
        Guid sourceEventId,
        DateTimeOffset postedAt)
    {
        Id = id;
        TenantId = tenantId;
        Date = date;
        Lines = lines;
        ReversesEntryId = reversesEntryId;
        Description = description;
        SourceType = sourceType;
        SourceEventId = sourceEventId;
        PostedAt = postedAt;
    }

    public JournalEntryId Id { get; private set; }

    public TenantId TenantId { get; private set; }

    public DateOnly Date { get; private set; }

    /// <summary>The entry's lines; they are stored as their own rows and this is the shape the posting builds.</summary>
    public IReadOnlyList<JournalLine> Lines { get; private set; }

    /// <summary>The entry this one reverses, when it is a storno entry.</summary>
    public JournalEntryId? ReversesEntryId { get; private set; }

    public string Description { get; private set; }

    public string SourceType { get; private set; }

    public Guid SourceEventId { get; private set; }

    public DateTimeOffset PostedAt { get; private set; }

    public static Result<JournalEntry> Create(
        TenantId tenantId,
        DateOnly date,
        IReadOnlyList<JournalLine> lines,
        string description,
        string sourceType,
        Guid sourceEventId,
        DateTimeOffset postedAt)
    {
        ArgumentNullException.ThrowIfNull(lines);

        if (string.IsNullOrWhiteSpace(description) || description.Length > 200)
        {
            return Fail("ledger.description_invalid", "An entry describes what it posts, in up to 200 characters.");
        }

        if (string.IsNullOrWhiteSpace(sourceType) || sourceType.Length > 40 || sourceEventId == Guid.Empty)
        {
            return Fail("ledger.source_invalid", "An entry names the document that produced it.");
        }

        if (lines.Count < 2)
        {
            return Fail("ledger.too_few_lines", "A journal entry needs at least two lines.");
        }

        if (lines.Select(line => line.Currency).Distinct().Count() != 1)
        {
            return Fail("ledger.currency_mismatch", "All amounts of a journal entry must be in one currency.");
        }

        if (lines.Any(line => line.Debit < 0m || line.Credit < 0m))
        {
            return Fail("ledger.negative_amount", "Debit and credit amounts cannot be negative; use the opposite side.");
        }

        if (lines.Any(line => line.Debit != 0m && line.Credit != 0m))
        {
            return Fail("ledger.line_on_both_sides", "A line is either a debit or a credit, not both.");
        }

        var debit = lines.Sum(line => line.Debit);
        var credit = lines.Sum(line => line.Credit);
        if (debit != credit)
        {
            return Fail("ledger.unbalanced", $"Debits ({debit}) and credits ({credit}) must be equal.");
        }

        return Result.Success(new JournalEntry(
            JournalEntryId.New(),
            tenantId,
            date,
            [.. lines],
            reversesEntryId: null,
            description,
            sourceType,
            sourceEventId,
            postedAt));
    }

    /// <summary>Creates the storno entry: every line with debit and credit swapped, linked back to this entry.</summary>
    public JournalEntry Reverse(DateOnly date) => Reverse(date, DateTimeOffset.UtcNow);

    /// <summary>The same, with the caller's clock so the journal's own timestamps are deterministic in a test.</summary>
    public JournalEntry Reverse(DateOnly date, DateTimeOffset postedAt) => Reverse(date, postedAt, $"Reversal of entry {Id.Value}");

    /// <summary>The same, with the text the caller wrote (the ledger writes it in the company's language).</summary>
    public JournalEntry Reverse(DateOnly date, DateTimeOffset postedAt, string description) =>
        new(
            JournalEntryId.New(),
            TenantId,
            date,
            [.. Lines.Select(line => line.Mirror())],
            Id,
            description,
            $"{SourceType}.reversal",
            Id.Value,
            postedAt);

    /// <summary>
    /// The storno entry a document of its own asks for (a reversed payment), so it is found by that document and not by this entry.
    /// <paramref name="linked"/> is false when this entry already has the one reversal that may point at it.
    /// </summary>
    public JournalEntry Reverse(DateOnly date, DateTimeOffset postedAt, string description, string sourceType, Guid sourceEventId, bool linked) =>
        new(
            JournalEntryId.New(),
            TenantId,
            date,
            [.. Lines.Select(line => line.Mirror())],
            linked ? Id : null,
            description,
            sourceType,
            sourceEventId,
            postedAt);

    private static Result<JournalEntry> Fail(string code, string message) => Result.Failure<JournalEntry>(new Error(code, message));
}
