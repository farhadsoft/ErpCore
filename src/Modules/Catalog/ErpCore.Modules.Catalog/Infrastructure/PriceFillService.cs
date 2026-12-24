using ErpCore.Infrastructure.Records;
using ErpCore.Modules.Catalog.Application;
using ErpCore.Modules.Catalog.Domain;
using ErpCore.Modules.Inventory.Contracts;
using ErpCore.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace ErpCore.Modules.Catalog.Infrastructure;

/// <summary>
/// Fills the table of a price-setting document (GH #775 PR C); every query is a read without tracking. The prices come from
/// <c>price_list_items</c>, never from a draft. Without the cost permission the cost list is answered like a list that does not exist.
/// Products marked for deletion are left out of a fill, because posting refuses them.
/// </summary>
internal sealed class PriceFillService(CatalogDbContext db, ICostAccess cost) : IPriceFillService
{
    private const int MaxLists = PriceSettingService.MaxLists;

    private const int MaxProducts = PriceSettingService.MaxLines;

    /// <summary>The ids of a request travel in the address, so they are few; a whole document is asked for by its id.</summary>
    private const int MaxNamedProducts = 100;

    public async Task<Result<PriceFillView>> FillAsync(PriceFillQuery query, CancellationToken cancellationToken)
    {
        if (query.Mode is not ("group" or "all" or "without-price" or "copy"))
        {
            return Invalid("/mode", "The mode is group, all, without-price or copy.");
        }

        if (query.Mode == "group" != query.GroupId is not null)
        {
            return Invalid("/groupId", "A group is named in the mode group, and only there.");
        }

        if (query.Mode == "copy" != query.FromListId is not null)
        {
            return Invalid("/fromListId", "A list to copy from is named in the mode copy, and only there.");
        }

        var from = query.FromListId is { } fromId ? new PriceListId(fromId) : (PriceListId?)null;
        var checkedInput = await CheckAsync(query.On, query.PriceListIds, from, cancellationToken);
        if (checkedInput.IsFailure)
        {
            return Result.Failure<PriceFillView>(checkedInput.Error!);
        }

        var (on, lists) = checkedInput.Value;
        var products = db.Products.AsNoTracking().Where(product => !product.DeletionMarked);
        if (query.GroupId is { } groupId)
        {
            var parents = await db.ProductGroups.AsNoTracking()
                .Select(group => new { group.Id, group.ParentId })
                .ToDictionaryAsync(group => group.Id.Value, group => group.ParentId?.Value, cancellationToken);
            if (!parents.ContainsKey(groupId))
            {
                return Result.Failure<PriceFillView>(new Error("catalog.group_not_found", "No product group has that id."));
            }

            var subtree = GroupTree.Subtree(parents, groupId).Select(id => (ProductGroupId?)new ProductGroupId(id)).ToArray();
            products = products.Where(product => subtree.Contains(product.GroupId));
        }
        else if (query.Mode == "without-price")
        {
            var chosen = lists.Count;
            products = products.Where(product => db.PriceListItems
                .Where(item => item.ProductId == product.Id && lists.Contains(item.PriceListId) && item.ValidFrom <= on)
                .Select(item => item.PriceListId)
                .Distinct()
                .Count() < chosen);
        }
        else if (from is { } source)
        {
            products = products.Where(product => db.PriceListItems
                .Any(item => item.ProductId == product.Id && item.PriceListId == source && item.ValidFrom <= on));
        }

        var rows = await RowsAsync(products.OrderBy(product => product.Code).ThenBy(product => product.Id).Take(MaxProducts + 1), cancellationToken);
        return rows.Count > MaxProducts
            ? Invalid("/", $"A document has at most {MaxProducts} products; fill a smaller part.")
            : Result.Success(await ViewAsync(rows, lists, from, on, cancellationToken));
    }

