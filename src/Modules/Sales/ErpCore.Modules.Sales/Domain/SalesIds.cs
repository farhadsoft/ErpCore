using ErpCore.SharedKernel;

namespace ErpCore.Modules.Sales.Domain;

internal readonly record struct SalesOrderId(Guid Value) : IStronglyTypedId, IComparable<SalesOrderId>
{
    public static SalesOrderId New() => new(Guid.CreateVersion7());

    public int CompareTo(SalesOrderId other) => Value.CompareTo(other.Value);

    public static bool operator >(SalesOrderId left, SalesOrderId right) => left.CompareTo(right) > 0;

    public static bool operator <(SalesOrderId left, SalesOrderId right) => left.CompareTo(right) < 0;
}

internal readonly record struct InvoiceId(Guid Value) : IStronglyTypedId, IComparable<InvoiceId>
{
    public static InvoiceId New() => new(Guid.CreateVersion7());

    public int CompareTo(InvoiceId other) => Value.CompareTo(other.Value);

    public static bool operator >(InvoiceId left, InvoiceId right) => left.CompareTo(right) > 0;

    public static bool operator <(InvoiceId left, InvoiceId right) => left.CompareTo(right) < 0;
}

internal readonly record struct InvoiceLineId(Guid Value) : IStronglyTypedId
{
    public static InvoiceLineId New() => new(Guid.CreateVersion7());
}

internal readonly record struct InvoiceDocumentId(Guid Value) : IStronglyTypedId
{
    public static InvoiceDocumentId New() => new(Guid.CreateVersion7());
}

internal readonly record struct InvoiceDeliveryId(Guid Value) : IStronglyTypedId
{
    public static InvoiceDeliveryId New() => new(Guid.CreateVersion7());
}

internal readonly record struct SalesOrderLineId(Guid Value) : IStronglyTypedId
{
    public static SalesOrderLineId New() => new(Guid.CreateVersion7());
}
