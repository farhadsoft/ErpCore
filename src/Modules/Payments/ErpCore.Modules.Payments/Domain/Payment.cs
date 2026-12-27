using ErpCore.Infrastructure.Persistence;
using ErpCore.SharedKernel;
using Microsoft.AspNetCore.Identity;

namespace ErpCore.Modules.Payments.Domain;

/// <summary>The strongly typed id of one payment (rule 6).</summary>
internal readonly record struct PaymentId(Guid Value) : IStronglyTypedId, IComparable<PaymentId>
{
    public static PaymentId New() => new(Guid.CreateVersion7());

    public int CompareTo(PaymentId other) => Value.CompareTo(other.Value);

    public override string ToString() => Value.ToString();
}

/// <summary>
/// One payment against one invoice or one old debt: cash, card or bank in, receivables down. It is a financial record, so the table is append-only and a
/// mistake is corrected by a later counter-entry rather than an edit: a second row that names this one and carries the amount negative.
/// </summary>
internal sealed class Payment : ITenantOwned
{
    private Payment()
    {
    }

    public PaymentId Id { get; private set; }

    public TenantId TenantId { get; private set; }

    /// <summary>The invoice paid; null when the money pays an old debt. A row names exactly one of the two.</summary>
    public Guid? InvoiceId { get; private set; }

    /// <summary>The old debt paid; null when the money pays an invoice.</summary>
    public CustomerOpeningDebtId? OpeningDebtId { get; private set; }

    public DateOnly PaymentDate { get; private set; }

    public string Method { get; private set; } = string.Empty;

    public decimal Amount { get; private set; }

    public string Currency { get; private set; } = string.Empty;

    /// <summary>
    /// The till: the shop that took the money, which is not always the invoice's shop. A bank payment keeps the invoice's, and has none on
    /// an old debt. Null also for a company without a warehouse, and for a payment recorded before the till was kept.
    /// </summary>
    public Guid? WarehouseId { get; private set; }

    /// <summary>The payment this row takes back; null on a payment. The database holds the two rows to one invoice or debt, currency, method and amount.</summary>
    public PaymentId? ReversesPaymentId { get; private set; }

    /// <summary>Why the payment was taken back. Free text that may name a person, so the audit trail stores no copy of it.</summary>
    [Sensitive]
    public string? Reason { get; private set; }

    /// <summary>The employee the payment is stamped with; an undo keeps the original's. Null on a row recorded before employees existed.</summary>
    public Guid? EmployeeId { get; private set; }

    /// <summary>The employee's name as it was then: a rename later never changes it.</summary>
    [PersonalData]
    public string? EmployeeName { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public Guid? CreatedBy { get; private set; }

    /// <summary>A payment against an invoice.</summary>
    public static Payment Record(
        TenantId tenantId,
        Guid invoiceId,
        DateOnly paymentDate,
        string method,
        decimal amount,
        Currency currency,
        Guid? warehouseId,
        Guid employeeId,
        string employeeName,
        DateTimeOffset now,
        Guid? createdBy) => new()
    {
        Id = PaymentId.New(),
        TenantId = tenantId,
        InvoiceId = invoiceId,
        PaymentDate = paymentDate,
        Method = method,
        Amount = amount,
        Currency = currency.Code,
        WarehouseId = warehouseId,
        EmployeeId = employeeId,
        EmployeeName = employeeName,
        CreatedAt = now,
        CreatedBy = createdBy,
    };

    /// <summary>A payment against an old debt.</summary>
    public static Payment RecordOnDebt(
        TenantId tenantId,
        CustomerOpeningDebtId openingDebtId,
        DateOnly paymentDate,
        string method,
        decimal amount,
        Currency currency,
        Guid? warehouseId,
        Guid employeeId,
        string employeeName,
        DateTimeOffset now,
        Guid? createdBy) => new()
    {
        Id = PaymentId.New(),
        TenantId = tenantId,
        OpeningDebtId = openingDebtId,
        PaymentDate = paymentDate,
        Method = method,
        Amount = amount,
        Currency = currency.Code,
        WarehouseId = warehouseId,
        EmployeeId = employeeId,
        EmployeeName = employeeName,
        CreatedAt = now,
        CreatedBy = createdBy,
    };

    /// <summary>The row that takes this payment back: the same invoice or debt, method, currency and till, and exactly the opposite amount.</summary>
    public Payment Reverse(DateOnly date, string reason, DateTimeOffset now, Guid reversedBy) => new()
    {
        Id = PaymentId.New(),
        TenantId = TenantId,
        InvoiceId = InvoiceId,
        OpeningDebtId = OpeningDebtId,
        PaymentDate = date,
        Method = Method,
        Amount = -Amount,
        Currency = Currency,
        WarehouseId = WarehouseId,
        EmployeeId = EmployeeId,
        EmployeeName = EmployeeName,
        ReversesPaymentId = Id,
        Reason = reason,
        CreatedAt = now,
        CreatedBy = reversedBy,
    };
}
