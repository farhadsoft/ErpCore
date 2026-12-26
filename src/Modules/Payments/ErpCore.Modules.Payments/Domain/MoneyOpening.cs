using ErpCore.Infrastructure.Persistence;
using ErpCore.Modules.Payments.Contracts;
using ErpCore.SharedKernel;

namespace ErpCore.Modules.Payments.Domain;

/// <summary>The strongly typed id of one opening figure (rule 6).</summary>
internal readonly record struct MoneyOpeningId(Guid Value) : IStronglyTypedId, IComparable<MoneyOpeningId>
{
    public static MoneyOpeningId New() => new(Guid.CreateVersion7());

    public int CompareTo(MoneyOpeningId other) => Value.CompareTo(other.Value);

    public override string ToString() => Value.ToString();
}

/// <summary>
/// The cash a till held, or the money in the bank, at the start of <see cref="Date"/>. A till's row is also its start date: while it
/// stands, no cash of that till is dated earlier. Append-only: a wrong figure is taken back by a second row on the same date, and entered
/// again.
/// </summary>
internal sealed class MoneyOpening : ITenantOwned
{
    private MoneyOpening()
    {
    }

    public MoneyOpeningId Id { get; private set; }

    public TenantId TenantId { get; private set; }

    /// <summary>One of <see cref="PaymentMethods.OfOpenings"/>.</summary>
    public string Method { get; private set; } = string.Empty;

    /// <summary>The till's shop; null for the bank and for the till of a company without a shop.</summary>
    public Guid? WarehouseId { get; private set; }

    /// <summary>The shop's name as it was then.</summary>
    public string? WarehouseName { get; private set; }

    public DateOnly Date { get; private set; }

    /// <summary>Zero is a figure too: an empty till that starts on this day.</summary>
    public decimal Amount { get; private set; }

    public string Currency { get; private set; } = string.Empty;

    /// <summary>The row this one takes back. The database holds the two to one date, method, currency and amount.</summary>
    public MoneyOpeningId? ReversesId { get; private set; }

    /// <summary>Why the figure was taken back. Free text that may name a person, so the audit trail stores no copy of it.</summary>
    [Sensitive]
    public string? Reason { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public Guid CreatedBy { get; private set; }

    public static MoneyOpening Record(
        TenantId tenantId,
        string method,
        (Guid Id, string Name)? shop,
        DateOnly date,
        Money amount,
        DateTimeOffset now,
        Guid createdBy) => new()
    {
        Id = MoneyOpeningId.New(),
        TenantId = tenantId,
        Method = method,
        WarehouseId = shop?.Id,
        WarehouseName = shop?.Name,
        Date = date,
        Amount = amount.Amount,
        Currency = amount.Currency.Code,
        CreatedAt = now,
        CreatedBy = createdBy,
    };

    /// <summary>The row that takes this one back: the same in everything, the date included, and exactly the opposite amount.</summary>
    public MoneyOpening Reverse(string reason, DateTimeOffset now, Guid reversedBy) => new()
    {
        Id = MoneyOpeningId.New(),
        TenantId = TenantId,
        Method = Method,
        WarehouseId = WarehouseId,
        WarehouseName = WarehouseName,
        Date = Date,
        Amount = -Amount,
        Currency = Currency,
        ReversesId = Id,
        Reason = reason,
        CreatedAt = now,
        CreatedBy = reversedBy,
    };
}