    public async Task<Result<PriceFillView>> CurrentPricesAsync(CurrentPricesQuery query, CancellationToken cancellationToken)
    {
        if (query.DocumentId is null == (query.ProductIds.Count == 0) || query.ProductIds.Count > MaxNamedProducts)
        {
            return Invalid("/productId", "Name a document, or 1 to 100 products.");
        }

        var checkedInput = await CheckAsync(query.On, query.PriceListIds, null, cancellationToken);
        if (checkedInput.IsFailure)
        {
            return Result.Failure<PriceFillView>(checkedInput.Error!);
        }

        var (on, lists) = checkedInput.Value;
        List<ProductRow> rows;
        if (query.DocumentId is { } id)
        {
            var documentId = new PriceSettingDocumentId(id);
            if (!await db.PriceSettingDocuments.AnyAsync(document => document.Id == documentId, cancellationToken))
            {
                return Result.Failure<PriceFillView>(new Error("catalog.price_setting.not_found", "No price document has that id."));
            }

            rows = await RowsAsync(
                from line in db.PriceSettingLines.AsNoTracking()
                join product in db.Products.AsNoTracking() on line.ProductId equals product.Id
                where line.DocumentId == documentId
                orderby line.RowNo
                select product,
                cancellationToken);
        }
        else
        {
            var named = query.ProductIds.Select(productId => new ProductId(productId)).ToArray();
            rows = await RowsAsync(
                db.Products.AsNoTracking().Where(product => named.Contains(product.Id)).OrderBy(product => product.Code).ThenBy(product => product.Id),
                cancellationToken);
        }

        return Result.Success(await ViewAsync(rows, lists, null, on, cancellationToken));
    }

    private static Task<List<ProductRow>> RowsAsync(IQueryable<Product> products, CancellationToken cancellationToken) =>
        products.Select(product => new ProductRow(product.Id, product.Code, product.Name, product.UnitCode)).ToListAsync(cancellationToken);

    /// <summary>The date and the lists of a request, or its refusal. A list the caller may not see and an unknown one read the same.</summary>
    private async Task<Result<(DateOnly On, List<PriceListId> Lists)>> CheckAsync(
        DateOnly? on,
        IReadOnlyList<Guid> priceListIds,
        PriceListId? from,
        CancellationToken cancellationToken)
    {
        if (on is not { } date)
        {
            return Result.Failure<(DateOnly, List<PriceListId>)>(InvalidError("/on", "The date is required (yyyy-MM-dd)."));
        }

        var lists = priceListIds.Distinct().Select(id => new PriceListId(id)).ToList();
        if (lists.Count is 0 or > MaxLists)
        {
            return Result.Failure<(DateOnly, List<PriceListId>)>(InvalidError("/priceListId", "Choose 1 to 20 price lists."));
        }

        var asked = from is { } source ? lists.Append(source).Distinct().ToList() : lists;
        var visible = await cost.CanReadAsync(cancellationToken) ? db.PriceLists : db.PriceLists.WithoutCost();
        return await visible.CountAsync(list => asked.Contains(list.Id), cancellationToken) == asked.Count
            ? Result.Success((date, lists))
            : Result.Failure<(DateOnly, List<PriceListId>)>(new Error("catalog.not_found", "No price list has that id."));
    }

    private async Task<PriceFillView> ViewAsync(
        List<ProductRow> products,
        List<PriceListId> lists,
        PriceListId? from,
        DateOnly on,
        CancellationToken cancellationToken)
    {
        var productIds = products.Select(product => product.Id).ToArray();
        var asked = from is { } source ? lists.Append(source).Distinct().ToArray() : [.. lists];
        // (list, product, date) is unique, so the latest date names exactly one row per list and product.
        var prices = (await db.PriceListItems
                .AsNoTracking()
                .Where(item => asked.Contains(item.PriceListId) && productIds.Contains(item.ProductId) && item.ValidFrom <= on)
                .GroupBy(item => new { item.PriceListId, item.ProductId })
                .Select(items => items.OrderByDescending(item => item.ValidFrom).First())
                .ToListAsync(cancellationToken))
            .ToDictionary(item => (item.ProductId, item.PriceListId), item => PriceValue.Format(item.UnitPrice));
        return new PriceFillView(on, products.Select(product => new PriceFillProductView(
            product.Id.Value,
            product.Code,
            product.Name,
            product.UnitCode,
            from is { } copied ? prices.GetValueOrDefault((product.Id, copied)) : null,
            lists.Where(list => prices.ContainsKey((product.Id, list)))
                .Select(list => new PriceFillPriceView(list.Value, prices[(product.Id, list)]))
                .ToList())).ToList());
    }

    private static Result<PriceFillView> Invalid(string path, string message) => Result.Failure<PriceFillView>(InvalidError(path, message));

    private static Error InvalidError(string path, string message) =>
        new("catalog.price_setting.invalid", message, new Dictionary<string, IReadOnlyList<string>> { [path] = [message] });

    private sealed record ProductRow(ProductId Id, string Code, string Name, string UnitCode);
}
