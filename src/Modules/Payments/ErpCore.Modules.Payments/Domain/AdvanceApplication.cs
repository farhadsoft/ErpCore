using ErpCore.Infrastructure.Persistence;
using ErpCore.SharedKernel;

namespace ErpCore.Modules.Payments.Domain;

/// <summary>The strongly typed id of one advance application (rule 6).</summary>
internal readonly record struct AdvanceApplicationId(Guid Value) : IStronglyTypedId, IComparable<AdvanceApplicationId>
{
    public static AdvanceApplicationId New() => new(Guid.CreateVersion7());

    public int CompareTo(AdvanceApplicationId other) => Value.CompareTo(other.Value);

    public override string ToString() => Value.ToString();
}

/// <summary>
/// Advance money of an order used on one posted invoice made from it. No money moves, so there is no method and no till. Append-only: a
/// use is taken back by a second row that names it and carries the amount negative. Posting the invoice writes the use.
/// </summary>
internal sealed class AdvanceApplication : ITenantOwned
{
    private AdvanceApplication()
    {
    }

    public AdvanceApplicationId Id { get; private set; }

    public TenantId TenantId { get; private set; }

    public Guid OrderId { get; private set; }

    public Guid InvoiceId { get; private set; }

    public DateOnly Date { get; private set; }

    public decimal Amount { get; private set; }

    public string Currency { get; private set; } = string.Empty;

    /// <summary>The row this one takes back. The database holds the two to one order, invoice, currency and amount.</summary>
    public AdvanceApplicationId? ReversesId { get; private set; }

    /// <summary>Why the use was taken back; null on the use itself.</summary>
    [Sensitive]
    public string? Reason { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public Guid CreatedBy { get; private set; }

    public static AdvanceApplication Record(
        TenantId tenantId,
        Guid orderId,
        Guid invoiceId,
        DateOnly date,
        Money amount,
        DateTimeOffset now,
        Guid createdBy) => new()
    {
        Id = AdvanceApplicationId.New(),
        TenantId = tenantId,
        OrderId = orderId,
        InvoiceId = invoiceId,
        Date = date,
        Amount = amount.Amount,
        Currency = amount.Currency.Code,
        CreatedAt = now,
        CreatedBy = createdBy,
    };

    /// <summary>The row that takes this use back: the same order and invoice, and exactly the opposite amount.</summary>
    public AdvanceApplication Reverse(DateOnly date, string reason, DateTimeOffset now, Guid reversedBy) => new()
    {
        Id = AdvanceApplicationId.New(),
        TenantId = TenantId,
        OrderId = OrderId,
        InvoiceId = InvoiceId,
        Date = date,
        Amount = -Amount,
        Currency = Currency,
        ReversesId = Id,
        Reason = reason,
        CreatedAt = now,
        CreatedBy = reversedBy,
    };
}
