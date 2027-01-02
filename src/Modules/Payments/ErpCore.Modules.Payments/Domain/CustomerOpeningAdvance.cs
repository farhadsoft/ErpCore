using ErpCore.Infrastructure.Persistence;
using ErpCore.SharedKernel;

namespace ErpCore.Modules.Payments.Domain;

/// <summary>The strongly typed id of one old advance (rule 6).</summary>
internal readonly record struct CustomerOpeningAdvanceId(Guid Value) : IStronglyTypedId, IComparable<CustomerOpeningAdvanceId>
{
    public static CustomerOpeningAdvanceId New() => new(Guid.CreateVersion7());

    public int CompareTo(CustomerOpeningAdvanceId other) => Value.CompareTo(other.Value);

    public override string ToString() => Value.ToString();
}

/// <summary>
/// Money a customer had paid before the company's start date for goods not yet delivered, brought from the earlier books. It belongs to no
/// order, shop or till: the money itself is inside the opening figures. Append-only: a wrong advance is taken back by a second row on the
/// same date, and typed again.
/// </summary>
internal sealed class CustomerOpeningAdvance : ITenantOwned
{
    private CustomerOpeningAdvance()
    {
    }

    public CustomerOpeningAdvanceId Id { get; private set; }

    public TenantId TenantId { get; private set; }

    public Guid CustomerId { get; private set; }

    /// <summary>The number of the old document, or the words that stand for an advance without one.</summary>
    public string OldNumber { get; private set; } = string.Empty;

    public DateOnly DocumentDate { get; private set; }

    public decimal Amount { get; private set; }

    public string Currency { get; private set; } = string.Empty;

    /// <summary>The company's start date as it was when the advance was typed: the date of its entry, and of the entry that takes it back.</summary>
    public DateOnly EntryDate { get; private set; }

    /// <summary>The row this one takes back. The database holds the two to one customer, date, currency and amount.</summary>
    public CustomerOpeningAdvanceId? ReversesId { get; private set; }

    /// <summary>Why the advance was taken back. Free text that may name a person, so the audit trail stores no copy of it.</summary>
    [Sensitive]
    public string? Reason { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public Guid CreatedBy { get; private set; }

    public static CustomerOpeningAdvance Record(
        TenantId tenantId,
        Guid customerId,
        string oldNumber,
        DateOnly documentDate,
        Money amount,
        DateOnly entryDate,
        DateTimeOffset now,
        Guid createdBy) => new()
    {
        Id = CustomerOpeningAdvanceId.New(),
        TenantId = tenantId,
        CustomerId = customerId,
        OldNumber = oldNumber,
        DocumentDate = documentDate,
        Amount = amount.Amount,
        Currency = amount.Currency.Code,
        EntryDate = entryDate,
        CreatedAt = now,
        CreatedBy = createdBy,
    };

    /// <summary>The row that takes this one back: the same in everything, the entry date included, and exactly the opposite amount.</summary>
    public CustomerOpeningAdvance Reverse(string reason, DateTimeOffset now, Guid reversedBy) => new()
    {
        Id = CustomerOpeningAdvanceId.New(),
        TenantId = TenantId,
        CustomerId = CustomerId,
        OldNumber = OldNumber,
        DocumentDate = DocumentDate,
        Amount = -Amount,
        Currency = Currency,
        EntryDate = EntryDate,
        ReversesId = Id,
        Reason = reason,
        CreatedAt = now,
        CreatedBy = reversedBy,
    };
}
