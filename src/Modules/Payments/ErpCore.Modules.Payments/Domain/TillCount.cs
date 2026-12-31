using ErpCore.Infrastructure.Persistence;
using ErpCore.SharedKernel;

namespace ErpCore.Modules.Payments.Domain;

/// <summary>The strongly typed id of one count of a till (rule 6).</summary>
internal readonly record struct TillCountId(Guid Value) : IStronglyTypedId, IComparable<TillCountId>
{
    public static TillCountId New() => new(Guid.CreateVersion7());

    public int CompareTo(TillCountId other) => Value.CompareTo(other.Value);

    public override string ToString() => Value.ToString();
}

/// <summary>The strongly typed id of the reason of one count (rule 6).</summary>
internal readonly record struct TillCountReasonId(Guid Value) : IStronglyTypedId, IComparable<TillCountReasonId>
{
    public static TillCountReasonId New() => new(Guid.CreateVersion7());

    public int CompareTo(TillCountReasonId other) => Value.CompareTo(other.Value);

    public override string ToString() => Value.ToString();
}

/// <summary>
/// What a person counted in a till, and what the program said was in it at that moment (decision 208). It moves no money: the till, the
/// journal and the reports do not read it. Append-only: a wrong count stays, and the till is counted again.
/// </summary>
internal sealed class TillCount : ITenantOwned
{
    private TillCount()
    {
    }

    public TillCountId Id { get; private set; }

    public TenantId TenantId { get; private set; }

    /// <summary>The till's shop; null for the till of a company without a shop.</summary>
    public Guid? WarehouseId { get; private set; }

    /// <summary>The shop's name as it was then.</summary>
    public string? WarehouseName { get; private set; }

    /// <summary>The company's day of the count.</summary>
    public DateOnly Date { get; private set; }

    public decimal Counted { get; private set; }

    /// <summary>Below zero when more cash was paid out than was ever recorded coming in.</summary>
    public decimal Expected { get; private set; }

    public string Currency { get; private set; } = string.Empty;

    public DateTimeOffset CreatedAt { get; private set; }

    public Guid CreatedBy { get; private set; }

    /// <summary>Above zero there is more in the till than the program says, below zero less.</summary>
    public decimal Difference => Counted - Expected;

    public static TillCount Record(
        TenantId tenantId,
        (Guid Id, string Name)? shop,
        DateOnly date,
        decimal counted,
        decimal expected,
        Currency currency,
        DateTimeOffset now,
        Guid createdBy) => new()
    {
        Id = TillCountId.New(),
        TenantId = tenantId,
        WarehouseId = shop?.Id,
        WarehouseName = shop?.Name,
        Date = date,
        Counted = counted,
        Expected = expected,
        Currency = currency.Code,
        CreatedAt = now,
        CreatedBy = createdBy,
    };
}

/// <summary>
/// Why a count and the program differ, said by the person who counted. A row of its own, because it comes after the count and a count
/// never changes. Append-only, one per count.
/// </summary>
internal sealed class TillCountReason : ITenantOwned
{
    private TillCountReason()
    {
    }

    public TillCountReasonId Id { get; private set; }

    public TenantId TenantId { get; private set; }

    public TillCountId CountId { get; private set; }

    /// <summary>Free text that may name a person, so the audit trail stores no copy of it.</summary>
    [Sensitive]
    public string Reason { get; private set; } = string.Empty;

    public DateTimeOffset CreatedAt { get; private set; }

    public Guid CreatedBy { get; private set; }

    public static TillCountReason Give(TillCount count, string reason, DateTimeOffset now, Guid createdBy) => new()
    {
        Id = TillCountReasonId.New(),
        TenantId = count.TenantId,
        CountId = count.Id,
        Reason = reason,
        CreatedAt = now,
        CreatedBy = createdBy,
    };
}
