using ErpCore.Modules.Sales.Domain;
using ErpCore.SharedKernel;

namespace ErpCore.Modules.Sales.Tests;

public sealed class SalesOrderRecalculateTests
{
    [Fact]
    public void An_order_is_invoiced_when_nothing_is_left_and_open_again_when_something_is()
    {
        var order = Order();

        order.Recalculate(everythingSold: true, InvoiceId.New());
        Assert.False(order.IsDraft);

        order.Recalculate(everythingSold: false, firstInvoice: null);
        Assert.True(order.IsDraft);
        Assert.Null(order.InvoiceId);
        Assert.Equal(3, order.Version);
    }

    [Fact]
    public void A_marked_order_is_never_invoiced()
    {
        var order = Order();
        Assert.True(order.SetDeletionMark(true).IsSuccess);

        order.Recalculate(everythingSold: true, InvoiceId.New());

        Assert.True(order.IsDraft);
    }

    private static SalesOrder Order() =>
        SalesOrder.Create(new TenantId(Guid.NewGuid()), Guid.NewGuid(), new DateOnly(2026, 12, 25), DateTimeOffset.UnixEpoch).Value;
}
