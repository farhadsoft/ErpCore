using ErpCore.Infrastructure.Tenancy;
using ErpCore.Modules.Catalog.Contracts;
using ErpCore.Modules.Identity.Contracts;
using ErpCore.Modules.Sales.Contracts;
using ErpCore.Modules.Sales.Domain;
using ErpCore.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace ErpCore.Modules.Sales.Infrastructure;

/// <summary>The <see cref="ICustomerOrderQuery"/>. It reads only the <c>sales</c> schema and never asks the payments module back.</summary>
internal sealed class CustomerOrderQuery(
    SalesDbContext db,
    IClock clock,
    ITenantProfileQuery profiles,
    IVatPolicyQuery vatPolicies,
    PriceFloorCheck priceFloor) : ICustomerOrderQuery
{
    private static readonly Error CompanyRequired = new("sales.tenant_required", "Sales documents live inside a company.");

    public async Task<CustomerOrderInfo?> GetAsync(Guid orderId, CancellationToken cancellationToken)
    {
        var id = new SalesOrderId(orderId);
        return await db.Orders.AsNoTracking()
            .Where(order => order.Id == id)
            .Select(order => new CustomerOrderInfo(orderId, order.CustomerId, order.WarehouseId, order.DeletionMarked))
            .SingleOrDefaultAsync(cancellationToken);
    }

    public async Task<Result<Money>> OpenValueAsync(Guid orderId, DateOnly onDate, CancellationToken cancellationToken)
    {
        if (await profiles.GetCurrentAsync(cancellationToken) is not { } profile
            || await vatPolicies.GetAsync(onDate, cancellationToken) is not { } policy)
        {
            return Result.Failure<Money>(CompanyRequired);
        }

        var id = new SalesOrderId(orderId);
        var lines = await LinesAsync(id, cancellationToken);

        // Only what was posted is sold for good: money may still be taken while the invoice is a draft.
        var posted = await db.Invoices.AsNoTracking()
            .Where(invoice => invoice.OrderId == id && invoice.Kind == InvoiceKind.Invoice && invoice.Status == InvoiceStatus.Posted)
            .OrderBy(invoice => invoice.PostedAt)
            .ThenBy(invoice => invoice.Id)
            .Select(invoice => invoice.Id)
            .ToListAsync(cancellationToken);
        var sold = await db.InvoiceLines.AsNoTracking()
            .Where(line => posted.Contains(line.InvoiceId))
            .OrderBy(line => line.LineNo)
            .ToListAsync(cancellationToken);

        var open = OrderMatching.Open(
            [.. lines.Select(line => new OrderedPiece(
                line.Id.Value, line.ProductId, line.Quantity, line.UnitPrice, line.DiscountPercent, line.CharacteristicId))],
            posted.Select(invoice => (IReadOnlyList<SoldPiece>)[.. sold
                .Where(line => line.InvoiceId == invoice)
                .Select(line => new SoldPiece(line.ProductId, line.Quantity, line.UnitPrice, line.DiscountPercent, line.CharacteristicId))]));
        var value = lines.Sum(line => VatCalculator.LineNet(open[line.Id.Value], line.UnitPrice, line.DiscountPercent, policy));
        return Result.Success(new Money(value, profile.BaseCurrency));
    }

    public async Task<Result> CheckPricesTodayAsync(Guid orderId, CancellationToken cancellationToken)
    {
        if (await profiles.GetCurrentAsync(cancellationToken) is not { } profile)
        {
            return Result.Failure(CompanyRequired);
        }

        var lines = await LinesAsync(new SalesOrderId(orderId), cancellationToken);
        var allowed = await priceFloor.CheckAsync(
            new PriceFloorRequest(
                [.. lines.Select(line => new PricedLine(line.ProductId, line.Quantity, line.UnitPrice, line.DiscountPercent))],
                [],
                CompanyTime.Today(clock.UtcNow, profile.TimeZone),
                null,
                null),
            cancellationToken);
        return allowed.IsSuccess ? Result.Success() : Result.Failure(allowed.Error!);
    }

    private Task<List<SalesOrderLine>> LinesAsync(SalesOrderId id, CancellationToken cancellationToken) =>
        db.OrderLines.AsNoTracking()
            .Where(line => line.OrderId == id)
            .OrderBy(line => line.LineNo)
            .ToListAsync(cancellationToken);
}
