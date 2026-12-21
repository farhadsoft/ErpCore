using ErpCore.Infrastructure.Persistence;
using ErpCore.SharedKernel;

namespace ErpCore.Modules.Payments.Domain;

/// <summary>The strongly typed id of one payment (rule 6).</summary>
internal readonly record struct PaymentId(Guid Value) : IStronglyTypedId, IComparable<PaymentId>
{
    public static PaymentId New() => new(Guid.CreateVersion7());

    public int CompareTo(PaymentId other) => Value.CompareTo(other.Value);

    public override string ToString() => Value.ToString();
}

/// <summary>
/// One payment against one invoice: cash or bank in, receivables down. It is a financial record, so the table is append-only and a
/// mistake is corrected by a later counter-entry rather than an edit.
/// </summary>
internal sealed class Payment : ITenantOwned
{
    private Payment()
    {
    }

    public PaymentId Id { get; private set; }

    public TenantId TenantId { get; private set; }

    public Guid InvoiceId { get; private set; }

    public DateOnly PaymentDate { get; private set; }

    public string Method { get; private set; } = string.Empty;

    public decimal Amount { get; private set; }

    public string Currency { get; private set; } = string.Empty;

    public DateTimeOffset CreatedAt { get; private set; }

    public Guid? CreatedBy { get; private set; }

    public static Payment Record(
        TenantId tenantId,
        Guid invoiceId,
        DateOnly paymentDate,
        string method,
        decimal amount,
        Currency currency,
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
        CreatedAt = now,
        CreatedBy = createdBy,
    };
}
