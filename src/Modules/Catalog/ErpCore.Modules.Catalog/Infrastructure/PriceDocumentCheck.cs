using ErpCore.Modules.Catalog.Application;
using ErpCore.Modules.Catalog.Domain;
using ErpCore.Modules.Identity.Contracts;
using Microsoft.EntityFrameworkCore;

namespace ErpCore.Modules.Catalog.Infrastructure;

/// <summary>A price document's lists, rows and cells, in the order the screen shows them.</summary>
internal sealed record PriceDocumentContent(
    PriceSettingDocument Document,
    IReadOnlyList<PriceSettingList> Lists,
    IReadOnlyList<PriceSettingLine> Lines,
    IReadOnlyList<PriceSettingCell> Cells)
{
    /// <summary>A cell writes a price when it holds one, and a zero only when the document does not switch zero prices off.</summary>
    public bool Writes(PriceSettingCell cell) => cell.NewUnitPrice is { } price && (price != 0 || !Document.ZeroPricesOff);
}

/// <summary>What a price document would do: every reason to refuse it, the cells it writes and the rows of its date they replace.</summary>
internal sealed record PriceDocumentFindings(
    IReadOnlyList<PriceFault> Faults,
    IReadOnlyList<(PriceSettingLine Line, PriceSettingCell Cell)> Written,
    IReadOnlyDictionary<(PriceListId List, ProductId Product), PriceListItem> Existing);

/// <summary>
/// The checks of posting a price document (GH #775, decisions 171, 173 and 174), read by the post itself under the price lock and by
/// the check the screen asks for before it. All faults are found, not the first one.
/// </summary>
internal static class PriceDocumentCheck
{
    public static async Task<PriceDocumentContent> LoadAsync(CatalogDbContext db, PriceSettingDocument document, CancellationToken cancellationToken)
    {
        var lists = await db.PriceSettingLists.Where(list => list.DocumentId == document.Id).OrderBy(list => list.Position).ToListAsync(cancellationToken);
        var lines = await db.PriceSettingLines.Where(line => line.DocumentId == document.Id).OrderBy(line => line.RowNo).ToListAsync(cancellationToken);
        var lineIds = lines.Select(line => line.Id).ToList();
        var cells = await db.PriceSettingCells.Where(cell => lineIds.Contains(cell.LineId)).ToListAsync(cancellationToken);
        return new PriceDocumentContent(document, lists, lines, cells);
    }

    public static async Task<PriceDocumentFindings> FindAsync(
        CatalogDbContext db,
        PriceDocumentContent content,
        TenantProfile? profile,
        DateOnly utcToday,
        CancellationToken cancellationToken)
    {
        var date = content.Document.DocumentDate;
        var faults = new List<PriceFault>();
        var listIds = content.Lists.Select(list => list.PriceListId).ToList();
        var lists = await db.PriceLists.AsNoTracking().Where(list => listIds.Contains(list.Id)).ToDictionaryAsync(list => list.Id, cancellationToken);
        for (var i = 0; i < content.Lists.Count; i++)
        {
            var list = lists[content.Lists[i].PriceListId];
            if (profile is not null && !string.Equals(list.Currency, profile.BaseCurrency.Code, StringComparison.Ordinal))
            {
                faults.Add(PriceFaults.ListCurrency(list.Id.Value, list.Name, list.Currency, profile.BaseCurrency.Code, $"/priceListIds/{i}"));
            }
        }

        var productIds = content.Lines.Select(line => line.ProductId).ToList();
        var products = await db.Products.AsNoTracking().Where(product => productIds.Contains(product.Id)).ToDictionaryAsync(product => product.Id, cancellationToken);
        var cellsByLine = content.Cells.ToLookup(cell => cell.LineId);
        var position = content.Lists.ToDictionary(list => list.PriceListId, list => list.Position);
        var written = new List<(PriceSettingLine Line, PriceSettingCell Cell)>();
        var writtenRows = new List<(int Index, PriceFaultProduct Product, List<PriceSettingCell> Cells)>();
        for (var i = 0; i < content.Lines.Count; i++)
        {
            var product = products[content.Lines[i].ProductId];
            var named = new PriceFaultProduct(product.Id.Value, product.Code, product.Name, i + 1);
            if (product.DeletionMarked)
            {
                faults.Add(PriceFaults.ProductGone(named, $"/lines/{i}/productId"));
            }

            var writes = new List<PriceSettingCell>();
            var j = 0;
            foreach (var cell in cellsByLine[content.Lines[i].Id].Where(cell => cell.NewUnitPrice is not null).OrderBy(cell => position.GetValueOrDefault(cell.PriceListId)))
            {
                var price = cell.NewUnitPrice!.Value;
                if (price < 0 || price > PriceValue.Max || decimal.Round(price, 4) != price)
                {
                    faults.Add(PriceFaults.PriceInvalid(
                        named,
                        cell.PriceListId.Value,
                        lists[cell.PriceListId].Name,
                        PriceValue.Format(price),
                        $"/lines/{i}/cells/{j}/newUnitPrice"));
                }

                if (content.Writes(cell))
                {
                    writes.Add(cell);
                    written.Add((content.Lines[i], cell));
                }

                j++;
            }

            writtenRows.Add((i, named, writes));
        }

        // The date rule is the UTC day, as on the card; the post reads the setting here, after the lock.
        if (date < utcToday && !((await db.PriceSettings.AsNoTracking().FirstOrDefaultAsync(cancellationToken))?.AllowPastDates ?? false))
        {
            faults.Add(PriceFaults.DatePast(date, utcToday));
        }

        var writtenLists = written.Select(pair => pair.Cell.PriceListId).Distinct().ToList();
        var writtenProducts = written.Select(pair => pair.Line.ProductId).Distinct().ToList();
        var existing = await db.PriceListItems
            .Where(item => writtenLists.Contains(item.PriceListId) && writtenProducts.Contains(item.ProductId) && item.ValidFrom == date)
            .ToDictionaryAsync(item => (item.PriceListId, item.ProductId), cancellationToken);

        // The row in force decides, not the other documents: where the card has replaced a document's price, that document can no longer
        // be unposted, and a refusal naming it would leave no way out.
        var sources = existing.Values.Where(item => item.SourceDocumentId is not null).Select(item => item.SourceDocumentId!.Value).Distinct().ToList();
        var numbers = await db.PriceSettingDocuments.AsNoTracking()
            .Where(other => sources.Contains(other.Id))
            .ToDictionaryAsync(other => other.Id, other => other.Number, cancellationToken);
        foreach (var (i, product, cells) in writtenRows)
        {
            var clashes = cells
                .Where(cell => existing.TryGetValue((cell.PriceListId, new ProductId(product.Id)), out var item) && item.SourceDocumentId is not null)
                .ToList();
            foreach (var cell in clashes)
            {
                var item = existing[(cell.PriceListId, new ProductId(product.Id))];
                var source = item.SourceDocumentId!.Value;
                faults.Add(PriceFaults.AlreadySet(
                    product,
                    cell.PriceListId.Value,
                    lists[cell.PriceListId].Name,
                    date,
                    PriceValue.Format(cell.NewUnitPrice!.Value),
                    PriceValue.Format(item.UnitPrice),
                    source.Value,
                    numbers.GetValueOrDefault(source),
                    $"/lines/{i}/cells/{cell.PriceListId.Value}",
                    clashes.Count == cells.Count ? "line" : "cell"));
            }
        }

        return new PriceDocumentFindings(faults, written, existing);
    }

