using ErpCore.Infrastructure.Records;
using ErpCore.Modules.Catalog.Contracts;
using ErpCore.Modules.Identity.Contracts;
using ErpCore.Modules.Inventory.Contracts;
using ErpCore.Modules.Ledger.Contracts;
using ErpCore.Modules.Reporting.Application;
using ErpCore.Modules.Sales.Contracts;
using ErpCore.SharedKernel;

namespace ErpCore.Modules.Reporting.Infrastructure;

/// <summary>
/// Sales by product and Income by product. Both start from the posted lines of the period and the grouping of the sales report, so the
/// three cannot disagree about what was sold; a page is cut last, after the totals. Sales has the lines added up by the database; Income
/// reads them one by one, because a cost belongs to a document or is rounded on a line.
/// </summary>
internal sealed class ProductReports(
    ISalesInvoiceQuery sales,
    IVatStatusQuery vatStatus,
    IProductQuery products,
    IPriceListQuery priceLists,
    CostReads costs,
    ILedgerBalanceQuery ledger,
    ITenantProfileQuery profiles) : IProductReports
{
    /// <summary>Said alike of a list of another company and of one that never was.</summary>
    internal static readonly Error PriceListNotFound = new("reporting.price_list_not_found", "There is no such price list.");

    public async Task<Result<ProductSalesView>> SalesAsync(ProductReportQuery query, CancellationToken cancellationToken)
    {
        var sums = await sales.PostedTotalsAsync(
            new PostedTotalsQuery(query.From, query.To, PostedTotalsBy.Product, WarehouseIds: Shops(query)),
            cancellationToken);
        var read = await ReadAsync(query, sums, cancellationToken);
        if (read.IsFailure)
        {
            return Result.Failure<ProductSalesView>(read.Error!);
        }

        var source = read.Value;
        var (quantity, unit) = ReportService.Quantity(source.Sums);
        var (rows, next) = Page(source.Rows, query, row => row.Position);
        return Result.Success(new ProductSalesView(
            query.From,
            query.To,
            source.Currency.Code,
            source.ShowVat,
            rows,
            source.Rows.Count,
            next,
            new SalesTotals(
                source.Rows.Sum(row => row.Net),
                source.Rows.Sum(row => row.Vat),
                source.Rows.Sum(row => row.Gross),
                quantity,
                unit),
            ChecksLedger(query)
                ? await LedgerCheckAsync(
                    query, source, await sales.PostedNetsAsync(query.From, query.To, cancellationToken), cancellationToken)
                : null));
    }

    public async Task<Result<ProductIncomeView>> IncomeAsync(
        ProductReportQuery query,
        Guid? priceListId,
        CancellationToken cancellationToken)
    {
        // First, so a caller without the right learns nothing, not even whether a list exists.
        var costList = await costs.CostListAsync(cancellationToken);
        if (costList.IsFailure)
        {
            return Result.Failure<ProductIncomeView>(costList.Error!);
        }

        PriceListInfo? list = null;
        if (priceListId is { } id)
        {
            list = costList.Value?.Id == id ? costList.Value : await priceLists.FindAsync(id, cancellationToken);
            if (list is null)
            {
                return Result.Failure<ProductIncomeView>(PriceListNotFound);
            }
        }

        var lines = await sales.PostedLinesAsync(query.From, query.To, Shops(query), cancellationToken);
        var read = await ReadAsync(query, [.. lines.Select(Alone)], cancellationToken);
        if (read.IsFailure)
        {
            return Result.Failure<ProductIncomeView>(read.Error!);
        }

        var source = read.Value;
        if (list is not null && !string.Equals(list.Currency, source.Currency.Code, StringComparison.Ordinal))
        {
            return Result.Failure<ProductIncomeView>(ReportService.MixedCurrency);
        }

        // After the search, so no cost is asked for a product the answer does not show.
        var shown = source.Rows.Select(row => row.ProductId).ToHashSet();
        var goods = lines.Where(line => line.ProductKind != ProductKinds.Service && shown.Contains(line.ProductId)).ToList();
        var known = list is null
            ? await BookedCostsAsync(goods, cancellationToken)
            : await ListCostsAsync(list.Id, isCostList: list.Id == costList.Value?.Id, goods, cancellationToken);
        if (known.IsFailure)
        {
            return Result.Failure<ProductIncomeView>(known.Error!);
        }

        // Absent: a service, which has no cost. Null: goods with a sale or return the list has no price for.
        var rows = source.Rows
            .Select(row => !known.Value.TryGetValue(row.ProductId, out var cost)
                ? new ProductIncomeRow(row, null, row.Net, NoPrice: false)
                : new ProductIncomeRow(row, cost, row.Net - cost, NoPrice: cost is null))
            .ToList();
        var (quantity, unit) = ReportService.Quantity(source.Sums);
        var (page, next) = Page(rows, query, row => row.Product.Position);
        return Result.Success(new ProductIncomeView(
            query.From,
            query.To,
            source.Currency.Code,
            source.ShowVat,
            list?.Id,
            list?.Name,
            page,
            rows.Count,
            next,
            new ProductIncomeTotals(
                quantity,
                unit,
                rows.Sum(row => row.Product.Net),
                rows.Sum(row => row.Cost ?? 0m),
                rows.Sum(row => row.Income ?? 0m),
                rows.Count(row => row.NoPrice),
                rows.Where(row => row.NoPrice).Sum(row => row.Product.Net)),
            ChecksLedger(query) ? await LedgerCheckAsync(query, source, Nets(lines), cancellationToken) : null));
    }

    private static Guid[]? Shops(ProductReportQuery query) => query.WarehouseId is { } warehouse ? [warehouse] : null;

    /// <summary>One line as a sum of its own, so both reports group and add with the same code.</summary>
    private static PostedTotalInfo Alone(PostedLineInfo line) =>
        new(
            null,
            null,
            line.ProductId,
            line.ProductName,
            line.Currency,
            line.UnitCode,
            line.Quantity != 0m,
            Signed(line, line.Quantity),
            Signed(line, line.Net),
            Signed(line, line.Vat),
            Signed(line, line.Gross),
            line.Vat != 0m);

    private static List<PostedNetInfo> Nets(IReadOnlyList<PostedLineInfo> lines) =>
    [
        .. lines
            .GroupBy(line => (line.InvoiceId, line.Currency))
            .Select(document => new PostedNetInfo(
                document.Key.InvoiceId,
                document.Key.Currency,
                document.Sum(line => Signed(line, line.Net)),
                document.Any(line => line.Gross != 0m))),
    ];

    private static decimal Signed(PostedLineInfo line, decimal amount) =>
        line.Kind == SalesDocumentKinds.CreditNote ? -amount : amount;

    private async Task<Result<Source>> ReadAsync(
        ProductReportQuery query,
        IReadOnlyList<PostedTotalInfo> all,
        CancellationToken cancellationToken)
    {
        var currency = (await profiles.GetCurrentAsync(cancellationToken)
            ?? throw new InvalidOperationException("A report is read inside a company.")).BaseCurrency;
        if (all.Any(sum => !string.Equals(sum.Currency, currency.Code, StringComparison.Ordinal)))
        {
            return Result.Failure<Source>(ReportService.MixedCurrency);
        }

        // A company that stopped being a payer keeps the columns for as long as the report has VAT in it.
        var showVat = all.Any(sum => sum.HasVat) || await vatStatus.IsPayerOnAsync(query.To, cancellationToken);

        var labels = await products.GetLabelsAsync([.. all.Select(sum => sum.ProductId!.Value).Distinct()], cancellationToken);
        var rows = ReportService.ByProduct(all)
            .Select(row =>
            {
                var id = Guid.ParseExact(row.Key, "N");
                var label = labels.GetValueOrDefault(id);
                return new ProductFigures(
                    id, label?.Name ?? row.Label, label?.Code ?? string.Empty, row.Unit, row.Quantity, row.Net, row.Vat, row.Gross);
            })
            .ToList();

        var sums = all;
        if (query.Search is { } search)
        {
            var needle = LikePattern.FoldSearch(search);
            var scanned = await products.FindByBarcodeAsync(search, cancellationToken);
            rows = [.. rows.Where(row => row.ProductId == scanned
                || LikePattern.FoldSearch(row.Name).Contains(needle, StringComparison.Ordinal)
                || LikePattern.FoldSearch(row.Code).Contains(needle, StringComparison.Ordinal))];
            var found = rows.Select(row => row.ProductId).ToHashSet();
            sums = [.. all.Where(sum => found.Contains(sum.ProductId!.Value))];
        }

        rows = [.. rows.OrderBy(row => row.Position, ProductOrder.Instance)];
        return Result.Success(new Source(currency, showVat, sums, rows));
    }

    /// <summary>What the stock movements of the documents booked, per product: what left on invoices less what came back.</summary>
    private async Task<Result<Dictionary<Guid, decimal?>>> BookedCostsAsync(
        List<PostedLineInfo> goods,
        CancellationToken cancellationToken)
    {
        // The cost read knows no shop: it is asked only for documents the shop filter let through.
        var notes = goods.Where(line => line.Kind == SalesDocumentKinds.CreditNote).Select(line => line.InvoiceId).ToHashSet();
        var invoices = goods.Where(line => line.Kind != SalesDocumentKinds.CreditNote).Select(line => line.InvoiceId).ToHashSet();
        var booked = await costs.BookedAsync(invoices, notes, cancellationToken);
        if (booked.IsFailure)
        {
            return Result.Failure<Dictionary<Guid, decimal?>>(booked.Error!);
        }

        var totals = goods.Select(line => line.ProductId).Distinct().ToDictionary(id => id, _ => (decimal?)0m);
        foreach (var row in booked.Value.Where(row => totals.ContainsKey(row.ProductId)))
        {
            totals[row.ProductId] += notes.Contains(row.DocumentId) ? -row.Cost.Amount : row.Cost.Amount;
        }

        return Result.Success(totals);
    }

    /// <summary>
    /// Quantity x the list's price on the day of the sale, rounded on every document line, so the totals add what the rows show. A
    /// return takes the price of its sale. One line without a price leaves the whole product without a cost.
    /// </summary>
    private async Task<Result<Dictionary<Guid, decimal?>>> ListCostsAsync(
        Guid listId,
        bool isCostList,
        List<PostedLineInfo> goods,
        CancellationToken cancellationToken)
    {
        static ProductOnDate Sold(PostedLineInfo line) => new(line.ProductId, line.OriginalSaleDate ?? line.SaleDate);

        // A price-only credit note moved no goods, so it needs no price.
        var moved = goods.Where(line => line.Quantity != 0m).ToList();
        var wanted = moved.Select(Sold).ToHashSet();
        var prices = isCostList
            ? await costs.CostListPricesAsync(wanted, cancellationToken)
            : Result.Success(await priceLists.PricesAsync(listId, wanted, cancellationToken));
        if (prices.IsFailure)
        {
            return Result.Failure<Dictionary<Guid, decimal?>>(prices.Error!);
        }

        var totals = goods.Select(line => line.ProductId).Distinct().ToDictionary(id => id, _ => (decimal?)0m);
        foreach (var line in moved)
        {
            // Null stays null: adding to it keeps the product without a cost.
            totals[line.ProductId] += prices.Value.TryGetValue(Sold(line), out var price)
                ? Signed(line, decimal.Round(line.Quantity * price.UnitPrice, 2, MidpointRounding.AwayFromZero))
                : (decimal?)null;
        }

        return Result.Success(totals);
    }

    private static bool ChecksLedger(ProductReportQuery query) =>
        query is { WithLedgerCheck: true, WarehouseId: null, Search: null, After: null };

    private Task<ReconciliationView> LedgerCheckAsync(
        ProductReportQuery query,
        Source source,
        IReadOnlyList<PostedNetInfo> documents,
        CancellationToken cancellationToken) =>
        ReportService.SalesReconciliationAsync(
            ledger, query.From, query.To, documents, source.Currency, filtered: false, cancellationToken);

    private static (IReadOnlyList<T> Rows, string? NextCursor) Page<T>(
        IReadOnlyList<T> rows,
        ProductReportQuery query,
        Func<T, ProductPosition> position)
    {
        var remaining = query.After is { } after
            ? [.. rows.SkipWhile(row => ProductOrder.Instance.Compare(position(row), after) <= 0)]
            : rows;
        var page = remaining.Take(query.Limit).ToList();
        return (page, remaining.Count > page.Count && page.Count > 0 ? position(page[^1]).ToCursor() : null);
    }

    /// <summary>The sums and rows of the answer, after the shop filter and the search, in the report's order.</summary>
    private sealed record Source(
        Currency Currency,
        bool ShowVat,
        IReadOnlyList<PostedTotalInfo> Sums,
        IReadOnlyList<ProductFigures> Rows);
}
