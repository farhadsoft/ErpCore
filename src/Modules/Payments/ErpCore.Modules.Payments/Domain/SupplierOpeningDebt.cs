using ErpCore.Infrastructure.Persistence;
using ErpCore.SharedKernel;

namespace ErpCore.Modules.Payments.Domain;

/// <summary>The strongly typed id of one opening debt to a supplier (rule 6).</summary>
internal readonly record struct SupplierOpeningDebtId(Guid Value) : IStronglyTypedId, IComparable<SupplierOpeningDebtId>
{
    public static SupplierOpeningDebtId New() => new(Guid.CreateVersion7());

    public int CompareTo(SupplierOpeningDebtId other) => Value.CompareTo(other.Value);

    public override string ToString() => Value.ToString();
}

/// <summary>
/// What the company already owed a supplier on its start date, one figure per supplier. Append-only: a wrong figure is taken back by a
/// second row on the same date, and typed again.
/// </summary>
internal sealed class SupplierOpeningDebt : ITenantOwned
{
    private SupplierOpeningDebt()
    {
    }

    public SupplierOpeningDebtId Id { get; private set; }

    public TenantId TenantId { get; private set; }

    public Guid SupplierId { get; private set; }

    public decimal Amount { get; private set; }

    public string Currency { get; private set; } = string.Empty;

    /// <summary>The company's start date as it was when the debt was typed: the date of its entry, and of the entry that takes it back.</summary>
    public DateOnly EntryDate { get; private set; }

    /// <summary>The row this one takes back. The database holds the two to one supplier, date, currency and amount.</summary>
    public SupplierOpeningDebtId? ReversesDebtId { get; private set; }

    /// <summary>Why the debt was taken back. Free text that may name a person, so the audit trail stores no copy of it.</summary>
    [Sensitive]
    public string? Reason { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public Guid CreatedBy { get; private set; }

    public static SupplierOpeningDebt Record(
        TenantId tenantId, Guid supplierId, Money amount, DateOnly entryDate, DateTimeOffset now, Guid createdBy) => new()
    {
        Id = SupplierOpeningDebtId.New(),
        TenantId = tenantId,
        SupplierId = supplierId,
        Amount = amount.Amount,
        Currency = amount.Currency.Code,
        EntryDate = entryDate,
        CreatedAt = now,
        CreatedBy = createdBy,
    };

    /// <summary>The row that takes this one back: the same in everything, the entry date included, and exactly the opposite amount.</summary>
    public SupplierOpeningDebt Reverse(string reason, DateTimeOffset now, Guid reversedBy) => new()
    {
        Id = SupplierOpeningDebtId.New(),
        TenantId = TenantId,
        SupplierId = SupplierId,
        Amount = -Amount,
        Currency = Currency,
        EntryDate = EntryDate,
        ReversesDebtId = Id,
        Reason = reason,
        CreatedAt = now,
        CreatedBy = reversedBy,
    };
}