    /// <summary>
    /// The two warnings of decision 171: a sales or wholesale price below the cost price, and a wholesale price above the sales price.
    /// The lists are known by their fixed kind, not their name. A price the document does not set is the one in force on its date; a
    /// product that has no price to compare with gives no warning, nor do two prices that are both outside the document.
    /// </summary>
    public static async Task<(IReadOnlyList<PriceWarning>? BelowCost, IReadOnlyList<PriceWarning> AboveSale)> WarnAsync(
        CatalogDbContext db,
        PriceDocumentContent content,
        bool canReadCost,
        CancellationToken cancellationToken)
    {
        var standard = await (canReadCost ? db.PriceLists : db.PriceLists.WithoutCost()).AsNoTracking()
            .Where(list => list.StandardKind != null)
            .ToDictionaryAsync(list => list.StandardKind!, cancellationToken);
        var listIds = standard.Values.Select(list => list.Id).ToList();
        var productIds = content.Lines.Select(line => line.ProductId).ToList();
        var products = await db.Products.AsNoTracking().Where(product => productIds.Contains(product.Id)).ToDictionaryAsync(product => product.Id, cancellationToken);
        var inForce = (await db.PriceListItems.AsNoTracking()
                .Where(item => listIds.Contains(item.PriceListId) && productIds.Contains(item.ProductId) && item.ValidFrom <= content.Document.DocumentDate)
                .GroupBy(item => new { item.PriceListId, item.ProductId })
                .Select(items => items.OrderByDescending(item => item.ValidFrom).First())
                .ToListAsync(cancellationToken))
            .ToDictionary(item => (item.PriceListId, item.ProductId), item => item.UnitPrice);
        var own = content.Cells.Where(content.Writes).ToDictionary(cell => (cell.LineId, cell.PriceListId), cell => cell.NewUnitPrice!.Value);

        var belowCost = new List<PriceWarning>();
        var aboveSale = new List<PriceWarning>();
        for (var i = 0; i < content.Lines.Count; i++)
        {
            var line = content.Lines[i];
            var sale = Price(line, StandardPriceKinds.Sale);
            var wholesale = Price(line, StandardPriceKinds.Wholesale);
            var cost = Price(line, StandardPriceKinds.Cost);
            foreach (var price in new[] { sale, wholesale })
            {
                Compare(belowCost, i, price, cost, (mine, other) => mine < other);
            }

            Compare(aboveSale, i, wholesale, sale, (mine, other) => mine > other);
        }

        return (canReadCost ? belowCost : null, aboveSale);

        (PriceList List, decimal Value, bool InForce)? Price(PriceSettingLine line, string kind) =>
            !standard.TryGetValue(kind, out var list) ? null
            : own.TryGetValue((line.Id, list.Id), out var typed) ? (list, typed, false)
            : inForce.TryGetValue((list.Id, line.ProductId), out var set) ? (list, set, true)
            : null;

        void Compare(
            List<PriceWarning> warnings,
            int index,
            (PriceList List, decimal Value, bool InForce)? left,
            (PriceList List, decimal Value, bool InForce)? right,
            Func<decimal, decimal, bool> odd)
        {
            if (left is not { } price || right is not { } other || (price.InForce && other.InForce) || !odd(price.Value, other.Value))
            {
                return;
            }

            var product = products[content.Lines[index].ProductId];
            warnings.Add(new PriceWarning(index + 1, product.Id.Value, product.Code, product.Name, View(price), View(other)));
        }

        static PriceWarningPrice View((PriceList List, decimal Value, bool InForce) price) =>
            new(price.List.Id.Value, price.List.Name, PriceValue.Format(price.Value), price.InForce);
    }
}
