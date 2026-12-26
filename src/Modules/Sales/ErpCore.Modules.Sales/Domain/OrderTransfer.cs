using ErpCore.Infrastructure.Persistence;
using ErpCore.SharedKernel;

namespace ErpCore.Modules.Sales.Domain;

/// <summary>
/// One transfer sent from a customer order: the order and the id of the Inventory document. Written with the document, in its
/// transaction, and never changed: the database grants the application no update or delete (<c>TablePrivileges.AppendOnly</c>).
/// What the transfer carried and where its goods are is asked of Inventory.
/// </summary>
internal sealed class OrderTransfer : ITenantOwned
{
    private OrderTransfer()
    {
    }

    public OrderTransferId Id { get; private set; }

    public TenantId TenantId { get; private set; }

    public SalesOrderId OrderId { get; private set; }

    public Guid DocumentId { get; private set; }

    public static OrderTransfer Create(TenantId tenantId, SalesOrderId orderId, Guid documentId) =>
        new()
        {
            Id = OrderTransferId.New(),
            TenantId = tenantId,
            OrderId = orderId,
            DocumentId = documentId,
        };
}
