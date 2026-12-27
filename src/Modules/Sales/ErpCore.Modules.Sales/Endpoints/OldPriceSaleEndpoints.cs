using System.Globalization;
using ErpCore.Infrastructure.Authorization;
using ErpCore.Modules.Sales.Application;
using ErpCore.Modules.Sales.Contracts;
using ErpCore.SharedKernel;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace ErpCore.Modules.Sales.Endpoints;

/// <summary>The control of decision 85: what was sold at an order's older price, below what its seller could give that day.</summary>
internal static class OldPriceSaleEndpoints
{
    public static RouteGroupBuilder MapOldPriceSales(this RouteGroupBuilder group)
    {
        group.MapGet("/old-price-sales", async (
                int? limit,
                Guid? cursor,
                DateOnly? from,
                DateOnly? to,
                Guid? warehouseId,
                IOldPriceSales sales,
                CancellationToken cancellationToken) =>
            {
                var rows = await sales.ListAsync(new OldPriceSaleFilter(from, to, limit ?? 50, cursor, warehouseId), cancellationToken);
                return (IResult)new CallerAwareResult(
                    StatusCodes.Status200OK,
                    sees => Results.Ok(rows.Select(row => Response(row, sees.Payments))));
            })
            .RequirePermission(SalesPermissions.PriceOverride)
            .ScopeFiltered()
            .WithSummary("Lists the invoice lines sold at an order's older price, the latest posting first")
            .WithDescription(
                "One row per posted invoice line at the price and discount of an order of an earlier day, when that is below the lowest price "
                + "the invoice's creator could give on the day of posting (`lowestPrice`; the default list's price when nothing limits them, null when no list had the product), "
                + "or when only the order's money let the line through; `lowestPrice` is then the one of the member who posted, unless the creator's was already above the price. "
                + "`from` and `to` (yyyy-MM-dd, inclusive) bound the invoice's issue date and `warehouseId` names one shop; pass the last id of a page as `cursor`. "
                + "`recordedAt` is the moment of posting. `deposit` is all the money taken on the order less what was given back, also what its earlier "
                + "invoices used; it needs `payments.read` and is null otherwise.");

        return group;
    }

    private static OldPriceSaleResponse Response(OldPriceSaleView row, bool seesPayments) => new(
        row.Id,
        row.SoldOn.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        row.OrderId,
        row.OrderNumber,
        row.InvoiceId,
        row.InvoiceNumber,
        row.LineNo,
        row.WarehouseId,
        row.ProductId,
        row.ProductName,
        row.UnitCode,
        DecimalText.Format(row.Quantity),
        DecimalText.Format(row.UnitPrice),
        DecimalText.Format(row.DiscountPercent),
        row.LowestPrice is { } lowest ? DecimalText.Format(lowest) : null,
        seesPayments ? DecimalText.Amount(row.Deposit) : null,
        row.Currency,
        row.CreatedBy,
        row.PostedBy,
        row.RecordedAt);
}

internal sealed record OldPriceSaleResponse(
    Guid Id,
    string Date,
    Guid OrderId,
    string OrderNumber,
    Guid InvoiceId,
    string? InvoiceNumber,
    int LineNo,
    Guid WarehouseId,
    Guid ProductId,
    string ProductName,
    string UnitCode,
    string Quantity,
    string UnitPrice,
    string DiscountPercent,
    string? LowestPrice,
    string? Deposit,
    string Currency,
    Guid? CreatedBy,
    Guid PostedBy,
    DateTimeOffset RecordedAt);
