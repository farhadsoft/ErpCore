using ErpCore.Infrastructure.Persistence;
using ErpCore.SharedKernel;

namespace ErpCore.Modules.Payments.Domain;

/// <summary>The strongly typed id of a company's start date (rule 6).</summary>
internal readonly record struct CompanyMoneyStartId(Guid Value) : IStronglyTypedId, IComparable<CompanyMoneyStartId>
{
    public static CompanyMoneyStartId New() => new(Guid.CreateVersion7());

    public int CompareTo(CompanyMoneyStartId other) => Value.CompareTo(other.Value);

    public override string ToString() => Value.ToString();
}

/// <summary>
/// The day from whose start the company keeps its bank, its cards and its supplier debts here; one row per company. A till has a date of
/// its own, the one of its <see cref="MoneyOpening"/>. It changes only while nothing was entered that relies on it.
/// </summary>
internal sealed class CompanyMoneyStart : ITenantOwned
{
    private CompanyMoneyStart()
    {
    }

    public CompanyMoneyStartId Id { get; private set; }

    public TenantId TenantId { get; private set; }

    public DateOnly StartDate { get; private set; }

    public DateTimeOffset SetAt { get; private set; }

    public Guid SetBy { get; private set; }

    public static CompanyMoneyStart Create(TenantId tenantId, DateOnly date, DateTimeOffset now, Guid setBy) => new()
    {
        Id = CompanyMoneyStartId.New(),
        TenantId = tenantId,
        StartDate = date,
        SetAt = now,
        SetBy = setBy,
    };

    public void Move(DateOnly date, DateTimeOffset now, Guid setBy)
    {
        StartDate = date;
        SetAt = now;
        SetBy = setBy;
    }
}
