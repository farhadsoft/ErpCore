using ErpCore.SharedKernel;

namespace ErpCore.Modules.Payments.Contracts;

/// <summary>
/// Money paid to a supplier for goods received, published in the transaction that recorded it. The ledger lowers the debt to suppliers and
/// the till or the bank from this. The supplier is an id only, and the comment the user typed is not here.
/// </summary>
public sealed record SupplierPaid(
    Guid PaymentId,
    TenantId TenantId,
    Guid SupplierId,
    string Number,
    DateOnly PaymentDate,
    string Method,
    Money Amount,
    Guid? ActorUserId) : ICompanyEvent;
