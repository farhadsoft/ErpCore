using ErpCore.Infrastructure.Persistence;
using ErpCore.SharedKernel;

namespace ErpCore.Modules.Payments.Domain;

/// <summary>The strongly typed id of one old debt (rule 6).</summary>
internal readonly record struct CustomerOpeningDebtId(Guid Value) : IStronglyTypedId, IComparable<CustomerOpeningDebtId>
{
    public static CustomerOpeningDebtId New() => new(Guid.CreateVersion7());

    public int CompareTo(CustomerOpeningDebtId other) => Value.CompareTo(other.Value);

    public override string ToString() => Value.ToString();
}

/// <summary>
/// What a customer already owed on the company's start date for a document from before this system: not a sale of this system, so it has no
/// place among the invoices, in sales figures or in numbering. Append-only: a wrong debt is taken back by a second row on the same date, and
/// typed again.
/// </summary>
internal sealed class CustomerOpeningDebt : ITenantOwned
{
    private CustomerOpeningDebt()
    {
    }

    public CustomerOpeningDebtId Id { get; private set; }

    public TenantId TenantId { get; private set; }

    public Guid CustomerId { get; private set; }

    /// <summary>The number of the old document, as the company's earlier books wrote it.</summary>
    public string OldNumber { get; private set; } = string.Empty;

    public DateOnly DocumentDate { get; private set; }

    public DateOnly? DueDate { get; private set; }

    public decimal Amount { get; private set; }

    public string Currency { get; private set; } = string.Empty;

    /// <summary>The company's start date as it was when the debt was typed: the date of its entry, and of the entry that takes it back.</summary>
    public DateOnly EntryDate { get; private set; }

    /// <summary>The row this one takes back. The database holds the two to one customer, date, currency and amount.</summary>
    public CustomerOpeningDebtId? ReversesDebtId { get; private set; }

    /// <summary>Why the debt was taken back. Free text that may name a person, so the audit trail stores no copy of it.</summary>
    [Sensitive]
    public string? Reason { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public Guid CreatedBy { get; private set; }

    public static CustomerOpeningDebt Record(
        TenantId tenantId,
        Guid customerId,
        string oldNumber,
        DateOnly documentDate,
        DateOnly? dueDate,
        Money amount,
        DateOnly entryDate,
        DateTimeOffset now,
        Guid createdBy) => new()
    {
        Id = CustomerOpeningDebtId.New(),
        TenantId = tenantId,
        CustomerId = customerId,
        OldNumber = oldNumber,
        DocumentDate = documentDate,
        DueDate = dueDate,
        Amount = amount.Amount,
        Currency = amount.Currency.Code,
        EntryDate = entryDate,
        CreatedAt = now,
        CreatedBy = createdBy,
    };

    /// <summary>The row that takes this one back: the same in everything, the entry date included, and exactly the opposite amount.</summary>
    public CustomerOpeningDebt Reverse(string reason, DateTimeOffset now, Guid reversedBy) => new()
    {
        Id = CustomerOpeningDebtId.New(),
        TenantId = TenantId,
        CustomerId = CustomerId,
        OldNumber = OldNumber,
        DocumentDate = DocumentDate,
        DueDate = DueDate,
        Amount = -Amount,
        Currency = Currency,
        EntryDate = EntryDate,
        ReversesDebtId = Id,
        Reason = reason,
        CreatedAt = now,
        CreatedBy = reversedBy,
    };
}
