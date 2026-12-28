using ErpCore.Infrastructure.Persistence;
using ErpCore.SharedKernel;

namespace ErpCore.Modules.Ledger.Infrastructure;

/// <summary>The key of an <see cref="AccountDay"/>; the database makes it, as the rows are written by <see cref="JournalTotalsSql"/>.</summary>
internal readonly record struct AccountDayId(Guid Value) : IStronglyTypedId;

/// <summary>The key of a <see cref="SourceDay"/>, made as the one above.</summary>
internal readonly record struct SourceDayId(Guid Value) : IStronglyTypedId;

/// <summary>What the journal holds for one account on one day. A sum of the journal, never a source: <see cref="JournalTotalsSql"/>.</summary>
internal sealed class AccountDay : ITenantOwned
{
    public AccountDayId Id { get; private set; }

    public TenantId TenantId { get; private set; }

    public DateOnly Date { get; private set; }

    public string AccountCode { get; private set; } = string.Empty;

    public decimal Debit { get; private set; }

    public decimal Credit { get; private set; }

    public long Lines { get; private set; }
}

/// <summary>How many entries of one kind of document the journal holds on one day, and the fingerprint of those documents.</summary>
internal sealed class SourceDay : ITenantOwned
{
    public SourceDayId Id { get; private set; }

    public TenantId TenantId { get; private set; }

    public DateOnly Date { get; private set; }

    public string SourceType { get; private set; } = string.Empty;

    /// <summary>Whether the entries had a line on a stock account, as the roles stood when they were written.</summary>
    public bool HasStockLine { get; private set; }

    public long Entries { get; private set; }

    /// <summary>The sum of the random half of the documents' ids: two equal sets have equal sums, whatever their order.</summary>
    public decimal Fingerprint { get; private set; }
}
