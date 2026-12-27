using ErpCore.Modules.Catalog.Application;
using ErpCore.Modules.Catalog.Domain;
using ErpCore.Modules.Identity.Contracts;
using ErpCore.Modules.Inventory.Contracts;
using ErpCore.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace ErpCore.Modules.Catalog.Infrastructure;

/// <summary>
/// The price history of one product: the lines of posted and unposted price documents and the card's own prices. Without the cost
/// permission the cost list's prices are left out, and so is a row that has no other price.
/// </summary>
internal sealed class ProductPriceHistory(CatalogDbContext db, IClock clock, ITenantProfileQuery profiles, ICostAccess cost) : IProductPriceHistory
{
    private const int DefaultLimit = 50;

    private const int MaxLimit = 200;

    public async Task<Result<ProductPriceHistoryView>> ListAsync(Guid productId, int? offset, int? limit, CancellationToken cancellationToken)
    {
        var skip = offset ?? 0;
        var take = limit ?? DefaultLimit;
        if (skip < 0)
        {
            return Invalid("/offset", "'offset' is 0 or more.");
        }

        if (take is < 1 or > MaxLimit)
        {
            return Invalid("/limit", "'limit' is from 1 to 200.");
        }

        var product = new ProductId(productId);
        if (!await db.Products.AnyAsync(entity => entity.Id == product, cancellationToken))
        {
            return Result.Failure<ProductPriceHistoryView>(new Error("catalog.not_found", "No product has that id."));
        }

        var lists = await cost.CanReadAsync(cancellationToken) ? db.PriceLists : db.PriceLists.WithoutCost();
        var today = await profiles.TodayAsync(clock, cancellationToken);
        var inForce = (await db.PriceListItems.AsNoTracking()
                .Where(item => item.ProductId == product && item.ValidFrom <= today && lists.Any(list => list.Id == item.PriceListId))
                .GroupBy(item => item.PriceListId)
                .Select(items => items.OrderByDescending(item => item.ValidFrom).First())
                .ToListAsync(cancellationToken))
            .ToDictionary(item => item.PriceListId);

        // One product's prices, so the whole history is small enough to order here: a card price of old has no time, and comes last of its day.
        var written = await (
            from line in db.PriceSettingLines.AsNoTracking()
            join document in db.PriceSettingDocuments.AsNoTracking() on line.DocumentId equals document.Id
            join cell in db.PriceSettingCells.AsNoTracking() on line.Id equals cell.LineId
            where line.ProductId == product
                && document.Status != PriceSettingStatus.Draft
                && cell.NewUnitPrice != null
                && (cell.NewUnitPrice != 0 || !document.ZeroPricesOff)
                && lists.Any(list => list.Id == cell.PriceListId)
            select new
            {
                document.Id,
                document.Number,
                document.Status,
                document.DocumentDate,
                document.PostedAt,
                document.PostedBy,
                cell.PriceListId,
                Price = cell.NewUnitPrice!.Value,
            }).ToListAsync(cancellationToken);
        var cards = await db.ProductCardPrices.AsNoTracking()
            .Where(price => price.ProductId == product && lists.Any(list => list.Id == price.PriceListId))
            .ToListAsync(cancellationToken);

        var rows = written
            .GroupBy(price => price.Id)
            .Select(prices =>
            {
                var document = prices.First();
                return (Id: document.Id.Value, Row: new ProductPriceHistoryRow(
                    "document",
                    document.Id.Value,
                    document.Number,
                    document.Status,
                    document.DocumentDate,
                    document.PostedAt,
                    document.PostedBy,
                    [.. prices.Select(price => new ProductPriceHistoryPrice(
                        price.PriceListId.Value,
                        PriceValue.Format(price.Price),
                        inForce.TryGetValue(price.PriceListId, out var item) && item.SourceDocumentId == price.Id))]));
            })
            .Concat(cards.Select(card => (Id: card.Id.Value, Row: new ProductPriceHistoryRow(
                "card",
                null,
                null,
                null,
                card.ValidFrom,
                card.SetAt,
                card.SetBy,
                [new ProductPriceHistoryPrice(card.PriceListId.Value, PriceValue.Format(card.UnitPrice), ReferenceEquals(card, CardInForce(card.PriceListId)))]))))
            .OrderByDescending(entry => entry.Row.ValidFrom)
            .ThenByDescending(entry => entry.Row.SetAt ?? DateTimeOffset.MinValue)
            .ThenByDescending(entry => entry.Id)
            .Select(entry => entry.Row)
            .ToList();
        return Result.Success(new ProductPriceHistoryView(rows.Count, [.. rows.Skip(skip).Take(take)]));

        // The last card price of that day with the price in force: an unposted document may have put an earlier one back.
        ProductCardPrice? CardInForce(PriceListId list) =>
            inForce.TryGetValue(list, out var item) && item.SourceDocumentId is null
                ? cards.Where(card => card.PriceListId == list && card.ValidFrom == item.ValidFrom && card.UnitPrice == item.UnitPrice)
                    .OrderByDescending(card => card.SetAt ?? DateTimeOffset.MinValue)
                    .ThenByDescending(card => card.Id.Value)
                    .FirstOrDefault()
                : null;
    }

    private static Result<ProductPriceHistoryView> Invalid(string path, string message) =>
        Result.Failure<ProductPriceHistoryView>(new Error(
            "catalog.price_setting.invalid",
            message,
            new Dictionary<string, IReadOnlyList<string>> { [path] = [message] }));
}
