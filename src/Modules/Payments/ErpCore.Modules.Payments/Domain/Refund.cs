using ErpCore.Infrastructure.Persistence;
using ErpCore.SharedKernel;
using Microsoft.AspNetCore.Identity;

namespace ErpCore.Modules.Payments.Domain;

/// <summary>The strongly typed id of one refund (rule 6).</summary>
internal readonly record struct RefundId(Guid Value) : IStronglyTypedId, IComparable<RefundId>
{
    public static RefundId New() => new(Guid.CreateVersion7());

    public int CompareTo(RefundId other) => Value.CompareTo(other.Value);

    public override string ToString() => Value.ToString();
}

/// <summary>
/// Money given back to the buyer of one invoice: cash, card or bank out, receivables up. It is a record of its own, never an edit of a
/// payment, and like a payment it is append-only: a refund recorded by mistake is taken back by a second row that names this one and carries
/// the amount negative.
/// </summary>
internal sealed class Refund : ITenantOwned
{
    private Refund()
    {
    }

    public RefundId Id { get; private set; }

    public TenantId TenantId { get; private set; }

    public Guid InvoiceId { get; private set; }

    public DateOnly RefundDate { get; private set; }

    public string Method { get; private set; } = string.Empty;

    public decimal Amount { get; private set; }

    public string Currency { get; private set; } = string.Empty;

    /// <summary>
    /// The till: the shop that gave the money, which is not always the invoice's shop. A bank refund keeps the invoice's. Null for a
    /// company without a warehouse.
    /// </summary>
    public Guid? WarehouseId { get; private set; }

    /// <summary>The refund this row takes back; null on a refund. The database holds the two rows to one invoice, currency, method and amount.</summary>
    public RefundId? ReversesRefundId { get; private set; }

    /// <summary>Why the refund was taken back. Free text that may name a person, so the audit trail stores no copy of it.</summary>
    [Sensitive]
    public string? Reason { get; private set; }

    /// <summary>The employee the refund is stamped with; an undo keeps the original's. Null on a row recorded before employees existed.</summary>
    public Guid? EmployeeId { get; private set; }

    /// <summary>The employee's name as it was then: a rename later never changes it.</summary>
    [PersonalData]
    public string? EmployeeName { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    /// <summary>Who gave the money back, or took the refund back; the row always names one.</summary>
    public Guid CreatedBy { get; private set; }

    public static Refund Record(
        TenantId tenantId,
        Guid invoiceId,
        DateOnly refundDate,
        string method,
        decimal amount,
        Currency currency,
        Guid? warehouseId,
        Guid employeeId,
        string employeeName,
        DateTimeOffset now,
        Guid createdBy) => new()
    {
        Id = RefundId.New(),
        TenantId = tenantId,
        InvoiceId = invoiceId,
        RefundDate = refundDate,
        Method = method,
        Amount = amount,
        Currency = currency.Code,
        WarehouseId = warehouseId,
        EmployeeId = employeeId,
        EmployeeName = employeeName,
        CreatedAt = now,
        CreatedBy = createdBy,
    };

    /// <summary>The row that takes this refund back: the same invoice, method, currency and till, and exactly the opposite amount.</summary>
    public Refund Reverse(DateOnly date, string reason, DateTimeOffset now, Guid reversedBy) => new()
    {
        Id = RefundId.New(),
        TenantId = TenantId,
        InvoiceId = InvoiceId,
        RefundDate = date,
        Method = Method,
        Amount = -Amount,
        Currency = Currency,
        WarehouseId = WarehouseId,
        EmployeeId = EmployeeId,
        EmployeeName = EmployeeName,
        ReversesRefundId = Id,
        Reason = reason,
        CreatedAt = now,
        CreatedBy = reversedBy,
    };
}
