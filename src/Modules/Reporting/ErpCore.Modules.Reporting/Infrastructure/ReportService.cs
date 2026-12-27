using ErpCore.Modules.Catalog.Contracts;
using ErpCore.Modules.Identity.Contracts;
using ErpCore.Modules.Inventory.Contracts;
using ErpCore.Modules.Ledger.Contracts;
using ErpCore.Modules.Parties.Contracts;
using ErpCore.Modules.Payments.Contracts;
using ErpCore.Modules.Reporting.Application;
using ErpCore.Modules.Sales.Contracts;
using ErpCore.SharedKernel;

namespace ErpCore.Modules.Reporting.Infrastructure;

/// <summary>
/// Composes the reports from the owner modules' query contracts (architecture rule 3): sales documents from Sales, balances from
/// Inventory and Payments, and the ledger's turnover and posted source ids for the reconciliation. It owns no schema and reads no other
/// module's tables.
/// </summary>
internal sealed class ReportService(
    ISalesInvoiceQuery sales,
    IStockQuery stock,
    IWarehouseQuery warehouses,
    IReceivableQuery receivables,
    ILedgerBalanceQuery ledger,
    IPartyQuery parties,
    IProductQuery products,
    ITenantProfileQuery profiles,
    IReservationQuery reservations,
    IClock clock) : IReportService
{
    internal static readonly Error MixedCurrency = new(
        "reporting.mixed_currency",
        "#18 keeps one base currency per company, so a report never adds two currencies together. One of the documents in this range is in another currency.");

    public async Task<Result<SalesReportView>> SalesAsync(SalesReportQuery query, CancellationToken cancellationToken)
    {
        var currency = await CurrencyAsync(cancellationToken);
        // The ledger's journal lines carry account codes only, so the reconciliation is over the whole period: filtering by customer
        // or product narrows the rows and the totals, never the comparison. The filtered case carries a note saying exactly that.
        var allLines = (await sales.PostedLinesAsync(query.From, query.To, warehouseIds: null, cancellationToken)).ToList();
        if (allLines.Any(line => !string.Equals(line.Currency, currency.Code, StringComparison.Ordinal)))
        {
            return Result.Failure<SalesReportView>(MixedCurrency);
        }

        var lines = allLines
            .Where(line => query.CustomerId is not { } customer || line.CustomerId == customer)
            .Where(line => query.ProductId is not { } product || line.ProductId == product)
            .ToList();

        var rows = query.Grouping switch
        {
            SalesGrouping.Customer => await ByCustomerAsync(lines, cancellationToken),
            SalesGrouping.Product => ByProduct(lines),
            _ => ByPeriod(lines),
        };

        var (quantity, unit) = Quantity(lines);
        var totals = new SalesTotals(
            lines.Sum(line => Signed(line, line.Net)),
            lines.Sum(line => Signed(line, line.Vat)),
            lines.Sum(line => Signed(line, line.Gross)),
            quantity,
            unit);

        var reconciliation = await SalesReconciliationAsync(
            ledger,
            query.From,
            query.To,
            allLines,
            currency,
            filtered: query.CustomerId is not null || query.ProductId is not null,
            cancellationToken);
        var page = Page(rows, query.Limit, query.Cursor, row => row.Key);
        return Result.Success(new SalesReportView(
            query.From,
            query.To,
            Name(query.Grouping),
            currency.Code,
            page.Rows,
            page.NextCursor,
            totals,
            reconciliation));
    }

    public async Task<Result<StockReportView>> StockAsync(StockReportQuery query, CancellationToken cancellationToken)
    {
        var currency = await CurrencyAsync(cancellationToken);
        var report = await stock.AsOfAsync(query.AsOf, cancellationToken);
        if (!string.Equals(report.Value.Currency.Code, currency.Code, StringComparison.Ordinal))
        {
            return Result.Failure<StockReportView>(MixedCurrency);
        }

        // Reservations are today's state only, so a past date leaves them out; a product reserved but not in stock gets a
        // row with balance and value zero. Orders that name no warehouse sit on the "No warehouse" line (a null warehouse).
        var reserved = query.WithReserved ? await reservations.ReservedAsync(cancellationToken) : [];
        var source = report.Rows
            .Select(row => new Holding(row.WarehouseId, row.ProductId, row.Quantity, row.Value.Amount, 0m))
            .Concat(reserved.Select(row => new Holding(row.WarehouseId, row.ProductId, 0m, 0m, row.Quantity)))
            .GroupBy(row => (row.WarehouseId, row.ProductId))
            .Select(group => new Holding(
                group.Key.WarehouseId,
                group.Key.ProductId,
                group.Sum(row => row.Quantity),
                group.Sum(row => row.Value),
                group.Sum(row => row.Reserved)))
            .Where(row => query.WarehouseId is not { } warehouse || row.WarehouseId == warehouse)
            .ToList();
        // Goods on the way are in no warehouse. Under a warehouse filter those going to it show apart and stay out of its total.
        var onTheWay = report.OnTheWay
            .Where(row => query.WarehouseId is not { } warehouse || row.Key.DestinationWarehouseId == warehouse)
            .ToList();
        var names = await products.GetNamesAsync(
            [.. source.Select(row => row.ProductId).Concat(onTheWay.Select(row => row.Key.ProductId)).Distinct()],
            cancellationToken);
        string ProductName(Guid id) => names.GetValueOrDefault(id, id.ToString());
        if (!string.IsNullOrWhiteSpace(query.ProductContains))
        {
            var needle = Fold(query.ProductContains.Trim());
            bool Matches(Guid product) => Fold(ProductName(product)).Contains(needle, StringComparison.Ordinal);
            source = [.. source.Where(row => Matches(row.ProductId))];
            onTheWay = [.. onTheWay.Where(row => Matches(row.Key.ProductId))];
        }

        var units = await products.GetUnitCodesAsync(
            [.. source.Select(row => row.ProductId).Concat(onTheWay.Select(row => row.Key.ProductId)).Distinct()],
            cancellationToken);
        var apart = await ApartAsync(onTheWay, ProductName, units, cancellationToken);
        var apartValue = query.WarehouseId is null ? onTheWay.Sum(row => row.Value.Amount) : 0m;
        var reconciliation = query.WithCost ? await StockReconciliationAsync(report, query.AsOf, cancellationToken) : null;
        var view = query.Grouping is { } grouping
            ? await ByWarehouseAsync(query, grouping, report, source, apart, apartValue, ProductName, units, reconciliation, cancellationToken)
            : ByProductOnly(query, report, source, apart, apartValue, ProductName, units, reconciliation);
        if (reconciliation is not null)
        {
            // Beside the ledger check: the parts by goods state against the balances, as they are now (plan 58).
            view = view with { PartsCheck = await stock.CheckPartsAsync(cancellationToken) };
        }

        if (apart.Count > 0)
        {
            var rows = apart.Select(item => item.Row).ToList();
            view = view with
            {
                OnTheWayGroups = OnTheWayGroups(rows),
                OnTheWayTotal = OnTheWaySum(null, null, null, rows),
                OnTheWayInTotal = query.WarehouseId is null,
            };
        }

        if (query.WithParts)
        {
            view = WithParts(view, query.WarehouseId, report);
        }

        return Result.Success(query.WithCost ? view : view.WithoutCost());
    }

    /// <summary>
    /// The rows of the page with their split by series and state. A row none of which is of a series or not New stays as it is, and
    /// so do the totals and subtotals.
    /// </summary>
    private static StockReportView WithParts(StockReportView view, Guid? warehouseFilter, StockAsOfReport report)
    {
        var inStock = report.Parts ?? [];
        var byWarehouse = inStock.ToLookup(part => (part.WarehouseId, part.ProductId), part => part.Part);
        var byProduct = inStock
            .Where(part => warehouseFilter is not { } warehouse || part.WarehouseId == warehouse)
            .ToLookup(part => part.ProductId, part => part.Part);
        var onTheWay = report.OnTheWay.ToDictionary(
            row => (row.Key.DestinationWarehouseId, row.Key.ProductId, Kind: row.Key.GoingBack ? "back" : "to"),
            row => row.Parts);

        IReadOnlyList<StockPart> Apart(StockRow row)
        {
            if (row.OnTheWay is { } kind)
            {
                return onTheWay.GetValueOrDefault((row.WarehouseId!.Value, row.ProductId, kind)) ?? [];
            }

            // Without a grouping a row is the product in every warehouse; with one, a row of no warehouse holds only reservations.
            if (view.Grouping is null)
            {
                return [.. byProduct[row.ProductId]];
            }

            return row.WarehouseId is { } warehouse ? [.. byWarehouse[(warehouse, row.ProductId)]] : [];
        }

        return view with
        {
            Rows =
            [
                .. view.Rows.Select(row =>
                {
                    var apart = Apart(row);
                    return apart.Count == 0
                        ? row
                        : row with
                        {
                            Parts = StockSplit.Of(row.Quantity, apart),
                            SellableQuantity = StockSplit.Sellable(row.Quantity, apart),
                        };
                }),
            ],
        };
    }

    /// <summary>
    /// The rows of the goods on the way, with their page keys: <c>~</c> sorts after every hex id and after the "No warehouse" key,
    /// so they are the last rows of the report, and the key carries the destination, the product and the kind.
    /// </summary>
    private async Task<List<(string Key, StockRow Row)>> ApartAsync(
        List<StockOnTheWayRow> onTheWay,
        Func<Guid, string> productName,
        IReadOnlyDictionary<Guid, string> units,
        CancellationToken cancellationToken)
    {
        if (onTheWay.Count == 0)
        {
            return [];
        }

        var warehouseNames = await warehouses.GetNamesAsync(
            [.. onTheWay.Select(row => row.Key.DestinationWarehouseId).Distinct()],
            cancellationToken);
        return
        [
            .. onTheWay
                .Select(row =>
                {
                    var (destination, product, goingBack) = row.Key;
                    var kind = goingBack ? "back" : "to";
                    return (
                        Key: $"~{destination:N}{product:N}{kind}",
                        Row: new StockRow(
                            product,
                            productName(product),
                            row.Quantity,
                            row.Value.Amount,
                            destination,
                            warehouseNames.GetValueOrDefault(destination, destination.ToString()),
                            Unit: units.GetValueOrDefault(product),
                            OnTheWay: kind));
                })
                .OrderBy(row => row.Key, StringComparer.Ordinal),
        ];
    }

    /// <summary>One subtotal per destination and direction: the goods still going to a receiver first, then those going back.</summary>
    private static List<StockOnTheWayTotal> OnTheWayGroups(IReadOnlyList<StockRow> rows) =>
    [
        .. rows
            .GroupBy(row => (Back: row.OnTheWay == "back", row.WarehouseId))
            .OrderBy(group => group.Key.Back)
            .ThenBy(group => group.Key.WarehouseId?.ToString("N"), StringComparer.Ordinal)
            .Select(group => OnTheWaySum(group.Key.WarehouseId, group.First().WarehouseName, group.First().OnTheWay, [.. group])),
    ];

    private static StockOnTheWayTotal OnTheWaySum(Guid? warehouseId, string? warehouseName, string? kind, IReadOnlyList<StockRow> rows)
    {
        var (unit, shared) = SharedUnit(rows.Select(row => row.Unit));
        return new StockOnTheWayTotal(
            warehouseId,
            warehouseName,
            kind,
            shared ? rows.Sum(row => row.Quantity) : null,
            rows.Sum(row => row.Value),
            unit);
    }

    private static StockReportView ByProductOnly(
        StockReportQuery query,
        StockAsOfReport report,
        IReadOnlyList<Holding> source,
        IReadOnlyList<(string Key, StockRow Row)> apart,
        decimal apartValue,
        Func<Guid, string> productName,
        IReadOnlyDictionary<Guid, string> units,
        ReconciliationView? reconciliation)
    {
        var holdings = source
            .GroupBy(row => row.ProductId)
            .Select(group => new Holding(
                null,
                group.Key,
                group.Sum(row => row.Quantity),
                group.Sum(row => row.Value),
                group.Sum(row => row.Reserved)))
            .Where(holding => holding.Shown)
            .OrderBy(holding => holding.ProductId.ToString("N"), StringComparer.Ordinal)
            .ToList();

        var rows = holdings
            .Select(holding => (Key: holding.ProductId.ToString("N"), Row: new StockRow(
                holding.ProductId,
                productName(holding.ProductId),
                holding.Quantity,
                holding.Value,
                Reserved: query.WithReserved ? holding.Reserved : null,
                Unit: units.GetValueOrDefault(holding.ProductId))))
            .ToList();
        rows.AddRange(apart);

        var page = Page(rows, query.Limit, query.Cursor, row => row.Key);
        var (unit, shared) = SharedUnit(holdings.Select(holding => units.GetValueOrDefault(holding.ProductId)));
        decimal? total = shared ? holdings.Sum(holding => holding.Quantity) : null;
        return new StockReportView(
            query.AsOf,
            report.Value.Currency.Code,
            [.. page.Rows.Select(row => row.Row)],
            total,
            query.Filtered ? holdings.Sum(holding => holding.Value) + apartValue : report.Value.Amount,
            page.NextCursor,
            reconciliation,
            TotalReserved: query.WithReserved && shared ? holdings.Sum(holding => holding.Reserved) : null,
            TotalUnit: unit);
    }

    /// <summary>
    /// The warehouse breakdown: one row per warehouse and product, ordered by the chosen group first, with every group's
    /// subtotal summed here in decimals so the browser never adds money. The grand total is the same figure the one-row-per-product
    /// report gives, so it still reconciles to the ledger. Reservations without a warehouse sort last, as "No warehouse".
    /// </summary>
    private async Task<StockReportView> ByWarehouseAsync(
        StockReportQuery query,
        StockGrouping grouping,
        StockAsOfReport report,
        IReadOnlyList<Holding> source,
        IReadOnlyList<(string Key, StockRow Row)> apart,
        decimal apartValue,
        Func<Guid, string> productName,
        IReadOnlyDictionary<Guid, string> units,
        ReconciliationView? reconciliation,
        CancellationToken cancellationToken)
    {
        var held = source.Where(row => row.Shown).ToList();
        var warehouseNames = await warehouses.GetNamesAsync(
            [.. held.Select(row => row.WarehouseId).OfType<Guid>().Distinct()],
            cancellationToken);
        string WarehouseName(Guid? id) =>
            id is { } known ? warehouseNames.GetValueOrDefault(known, known.ToString()) : StockReportView.NoWarehouse;

        // A null warehouse keys as "zzz…", after every hex id, so the "No warehouse" line comes last and the cursor still orders.
        static string WarehouseKey(Guid? id) => id is { } known ? known.ToString("N") : new string('z', 32);
        string GroupKey(Holding row) => grouping == StockGrouping.Warehouse ? WarehouseKey(row.WarehouseId) : row.ProductId.ToString("N");
        string Key(Holding row) => grouping == StockGrouping.Warehouse
            ? $"{WarehouseKey(row.WarehouseId)}{row.ProductId:N}"
            : $"{row.ProductId:N}{WarehouseKey(row.WarehouseId)}";

        var rows = held
            .OrderBy(Key, StringComparer.Ordinal)
            .Select(row => (Key: Key(row), Row: new StockRow(
                row.ProductId,
                productName(row.ProductId),
                row.Quantity,
                row.Value,
                row.WarehouseId,
                WarehouseName(row.WarehouseId),
                query.WithReserved ? row.Reserved : null,
                units.GetValueOrDefault(row.ProductId))))
            .ToList();

        rows.AddRange(apart);

        var groups = held
            .GroupBy(GroupKey)
            .OrderBy(group => group.Key, StringComparer.Ordinal)
            .Select(group =>
            {
                var first = group.First();
                var (unit, shared) = SharedUnit(group.Select(row => units.GetValueOrDefault(row.ProductId)));
                return new StockGroupTotal(
                    grouping == StockGrouping.Warehouse ? first.WarehouseId : first.ProductId,
                    grouping == StockGrouping.Warehouse ? WarehouseName(first.WarehouseId) : productName(first.ProductId),
                    shared ? group.Sum(row => row.Quantity) : null,
                    group.Sum(row => row.Value),
                    query.WithReserved && shared ? group.Sum(row => row.Reserved) : null,
                    unit);
            })
            .ToList();

        var page = Page(rows, query.Limit, query.Cursor, row => row.Key);
        var (totalUnit, totalShared) = SharedUnit(held.Select(row => units.GetValueOrDefault(row.ProductId)));
        return new StockReportView(
            query.AsOf,
            report.Value.Currency.Code,
            [.. page.Rows.Select(row => row.Row)],
            totalShared ? held.Sum(row => row.Quantity) : null,
            query.Filtered ? held.Sum(row => row.Value) + apartValue : report.Value.Amount,
            page.NextCursor,
            reconciliation,
            grouping,
            groups,
            query.WithReserved && totalShared ? held.Sum(row => row.Reserved) : null,
            totalUnit);
    }

    /// <summary>Folds case the way the record search does: the Azerbaijani i, ı, I and İ are one letter.</summary>
    internal static string Fold(string text) =>
        text.Replace('İ', 'i').Replace('I', 'i').Replace('ı', 'i').ToLowerInvariant();

    public async Task<Result<ReceivablesReportView>> ReceivablesAsync(
        ReceivablesReportQuery query,
        CancellationToken cancellationToken)
    {
        var currency = await CurrencyAsync(cancellationToken);
        var report = await receivables.OpenItemsAsync(query.AsOf, cancellationToken);
        var documents = await sales.PostedAsync(null, query.AsOf, cancellationToken);
        if (report.Items.Any(item => !string.Equals(item.Outstanding.Currency.Code, currency.Code, StringComparison.Ordinal))
            || documents.Any(document => !string.Equals(document.Currency, currency.Code, StringComparison.Ordinal)))
        {
            return Result.Failure<ReceivablesReportView>(MixedCurrency);
        }

        var items = report.Items
            .Where(item => query.CustomerId is not { } customer || item.CustomerId == customer)
            .ToList();
        var names = await parties.GetNamesAsync([.. items.Select(item => item.CustomerId).Distinct()], cancellationToken);

        var rows = items
            .GroupBy(item => item.CustomerId)
            .Select(group => CustomerRow(group.Key, names.GetValueOrDefault(group.Key, group.Key.ToString()), group, query.AsOf))
            .OrderBy(row => row.CustomerId.ToString("N"), StringComparer.Ordinal)
            .ToList();

        var totals = new ReceivablesTotals(
            rows.Sum(row => row.Current),
            rows.Sum(row => row.Days1To30),
            rows.Sum(row => row.Days31To60),
            rows.Sum(row => row.Days61To90),
            rows.Sum(row => row.Over90),
            rows.Sum(row => row.CreditBalance),
            rows.Sum(row => row.Total));

        var reconciliation = await ReceivablesReconciliationAsync(query.AsOf, documents, report.Payments, report.Refunds, report.Applications, report.Debts, currency, cancellationToken);
        var page = Page(rows, query.Limit, query.Cursor, row => row.CustomerId.ToString("N"));
        return Result.Success(new ReceivablesReportView(
            query.AsOf,
            currency.Code,
            page.Rows,
            page.NextCursor,
            totals,
            reconciliation));
    }

    public async Task<Result<DashboardView>> DashboardAsync(DashboardQuery query, CancellationToken cancellationToken)
    {
        var currency = await CurrencyAsync(cancellationToken);
        decimal? salesThisMonth = null;
        decimal? salesLastMonth = null;
        IReadOnlyList<TrendPoint>? trend = null;
        decimal? open = null;
        decimal? overdue = null;
        decimal? stockValue = null;
        int? outOfStock = null;
        List<StockOnTheWayTotal>? stockOnTheWay = null;

        var monthStart = new DateOnly(query.Today.Year, query.Today.Month, 1);
        var monthEnd = monthStart.AddMonths(1).AddDays(-1);
        if (query.IncludeSales)
        {
            // One read for the whole year of trend, so the KPI and the bar chart cannot disagree.
            var lines = await sales.PostedLinesAsync(monthStart.AddMonths(-11), monthEnd, warehouseIds: null, cancellationToken);
            if (lines.Any(line => !string.Equals(line.Currency, currency.Code, StringComparison.Ordinal)))
            {
                return Result.Failure<DashboardView>(MixedCurrency);
            }

            decimal Net(DateOnly from, DateOnly to) => lines
                .Where(line => line.IssueDate >= from && line.IssueDate <= to)
                .Sum(line => Signed(line, line.Net));

            salesThisMonth = Net(monthStart, monthEnd);
            salesLastMonth = Net(monthStart.AddMonths(-1), monthStart.AddDays(-1));
            trend =
            [
                .. Enumerable.Range(0, 12)
                    .Select(offset => monthStart.AddMonths(offset - 11))
                    .Select(start => new TrendPoint(
                        start.ToString("yyyy-MM", System.Globalization.CultureInfo.InvariantCulture),
                        Net(start, start.AddMonths(1).AddDays(-1)))),
            ];
        }

        if (query.IncludeReceivables)
        {
            var openItems = await receivables.OpenItemsAsync(query.Today, cancellationToken);
            var owing = openItems.Items.Where(item => item.Outstanding.Amount > 0m).ToList();
            open = owing.Sum(item => item.Outstanding.Amount);
            overdue = owing.Where(item => (item.DueDate ?? item.IssueDate) < query.Today).Sum(item => item.Outstanding.Amount);
        }

        if (query.IncludeStock)
        {
            var report = await stock.AsOfAsync(query.Today, cancellationToken);
            stockValue = query.IncludeStockValue ? report.Value.Amount : null;
            // The part of that value that is in no warehouse yet, one line per destination and direction.
            if (query.IncludeStockValue && report.OnTheWay.Count > 0)
            {
                var names = await warehouses.GetNamesAsync(
                    [.. report.OnTheWay.Select(row => row.Key.DestinationWarehouseId).Distinct()],
                    cancellationToken);
                stockOnTheWay =
                [
                    .. report.OnTheWay
                        .GroupBy(row => (row.Key.GoingBack, row.Key.DestinationWarehouseId))
                        .OrderBy(group => group.Key.GoingBack)
                        .ThenBy(group => group.Key.DestinationWarehouseId.ToString("N"), StringComparer.Ordinal)
                        .Select(group => new StockOnTheWayTotal(
                            group.Key.DestinationWarehouseId,
                            names.GetValueOrDefault(group.Key.DestinationWarehouseId, group.Key.DestinationWarehouseId.ToString()),
                            group.Key.GoingBack ? "back" : "to",
                            null,
                            group.Sum(row => row.Value.Amount))),
                ];
            }

            // "Low stock" without a reorder level in v0.1: a product that ever moved and now holds nothing that may be sold.
            var notSellable = (report.Parts ?? [])
                .Where(part => !part.Part.CanBeSold)
                .GroupBy(part => part.ProductId)
                .ToDictionary(group => group.Key, group => group.Sum(part => part.Part.Quantity));
            outOfStock = report.Rows
                .GroupBy(row => row.ProductId)
                .Count(group => group.Sum(row => row.Quantity) - notSellable.GetValueOrDefault(group.Key) <= 0m);
        }

        return Result.Success(new DashboardView(
            query.Today,
            currency.Code,
            salesThisMonth,
            salesLastMonth,
            trend,
            open,
            overdue,
            stockValue,
            outOfStock,
            stockOnTheWay));
    }

    internal static decimal Signed(PostedLineInfo line, decimal amount) =>
        line.Kind == SalesDocumentKinds.CreditNote ? -amount : amount;

    private async Task<SalesRow[]> ByCustomerAsync(List<PostedLineInfo> lines, CancellationToken cancellationToken)
    {
        var names = await parties.GetNamesAsync([.. lines.Select(line => line.CustomerId).Distinct()], cancellationToken);
        return
        [
            .. lines
                .GroupBy(line => line.CustomerId)
                .Select(group => SalesRowOf(group,
                    group.Key.ToString("N"),
                    names.GetValueOrDefault(group.Key, group.Key.ToString()),
                    group.Sum(line => Signed(line, line.Net)),
                    group.Sum(line => Signed(line, line.Vat)),
                    group.Sum(line => Signed(line, line.Gross))))
                .OrderBy(row => row.Key, StringComparer.Ordinal),
        ];
    }

    internal static SalesRow[] ByProduct(IReadOnlyList<PostedLineInfo> lines) =>
    [
        .. lines
            .GroupBy(line => line.ProductId)
            .Select(group => SalesRowOf(group,
                group.Key.ToString("N"),
                group.Last().ProductName,
                group.Sum(line => Signed(line, line.Net)),
                group.Sum(line => Signed(line, line.Vat)),
                group.Sum(line => Signed(line, line.Gross))))
            .OrderBy(row => row.Key, StringComparer.Ordinal),
    ];

    private static SalesRow[] ByPeriod(List<PostedLineInfo> lines) =>
    [
        .. lines
            .GroupBy(line => line.IssueDate.ToString("yyyy-MM", System.Globalization.CultureInfo.InvariantCulture))
            .Select(group => SalesRowOf(group,
                group.Key,
                group.Key,
                group.Sum(line => Signed(line, line.Net)),
                group.Sum(line => Signed(line, line.Vat)),
                group.Sum(line => Signed(line, line.Gross))))
            .OrderBy(row => row.Key, StringComparer.Ordinal),
    ];

    private static SalesRow SalesRowOf(
        IEnumerable<PostedLineInfo> lines,
        string key,
        string label,
        decimal net,
        decimal vat,
        decimal gross)
    {
        var (quantity, unit) = Quantity(lines);
        return new SalesRow(key, label, net, vat, gross, quantity, unit);
    }

    // The unit stored on the line, not the product card's: a product's unit may have changed since the sale.
    // A line without a quantity (a price change) adds nothing, so its unit cannot make the row a mixed one; a row of such lines
    // only is zero, in their unit when they share it.
    internal static (decimal? Quantity, string? Unit) Quantity(IEnumerable<PostedLineInfo> lines)
    {
        var all = lines.ToList();
        var counted = all.Where(line => line.Quantity != 0m).ToList();
        if (counted.Count == 0)
        {
            return (0m, SharedUnit(all.Select(line => line.UnitCode)).Unit);
        }

        var (unit, shared) = SharedUnit(counted.Select(line => line.UnitCode));
        return (shared ? counted.Sum(line => Signed(line, line.Quantity)) : null, unit);
    }

    /// <summary>
    /// Whether quantities in these units can be added, and the unit they are in: only when all share one. Nothing adds up to zero;
    /// an unknown unit (null) is not added to a known one.
    /// </summary>
    private static (string? Unit, bool Shared) SharedUnit(IEnumerable<string?> unitCodes)
    {
        var codes = unitCodes.Distinct().Take(2).ToList();
        return codes switch
        {
            [] => (null, true),
            [{ } code] => (code, true),
            _ => (null, false),
        };
    }

    private static ReceivablesRow CustomerRow(Guid customerId, string name, IEnumerable<OpenReceivableItem> items, DateOnly asOf)
    {
        decimal current = 0m, days1To30 = 0m, days31To60 = 0m, days61To90 = 0m, over90 = 0m, credit = 0m;
        foreach (var item in items)
        {
            var outstanding = item.Outstanding.Amount;
            if (outstanding < 0m)
            {
                credit += outstanding;
                continue;
            }

            // A document posted before the term existed has no due date; it ages from its issue date rather than disappearing or being
            // called overdue on the day it was issued.
            var overdueDays = asOf.DayNumber - (item.DueDate ?? item.IssueDate).DayNumber;
            switch (overdueDays)
            {
                case <= 0:
                    current += outstanding;
                    break;
                case <= 30:
                    days1To30 += outstanding;
                    break;
                case <= 60:
                    days31To60 += outstanding;
                    break;
                case <= 90:
                    days61To90 += outstanding;
                    break;
                default:
                    over90 += outstanding;
                    break;
            }
        }

        return new ReceivablesRow(
            customerId,
            name,
            current,
            days1To30,
            days31To60,
            days61To90,
            over90,
            credit,
            current + days1To30 + days31To60 + days61To90 + over90 + credit);
    }

    /// <summary>The posted sales of a period against the ledger's revenue; <paramref name="lines"/> is every posted line of it.</summary>
    internal static async Task<ReconciliationView> SalesReconciliationAsync(
        ILedgerBalanceQuery ledger,
        DateOnly from,
        DateOnly to,
        IReadOnlyList<PostedLineInfo> lines,
        Currency currency,
        bool filtered,
        CancellationToken cancellationToken)
    {
        var invoices = lines.Where(line => line.Kind == SalesDocumentKinds.Invoice).Select(line => line.InvoiceId).Distinct().ToList();
        var notes = lines.Where(line => line.Kind == SalesDocumentKinds.CreditNote).Select(line => line.InvoiceId).Distinct().ToList();

        var posted = new HashSet<Guid>(await ledger.PostedSourceIdsAsync(LedgerSourceTypes.SalesInvoice, from, to, cancellationToken));
        posted.UnionWith(await ledger.PostedSourceIdsAsync(LedgerSourceTypes.SalesCreditNote, from, to, cancellationToken));
        var failed = new HashSet<Guid>(await ledger.FailedSourceIdsAsync(LedgerSourceTypes.SalesInvoice, cancellationToken));
        failed.UnionWith(await ledger.FailedSourceIdsAsync(LedgerSourceTypes.SalesCreditNote, cancellationToken));

        // A zero-value document posts no line, so the ledger rightly has no entry for it: it is neither pending nor a difference.
        var zeroValue = lines
            .GroupBy(line => line.InvoiceId)
            .Where(group => group.Sum(line => Math.Abs(line.Gross)) == 0m)
            .Select(group => group.Key)
            .ToHashSet();
        var pending = invoices.Concat(notes)
            .Where(id => !zeroValue.Contains(id))
            .Count(id => !posted.Contains(id) && !failed.Contains(id));

        var subLedger = lines.Where(line => posted.Contains(line.InvoiceId)).Sum(line => Signed(line, line.Net));
        var turnover = await ledger.TurnoverAsync("revenue", from, to, cancellationToken);
        var ledgerNet = turnover.Credit - turnover.Debit;
        return new ReconciliationView(
            subLedger == ledgerNet,
            subLedger,
            ledgerNet,
            subLedger - ledgerNet,
            pending,
            await ledger.UnresolvedFailureCountAsync(cancellationToken),
            0m,
            currency.Code,
            filtered ? ReconciliationNotes.UnfilteredOnly : null);
    }

    private async Task<ReconciliationView> StockReconciliationAsync(
        StockAsOfReport report,
        DateOnly asOf,
        CancellationToken cancellationToken)
    {
        // An opening's entry has a source type of its own; its movements are as much stock movements as a receipt's.
        var posted = await PostedIdsAsync(LedgerSourceTypes.InventoryMovement, null, asOf, cancellationToken);
        posted.UnionWith(await PostedIdsAsync(LedgerSourceTypes.InventoryOpening, null, asOf, cancellationToken));
        var failed = (await ledger.FailedSourceIdsAsync(LedgerSourceTypes.InventoryMovement, cancellationToken))
            .Concat(await ledger.FailedSourceIdsAsync(LedgerSourceTypes.InventoryOpening, cancellationToken))
            .ToHashSet();
        var pending = report.PostableMovements.Count(movement => !posted.Contains(movement.Id) && !failed.Contains(movement.Id));

        // A sale's cost is in its document's entry. Booked at any date counts: an entry dated after the report is not on its way.
        var booked = await PostedIdsAsync(LedgerSourceTypes.SalesInvoice, null, null, cancellationToken);
        booked.UnionWith(await PostedIdsAsync(LedgerSourceTypes.SalesCreditNote, null, null, cancellationToken));
        booked.UnionWith(await ledger.FailedSourceIdsAsync(LedgerSourceTypes.SalesInvoice, cancellationToken));
        booked.UnionWith(await ledger.FailedSourceIdsAsync(LedgerSourceTypes.SalesCreditNote, cancellationToken));
        pending += report.SalesDocuments.Count(document => !booked.Contains(document));

        // Counts have their own rule, because one from before counts were posted must not read as in flight forever. A refused one
        // is neither: the failures banner shows it.
        var unbooked = report.CountMovements
            .Where(movement => !posted.Contains(movement.Id) && !failed.Contains(movement.Id))
            .ToList();
        var since = clock.UtcNow - JournalDelay.Pending;
        pending += unbooked.Count(movement => movement.OccurredAt > since);
        var notPosted = report.NotPostedValue.Amount
            + unbooked.Where(movement => movement.OccurredAt <= since).Sum(movement => movement.TotalCost);

        // The report's own figure: every movement counts, because a sales-driven issue is booked by its invoice's entry and a transfer
        // nets to zero. What the ledger has not booked yet is the pending count; what it never books is NotPostedToLedger.
        var turnover = await ledger.TurnoverAsync("inventory", null, asOf, cancellationToken);
        var ledgerBalance = turnover.Debit - turnover.Credit;
        var subLedger = report.Value.Amount;
        return new ReconciliationView(
            subLedger == ledgerBalance,
            subLedger,
            ledgerBalance,
            subLedger - ledgerBalance,
            pending,
            await ledger.UnresolvedFailureCountAsync(cancellationToken),
            notPosted,
            report.Value.Currency.Code,
            null);
    }

    private async Task<ReconciliationView> ReceivablesReconciliationAsync(
        DateOnly asOf,
        IReadOnlyList<PostedDocumentInfo> documents,
        IReadOnlyList<OpenPayment> payments,
        IReadOnlyList<OpenRefund> refunds,
        IReadOnlyList<OpenApplication> applications,
        IReadOnlyList<OpenDebtRow> debts,
        Currency currency,
        CancellationToken cancellationToken)
    {
        var postedInvoices = await PostedIdsAsync(LedgerSourceTypes.SalesInvoice, null, asOf, cancellationToken);
        var postedNotes = await PostedIdsAsync(LedgerSourceTypes.SalesCreditNote, null, asOf, cancellationToken);
        // A payment, refund or use of advance money taken back is a row of its own with a negative amount, booked under a source type of its own.
        var postedPayments = await PostedIdsAsync(LedgerSourceTypes.Payment, null, asOf, cancellationToken);
        postedPayments.UnionWith(await PostedIdsAsync(LedgerSourceTypes.PaymentReversal, null, asOf, cancellationToken));
        var postedRefunds = await PostedIdsAsync(LedgerSourceTypes.Refund, null, asOf, cancellationToken);
        postedRefunds.UnionWith(await PostedIdsAsync(LedgerSourceTypes.RefundReversal, null, asOf, cancellationToken));
        var postedApplications = await PostedIdsAsync(LedgerSourceTypes.AdvanceApplication, null, asOf, cancellationToken);
        postedApplications.UnionWith(await PostedIdsAsync(LedgerSourceTypes.AdvanceUnapply, null, asOf, cancellationToken));
        var failed = new HashSet<Guid>(await ledger.FailedSourceIdsAsync(LedgerSourceTypes.SalesInvoice, cancellationToken));
        failed.UnionWith(await ledger.FailedSourceIdsAsync(LedgerSourceTypes.SalesCreditNote, cancellationToken));
        var failedPayments = new HashSet<Guid>(await ledger.FailedSourceIdsAsync(LedgerSourceTypes.Payment, cancellationToken));
        failedPayments.UnionWith(await ledger.FailedSourceIdsAsync(LedgerSourceTypes.PaymentReversal, cancellationToken));
        var failedRefunds = new HashSet<Guid>(await ledger.FailedSourceIdsAsync(LedgerSourceTypes.Refund, cancellationToken));
        failedRefunds.UnionWith(await ledger.FailedSourceIdsAsync(LedgerSourceTypes.RefundReversal, cancellationToken));
        var failedApplications = new HashSet<Guid>(await ledger.FailedSourceIdsAsync(LedgerSourceTypes.AdvanceApplication, cancellationToken));
        failedApplications.UnionWith(await ledger.FailedSourceIdsAsync(LedgerSourceTypes.AdvanceUnapply, cancellationToken));

        // Old debts have no sales document; the row that takes one back is negative and booked under its own source type.
        var postedDebts = await PostedIdsAsync(LedgerSourceTypes.OpeningReceivable, null, asOf, cancellationToken);
        postedDebts.UnionWith(await PostedIdsAsync(LedgerSourceTypes.OpeningReceivableReversal, null, asOf, cancellationToken));
        var failedDebts = new HashSet<Guid>(await ledger.FailedSourceIdsAsync(LedgerSourceTypes.OpeningReceivable, cancellationToken));
        failedDebts.UnionWith(await ledger.FailedSourceIdsAsync(LedgerSourceTypes.OpeningReceivableReversal, cancellationToken));

        var invoices = documents.Where(document => document.Kind == SalesDocumentKinds.Invoice).ToList();
        var notes = documents.Where(document => document.Kind == SalesDocumentKinds.CreditNote).ToList();
        // A document whose posting is empty — a zero-value service invoice, a transfer — writes no journal entry
        // (LedgerPostingService.cs:90), so the ledger rightly has no entry for it: it is neither pending nor a difference.
        // A zero-value goods invoice still posts its cost leg, so it is posted either way.
        // (Payments, refunds and advances used cannot be zero: Payments records only positive amounts.)
        var pending = invoices.Count(document => document.Gross != 0m && !postedInvoices.Contains(document.Id) && !failed.Contains(document.Id))
            + notes.Count(document => document.Gross != 0m && !postedNotes.Contains(document.Id) && !failed.Contains(document.Id))
            + payments.Count(payment => !postedPayments.Contains(payment.Id) && !failedPayments.Contains(payment.Id))
            + refunds.Count(refund => !postedRefunds.Contains(refund.Id) && !failedRefunds.Contains(refund.Id))
            + applications.Count(use => !postedApplications.Contains(use.Id) && !failedApplications.Contains(use.Id))
            + debts.Count(debt => !postedDebts.Contains(debt.Id) && !failedDebts.Contains(debt.Id));

        // The table's own Total, less what the ledger has not booked yet. The table's rows are invoices up to the date, so a credit
        // note or money whose invoice is dated later stands in no row, and account 211 holding it must read as a difference.
        var listed = invoices.Select(document => document.Id).ToHashSet();
        var subLedger =
            invoices.Where(document => postedInvoices.Contains(document.Id)).Sum(document => document.Gross)
            - notes.Where(document => postedNotes.Contains(document.Id)
                    && document.CorrectsInvoiceId is { } corrected && listed.Contains(corrected))
                .Sum(document => document.Gross)
            - payments.Where(payment => postedPayments.Contains(payment.Id)
                    && (payment.InvoiceId is not { } paidInvoice || listed.Contains(paidInvoice)))
                .Sum(payment => payment.Amount)
            - applications.Where(use => postedApplications.Contains(use.Id) && listed.Contains(use.InvoiceId)).Sum(use => use.Amount)
            + refunds.Where(refund => postedRefunds.Contains(refund.Id) && listed.Contains(refund.InvoiceId)).Sum(refund => refund.Amount)
            + debts.Where(debt => postedDebts.Contains(debt.Id)).Sum(debt => debt.Amount);

        var turnover = await ledger.TurnoverAsync("receivables", null, asOf, cancellationToken);
        var ledgerBalance = turnover.Debit - turnover.Credit;
        return new ReconciliationView(
            subLedger == ledgerBalance,
            subLedger,
            ledgerBalance,
            subLedger - ledgerBalance,
            pending,
            await ledger.UnresolvedFailureCountAsync(cancellationToken),
            0m,
            currency.Code,
            null);
    }

    private async Task<HashSet<Guid>> PostedIdsAsync(
        string sourceType,
        DateOnly? from,
        DateOnly? until,
        CancellationToken cancellationToken) =>
        [.. await ledger.PostedSourceIdsAsync(sourceType, from, until, cancellationToken)];

    /// <summary>
    /// Keyset paging over the whole result: <paramref name="rows"/> is every group, the page starts after <paramref name="cursor"/>, and
    /// the totals the caller carries are always over the whole set.
    /// </summary>
    private static Paged<T> Page<T>(IReadOnlyList<T> rows, int limit, string? cursor, Func<T, string> key)
    {
        var take = Math.Clamp(limit, 1, ReportingLimits.ExportRows);
        var remaining = cursor is null
            ? rows
            : [.. rows.Where(row => string.CompareOrdinal(key(row), cursor) > 0)];
        var page = remaining.Take(take).ToList();
        // The cursor is the last row returned: the next page starts after it, so no row at a page boundary is skipped.
        var next = remaining.Count > take ? key(page[^1]) : null;
        return new Paged<T>(page, next);
    }

    private static string Name(SalesGrouping grouping) => grouping switch
    {
        SalesGrouping.Customer => "customer",
        SalesGrouping.Product => "product",
        _ => "period",
    };

    private async Task<Currency> CurrencyAsync(CancellationToken cancellationToken) =>
        (await profiles.GetCurrentAsync(cancellationToken)
            ?? throw new InvalidOperationException("A report is read inside a company.")).BaseCurrency;

    /// <summary>One warehouse's (or, summed, one product's) balance, value and reservation; a row with none of the three is not shown.</summary>
    private sealed record Holding(Guid? WarehouseId, Guid ProductId, decimal Quantity, decimal Value, decimal Reserved)
    {
        public bool Shown => Quantity != 0m || Value != 0m || Reserved != 0m;
    }

    private sealed record Paged<T>(IReadOnlyList<T> Rows, string? NextCursor);
}
