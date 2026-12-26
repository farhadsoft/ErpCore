using ErpCore.Infrastructure.Persistence;
using ErpCore.SharedKernel;
using Microsoft.AspNetCore.Identity;

namespace ErpCore.Modules.Payments.Domain;

/// <summary>The strongly typed id of one advance row (rule 6).</summary>
internal readonly record struct OrderAdvanceId(Guid Value) : IStronglyTypedId, IComparable<OrderAdvanceId>
{
    public static OrderAdvanceId New() => new(Guid.CreateVersion7());

    public int CompareTo(OrderAdvanceId other) => Value.CompareTo(other.Value);

    public override string ToString() => Value.ToString();
}

/// <summary>
/// Money taken from the buyer of a customer order before its invoice, or given back from it; <see cref="Kind"/> says which. Append-only:
/// a row recorded by mistake is taken back by a second row of its kind that names it and carries the amount negative.
/// </summary>
internal sealed class OrderAdvance : ITenantOwned
{
    private OrderAdvance()
    {
    }

    public OrderAdvanceId Id { get; private set; }

    public TenantId TenantId { get; private set; }

    public Guid OrderId { get; private set; }

    /// <summary>The order's customer. It cannot change once the order has a row here.</summary>
    public Guid CustomerId { get; private set; }

    /// <summary>The order's shop, which the row belongs to whatever till the money went through. It cannot change either.</summary>
    public Guid OrderWarehouseId { get; private set; }

    /// <summary>One of <see cref="Contracts.AdvanceKinds"/>.</summary>
    public string Kind { get; private set; } = string.Empty;

    public DateOnly Date { get; private set; }

    public string Method { get; private set; } = string.Empty;

    public decimal Amount { get; private set; }

    public string Currency { get; private set; } = string.Empty;

    /// <summary>The till the money went through; a bank row keeps the order's shop.</summary>
    public Guid? WarehouseId { get; private set; }

    /// <summary>The row this one takes back. The database holds the two to one order, kind, currency, method and amount.</summary>
    public OrderAdvanceId? ReversesId { get; private set; }

    /// <summary>Why the money was given back, or the row taken back. Free text that may name a person, so the audit trail stores no copy of it.</summary>
    [Sensitive]
    public string? Reason { get; private set; }

    /// <summary>The employee the row is stamped with; an undo keeps the original's.</summary>
    public Guid EmployeeId { get; private set; }

    /// <summary>The employee's name as it was then: a rename later never changes it.</summary>
    [PersonalData]
    public string EmployeeName { get; private set; } = string.Empty;

    public DateTimeOffset CreatedAt { get; private set; }

    public Guid CreatedBy { get; private set; }

    public static OrderAdvance Record(
        TenantId tenantId,
        Guid orderId,
        Guid customerId,
        Guid orderWarehouseId,
        string kind,
        DateOnly date,
        string method,
        Money amount,
        Guid? till,
        string? reason,
        Guid employeeId,
        string employeeName,
        DateTimeOffset now,
        Guid createdBy) => new()
    {
        Id = OrderAdvanceId.New(),
        TenantId = tenantId,
        OrderId = orderId,
        CustomerId = customerId,
        OrderWarehouseId = orderWarehouseId,
        Kind = kind,
        Date = date,
        Method = method,
        Amount = amount.Amount,
        Currency = amount.Currency.Code,
        WarehouseId = till,
        Reason = reason,
        EmployeeId = employeeId,
        EmployeeName = employeeName,
        CreatedAt = now,
        CreatedBy = createdBy,
    };

    /// <summary>The row that takes this one back: the same in everything but the date, and exactly the opposite amount.</summary>
    public OrderAdvance Reverse(DateOnly date, string reason, DateTimeOffset now, Guid reversedBy) => new()
    {
        Id = OrderAdvanceId.New(),
        TenantId = TenantId,
        OrderId = OrderId,
        CustomerId = CustomerId,
        OrderWarehouseId = OrderWarehouseId,
        Kind = Kind,
        Date = date,
        Method = Method,
        Amount = -Amount,
        Currency = Currency,
        WarehouseId = WarehouseId,
        ReversesId = Id,
        Reason = reason,
        EmployeeId = EmployeeId,
        EmployeeName = EmployeeName,
        CreatedAt = now,
        CreatedBy = reversedBy,
    };
}
