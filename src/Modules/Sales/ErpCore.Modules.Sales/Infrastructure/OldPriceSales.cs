using ErpCore.Infrastructure.Authorization;
using ErpCore.Modules.Sales.Application;
using ErpCore.Modules.Sales.Domain;
using Microsoft.EntityFrameworkCore;

namespace ErpCore.Modules.Sales.Infrastructure;

internal sealed class OldPriceSales(SalesDbContext db, IDataScope dataScope) : IOldPriceSales
{
    private const int MaxLimit = 200;

    public async Task<IReadOnlyList<OldPriceSaleView>> ListAsync(OldPriceSaleFilter filter, CancellationToken cancellationToken)
    {
        var rows = db.OldPriceSales.AsNoTracking();

        // Before the cursor and the page limit: a limited member counts only their shops' rows.
        var scope = await dataScope.GetAsync(cancellationToken);
        if (scope.IsRestricted)
        {
            var shops = scope.WarehouseIds.ToArray();
            rows = rows.Where(row => shops.Contains(row.WarehouseId));
        }

        // Added to the member's shops above, never instead of them.
        if (filter.WarehouseId is { } warehouse)
        {
            rows = rows.Where(row => row.WarehouseId == warehouse);
        }

        if (filter.From is { } from)
        {
            rows = rows.Where(row => row.SoldOn >= from);
        }

        if (filter.To is { } to)
        {
            rows = rows.Where(row => row.SoldOn <= to);
        }

        if (filter.Cursor is { } before)
        {
            rows = rows.Where(row => row.Id < new OldPriceSaleId(before));
        }

        var page = rows.OrderByDescending(row => row.Id).Take(Math.Clamp(filter.Limit, 1, MaxLimit));
        return await (
            from row in page
            join order in db.Orders.AsNoTracking() on row.OrderId equals order.Id
            join invoice in db.Invoices.AsNoTracking() on row.InvoiceId equals invoice.Id
            join line in db.InvoiceLines.AsNoTracking() on new { row.InvoiceId, row.LineNo } equals new { line.InvoiceId, line.LineNo }
            orderby row.Id descending
            select new OldPriceSaleView(
                row.Id.Value,
                row.SoldOn,
                row.OrderId.Value,
                order.Number,
                row.InvoiceId.Value,
                invoice.Number,
                row.LineNo,
                row.WarehouseId,
                row.ProductId,
                line.ProductName,
                line.UnitCode,
                row.Quantity,
                row.UnitPrice,
                row.DiscountPercent,
                row.LowestPrice,
                row.Deposit,
                invoice.Currency,
                row.CreatedBy,
                row.PostedBy,
                row.RecordedAt))
            .ToListAsync(cancellationToken);
    }
}
