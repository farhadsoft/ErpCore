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

    public async Task<IReadOnlyDictionary<Guid, string>> NumbersAsync(IReadOnlyCollection<Guid> orderIds, CancellationToken cancellationToken)
    {
        if (orderIds.Count == 0)
        {
            return new Dictionary<Guid, string>();
        }

        var ids = orderIds.Select(id => new SalesOrderId(id)).ToArray();
        var found = await db.Orders.AsNoTracking()
            .Where(order => ids.Contains(order.Id))
            .Select(order => new { order.Id, order.Number })
            .ToListAsync(cancellationToken);
        return found.ToDictionary(order => order.Id.Value, order => order.Number);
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
        decimal[] values = [.. lines.Select(line => VatCalculator.LineNet(open[line.Id.Value], line.UnitPrice, line.DiscountPercent, policy))];

        // An order saved before amounts were limited can be too large to sum (ERPCO-992).
        if (VatCalculator.TooLargeLines(values) is { } tooLarge)
        {
            return Result.Failure<Money>(tooLarge);
        }

        var value = values.Sum();
        if (value > VatCalculator.MaxAmount)
        {
            return Result.Failure<Money>(VatCalculator.TotalTooLarge);
        }

        return Result.Success(new Money(value, profile.BaseCurrency));
    }

    public async Task<Result<PriceLimitEntry?>> CheckPricesTodayAsync(Guid orderId, CancellationToken cancellationToken)
    {
        if (await profiles.GetCurrentAsync(cancellationToken) is not { } profile)
        {
            return Result.Failure<PriceLimitEntry?>(CompanyRequired);
        }

        var id = new SalesOrderId(orderId);
        var createdBy = await db.Orders.AsNoTracking()
            .Where(order => order.Id == id)
            .Select(order => order.CreatedBy)
            .SingleOrDefaultAsync(cancellationToken);
        List<PricedLine> lines =
        [
            .. (await LinesAsync(id, cancellationToken))
                .Select(line => new PricedLine(line.ProductId, line.Quantity, line.UnitPrice, line.DiscountPercent)),
        ];
        var allowed = await priceFloor.CheckAsync(
            new PriceFloorRequest(lines, [], CompanyTime.Today(clock.UtcNow, profile.TimeZone), createdBy, null),
            cancellationToken);
        return allowed.IsSuccess
            ? Result.Success(PriceFloorCheck.Entry(orderId, lines, allowed.Value))
            : Result.Failure<PriceLimitEntry?>(allowed.Error!);
    }

    private Task<List<SalesOrderLine>> LinesAsync(SalesOrderId id, CancellationToken cancellationToken) =>
        db.OrderLines.AsNoTracking()
            .Where(line => line.OrderId == id)
            .OrderBy(line => line.LineNo)
            .ToListAsync(cancellationToken);
}
