using ErpCore.Infrastructure.Records;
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
internal sealed partial class ReportService(
    ISalesInvoiceQuery sales,
    IStockQuery stock,
    IWarehouseQuery warehouses,
    IReceivableQuery receivables,
    IMoneyDayQuery money,
    ILedgerBalanceQuery ledger,
    IPartyQuery parties,
    IProductQuery products,
    ITenantProfileQuery profiles,
    IReservationQuery reservations,
    IClock clock) : IReportService
{
    /// <summary>How many customers the home page names.</summary>
    private const int TopCustomerCount = 5;

    internal static readonly Error MixedCurrency = new(
        "reporting.mixed_currency",
        "#18 keeps one base currency per company, so a report never adds two currencies together. One of the documents in this range is in another currency.");

    public async Task<Result<SalesReportView>> SalesAsync(SalesReportQuery query, CancellationToken cancellationToken)
    {
        var currency = await CurrencyAsync(cancellationToken);
        // The ledger's journal lines carry account codes only, so the reconciliation is over the whole period: filtering by customer
        // or product narrows the rows and the totals, never the comparison. The filtered case carries a note saying exactly that.
        var documents = await sales.PostedNetsAsync(query.From, query.To, cancellationToken);
        if (documents.Any(document => !string.Equals(document.Currency, currency.Code, StringComparison.Ordinal)))
        {
            return Result.Failure<SalesReportView>(MixedCurrency);
        }

        var by = query.Grouping switch
        {
            SalesGrouping.Customer => PostedTotalsBy.Customer,
            SalesGrouping.Product => PostedTotalsBy.Product,
            _ => PostedTotalsBy.Month,
        };
        var sums = await sales.PostedTotalsAsync(
            new PostedTotalsQuery(query.From, query.To, by, query.CustomerId, query.ProductId),
            cancellationToken);
        var rows = query.Grouping switch
        {
            SalesGrouping.Customer => await ByCustomerAsync(sums, cancellationToken),
            SalesGrouping.Product => ByProduct(sums),
            _ => ByPeriod(sums),
        };

        var (quantity, unit) = Quantity(sums);
        var totals = new SalesTotals(
            sums.Sum(sum => sum.Net),
            sums.Sum(sum => sum.Vat),
            sums.Sum(sum => sum.Gross),
            quantity,
            unit);

        var reconciliation = await SalesReconciliationAsync(
            ledger,
            query.From,
            query.To,
            documents,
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
        // Where no warehouse shows, the database adds them up: a row per product, not one per product and warehouse.
        var report = query is { Grouping: null, WarehouseId: null }
            ? await stock.AsOfByProductAsync(query.AsOf, cancellationToken)
            : await stock.AsOfAsync(query.AsOf, cancellationToken);
        if (!string.Equals(report.Value.Currency.Code, currency.Code, StringComparison.Ordinal))
        {
            return Result.Failure<StockReportView>(MixedCurrency);
        }

        // Reservations are today's state only, so a past date leaves them out; a product reserved but not in stock gets a
        // row with balance and value zero. Orders that name no warehouse sit on the "No warehouse" line (a null warehouse).
        var reserved = query.WithReserved ? await reservations.ReservedAsync(cancellationToken) : [];
        var source = Holdings(report.Rows, reserved, query.WarehouseId);
        // Goods on the way are in no warehouse. Under a warehouse filter those going to it show apart and stay out of its total.
        var onTheWay = report.OnTheWay
            .Where(row => query.WarehouseId is not { } warehouse || row.Key.DestinationWarehouseId == warehouse)
            .ToList();
        var labels = await products.GetLabelsAsync(
            [.. source.Select(row => row.ProductId).Concat(onTheWay.Select(row => row.Key.ProductId)).Distinct()],
            cancellationToken);
        string ProductName(Guid id) => labels.GetValueOrDefault(id)?.Name ?? id.ToString();
        string? Unit(Guid id) => labels.GetValueOrDefault(id)?.UnitCode;
        if (!string.IsNullOrWhiteSpace(query.ProductContains))
        {
            var needle = LikePattern.FoldSearch(query.ProductContains.Trim());
            bool Matches(Guid product) => LikePattern.FoldSearch(ProductName(product)).Contains(needle, StringComparison.Ordinal);
            source = [.. source.Where(row => Matches(row.ProductId))];
            onTheWay = [.. onTheWay.Where(row => Matches(row.Key.ProductId))];
        }

        var apart = await ApartAsync(onTheWay, ProductName, Unit, cancellationToken);
        var apartValue = query.WarehouseId is null ? onTheWay.Sum(row => row.Value.Amount) : 0m;
        var check = query is { WithCost: true, WithReconciliation: true } ? await BooksCheckAsync(query.AsOf, cancellationToken) : null;
        var reconciliation = check?.Reconciliation;
        var view = query.Grouping is { } grouping
            ? await ByWarehouseAsync(query, grouping, report, source, apart, apartValue, ProductName, Unit, reconciliation, cancellationToken)
            : ByProductOnly(query, report, source, apart, apartValue, ProductName, Unit, reconciliation);
        view = view with { PartsCheck = check?.PartsCheck };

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

    public async Task<Result<StockReconciliationView>> StockReconciliationAsync(
        DateOnly asOf,
        bool withCost,
        CancellationToken cancellationToken) =>
        Result.Success(withCost
            ? await BooksCheckAsync(asOf, cancellationToken)
            : new StockReconciliationView(asOf, null, null));

    private async Task<StockReconciliationView> BooksCheckAsync(DateOnly asOf, CancellationToken cancellationToken) => new(
        asOf,
        await StockReconciliationAsync(await stock.BooksAsOfAsync(asOf, cancellationToken), asOf, cancellationToken),
        // Beside the ledger check: the parts by goods state against the balances, as they are now (plan 58).
        await stock.CheckPartsAsync(cancellationToken));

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
        Func<Guid, string?> unitCode,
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
                            Unit: unitCode(product),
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

    /// <summary>
    /// Every stock row with what is reserved of it, then the reservations of what is not in stock. The stock rows are already one per
    /// warehouse and product, so only the reservations are looked up.
    /// </summary>
    private static List<Holding> Holdings(
        IReadOnlyList<StockAsOfRow> rows,
        IReadOnlyList<ReservationInfo> reserved,
        Guid? warehouseFilter)
    {
        bool Asked(Guid? id) => warehouseFilter is not { } warehouse || id == warehouse;
        var open = reserved
            .Where(row => Asked(row.WarehouseId))
            .GroupBy(row => (row.WarehouseId, row.ProductId))
            .ToDictionary(group => group.Key, group => group.Sum(row => row.Quantity));
        var holdings = new List<Holding>(rows.Count + open.Count);
        foreach (var row in rows.Where(row => Asked(row.WarehouseId)))
        {
            open.Remove((row.WarehouseId, row.ProductId), out var quantity);
            holdings.Add(new Holding(row.WarehouseId, row.ProductId, row.Quantity, row.Value.Amount, quantity));
        }

        holdings.AddRange(open.Select(row => new Holding(row.Key.WarehouseId, row.Key.ProductId, 0m, 0m, row.Value)));
        return holdings;
    }

    private static StockReportView ByProductOnly(
        StockReportQuery query,
        StockAsOfReport report,
        IReadOnlyList<Holding> source,
        IReadOnlyList<(string Key, StockRow Row)> apart,
        decimal apartValue,
        Func<Guid, string> productName,
        Func<Guid, string?> unitCode,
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
                Unit: unitCode(holding.ProductId))))
            .ToList();
        rows.AddRange(apart);

        var page = Page(rows, query.Limit, query.Cursor, row => row.Key);
        var (unit, shared) = SharedUnit(holdings.Select(holding => unitCode(holding.ProductId)));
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
        Func<Guid, string?> unitCode,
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
        string Key(Holding row) => grouping == StockGrouping.Warehouse
            ? $"{WarehouseKey(row.WarehouseId)}{row.ProductId:N}"
            : $"{row.ProductId:N}{WarehouseKey(row.WarehouseId)}";

        // The order of the keys without writing them: ids compare as their hex digits do.
        static int CompareIds(Guid? left, Guid? right) => (left, right) switch
        {
            ({ } one, { } other) => one.CompareTo(other),
            (null, null) => 0,
            (null, _) => 1,
            _ => -1,
        };
        var order = Comparer<Holding>.Create((left, right) =>
        {
            var warehouse = CompareIds(left.WarehouseId, right.WarehouseId);
            var product = left.ProductId.CompareTo(right.ProductId);
            return grouping == StockGrouping.Warehouse
                ? warehouse != 0 ? warehouse : product
                : product != 0 ? product : warehouse;
        });

        // Only the rows of the page are built, and one more that tells there is a next page: a large company has hundreds of
        // thousands of them. The subtotals and totals below are over all.
        var rows = held
            .Where(row => query.Cursor is not { } cursor || string.CompareOrdinal(Key(row), cursor) > 0)
            .Order(order)
            .Take(PageSize(query.Limit) + 1)
            .Select(row => (Key: Key(row), Row: new StockRow(
                row.ProductId,
                productName(row.ProductId),
                row.Quantity,
                row.Value,
                row.WarehouseId,
                WarehouseName(row.WarehouseId),
                query.WithReserved ? row.Reserved : null,
                unitCode(row.ProductId))))
            .ToList();

        rows.AddRange(apart);

        var groups = held
            .GroupBy(row => grouping == StockGrouping.Warehouse ? row.WarehouseId : row.ProductId)
            .OrderBy(group => group.Key, Comparer<Guid?>.Create(CompareIds))
            .Select(group =>
            {
                var first = group.First();
                var (unit, shared) = SharedUnit(group.Select(row => unitCode(row.ProductId)));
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
        var (totalUnit, totalShared) = SharedUnit(held.Select(row => unitCode(row.ProductId)));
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
        TopCustomers? top = null;

        var monthStart = new DateOnly(query.Today.Year, query.Today.Month, 1);
        var monthEnd = monthStart.AddMonths(1).AddDays(-1);
        if (query.IncludeSales)
        {
            // One read for the whole year of trend, so the KPI and the bar chart cannot disagree.
            var months = await sales.NetByMonthAsync(monthStart.AddMonths(-11), monthEnd, cancellationToken);
            if (months.Any(month => !string.Equals(month.Currency, currency.Code, StringComparison.Ordinal)))
            {
                return Result.Failure<DashboardView>(MixedCurrency);
            }

            decimal Net(DateOnly start) => months.Where(month => month.Month == start).Sum(month => month.Net);

            salesThisMonth = Net(monthStart);
            salesLastMonth = Net(monthStart.AddMonths(-1));
            trend =
            [
                .. Enumerable.Range(0, 12)
                    .Select(offset => monthStart.AddMonths(offset - 11))
                    .Select(start => new TrendPoint(
                        start.ToString("yyyy-MM", System.Globalization.CultureInfo.InvariantCulture),
                        Net(start))),
            ];
            top = await TopCustomersAsync(monthStart, query.Today, cancellationToken);
        }

        if (query.IncludeReceivables)
        {
            var owed = await receivables.TotalsAsOfAsync(query.Today, cancellationToken);
            open = owed.Open;
            overdue = owed.Overdue;
        }

        if (query.IncludeStock)
        {
            var summary = await stock.SummaryAsOfAsync(query.Today, cancellationToken);
            stockValue = query.IncludeStockValue ? summary.Value.Amount : null;
            // The part of that value that is in no warehouse yet, one line per destination and direction.
            if (query.IncludeStockValue && summary.OnTheWay.Count > 0)
            {
                var names = await warehouses.GetNamesAsync(
                    [.. summary.OnTheWay.Select(row => row.Key.DestinationWarehouseId).Distinct()],
                    cancellationToken);
                stockOnTheWay =
                [
                    .. summary.OnTheWay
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
            outOfStock = summary.OutOfStockProducts;
        }

        var day = query is { IncludeDay: true } and ({ IncludeSales: true } or { IncludeMoney: true })
            ? await ShopsDayAsync(
                query.Today,
                query.IncludeSales ? await SoldAsync(query.Today, cancellationToken) : null,
                query.IncludeMoney,
                cancellationToken)
            : null;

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
            stockOnTheWay,
            top,
            day));
    }

    public async Task<Result<ShopsDayView>> ShopsDayAsync(DateOnly today, CancellationToken cancellationToken)
    {
        var currency = await CurrencyAsync(cancellationToken);
        var lines = await SoldAsync(today, cancellationToken);
        return lines.Any(line => !string.Equals(line.Currency, currency.Code, StringComparison.Ordinal))
            ? Result.Failure<ShopsDayView>(MixedCurrency)
            : Result.Success(new ShopsDayView(today, currency.Code, await ShopsDayAsync(today, lines, withMoney: true, cancellationToken)));
    }

    private Task<IReadOnlyList<PostedLineInfo>> SoldAsync(DateOnly day, CancellationToken cancellationToken) =>
        sales.PostedLinesAsync(day, day, warehouseIds: null, cancellationToken);

    /// <summary>The five largest customers from <paramref name="from"/> to <paramref name="until"/>, added up as the sales report adds them.</summary>
    private async Task<TopCustomers> TopCustomersAsync(DateOnly from, DateOnly until, CancellationToken cancellationToken)
    {
        var customers = (await sales.PostedTotalsAsync(new PostedTotalsQuery(from, until, PostedTotalsBy.Customer), cancellationToken))
            .GroupBy(sum => sum.CustomerId!.Value)
            .Select(customer => (Id: customer.Key, Net: customer.Sum(sum => sum.Net)))
            .OrderByDescending(customer => customer.Net)
            .ThenBy(customer => customer.Id)
            .ToList();
        var largest = customers.Take(TopCustomerCount).ToList();
        var names = await parties.GetNamesAsync([.. largest.Select(customer => customer.Id)], cancellationToken);
        var total = customers.Sum(customer => customer.Net);
        return new TopCustomers(
            [.. largest.Select(customer => new TopCustomer(customer.Id, names.GetValueOrDefault(customer.Id, customer.Id.ToString()), customer.Net))],
            customers.Count - largest.Count,
            total - largest.Sum(customer => customer.Net),
            total);
    }

    /// <summary>
    /// What each shop sold and took on the day, by name, with what names no shop last. The sales carry VAT, so that they stand beside the
    /// money. A shop with neither is not listed. <paramref name="lines"/> is null for a caller who may not read the sales.
    /// </summary>
    private async Task<ShopsDay> ShopsDayAsync(
        DateOnly day,
        IReadOnlyList<PostedLineInfo>? lines,
        bool withMoney,
        CancellationToken cancellationToken)
    {
        var sold = lines?
            .GroupBy(line => line.WarehouseId ?? Guid.Empty)
            .ToDictionary(shop => shop.Key, shop => shop.Sum(line => line.Kind == SalesDocumentKinds.CreditNote ? -line.Gross : line.Gross));
        var taken = withMoney
            ? (await money.ReceivedByShopAsync(day, cancellationToken))
                .GroupBy(shop => shop.WarehouseId ?? Guid.Empty)
                .ToDictionary(shop => shop.Key, shop => shop.Sum(row => row.Amount))
            : null;

        Guid[] shops = [.. (sold ?? []).Keys.Union((taken ?? []).Keys)];
        var names = await warehouses.GetNamesAsync([.. shops.Where(shop => shop != Guid.Empty)], cancellationToken);
        return new ShopsDay(
            [
                .. shops
                    .Select(shop => new ShopDayRow(
                        shop == Guid.Empty ? null : shop,
                        shop == Guid.Empty ? null : names.GetValueOrDefault(shop, shop.ToString()),
                        sold?.GetValueOrDefault(shop),
                        taken?.GetValueOrDefault(shop)))
                    .OrderBy(row => row.WarehouseId is null)
                    .ThenBy(row => row.Name, StringComparer.Ordinal)
                    .ThenBy(row => row.WarehouseId),
            ],
            sold?.Values.Sum(),
            taken?.Values.Sum());
    }

    private async Task<SalesRow[]> ByCustomerAsync(IReadOnlyList<PostedTotalInfo> sums, CancellationToken cancellationToken)
    {
        var names = await parties.GetNamesAsync([.. sums.Select(sum => sum.CustomerId!.Value).Distinct()], cancellationToken);
        return Rows(sums, sum => sum.CustomerId!.Value.ToString("N"), sum => names.GetValueOrDefault(sum.CustomerId!.Value, sum.CustomerId.Value.ToString()));
    }

    internal static SalesRow[] ByProduct(IReadOnlyList<PostedTotalInfo> sums) =>
        Rows(sums, sum => sum.ProductId!.Value.ToString("N"), sum => sum.ProductName!);

    private static SalesRow[] ByPeriod(IReadOnlyList<PostedTotalInfo> sums)
    {
        static string Month(PostedTotalInfo sum) => sum.Month!.Value.ToString("yyyy-MM", System.Globalization.CultureInfo.InvariantCulture);
        return Rows(sums, Month, Month);
    }

    private static SalesRow[] Rows(IReadOnlyList<PostedTotalInfo> sums, Func<PostedTotalInfo, string> key, Func<PostedTotalInfo, string> label) =>
    [
        .. sums
            .GroupBy(key)
            .Select(group =>
            {
                var (quantity, unit) = Quantity(group);
                return new SalesRow(
                    group.Key, label(group.Last()), group.Sum(sum => sum.Net), group.Sum(sum => sum.Vat), group.Sum(sum => sum.Gross), quantity, unit);
            })
            .OrderBy(row => row.Key, StringComparer.Ordinal),
    ];

    // The unit stored on the line, not the product card's: a product's unit may have changed since the sale.
    // A line without a quantity (a price change) adds nothing, so its unit cannot make the row a mixed one; a row of such lines
    // only is zero, in their unit when they share it.
    internal static (decimal? Quantity, string? Unit) Quantity(IEnumerable<PostedTotalInfo> sums)
    {
        var all = sums.ToList();
        var counted = all.Where(sum => sum.Counted).ToList();
        if (counted.Count == 0)
        {
            return (0m, SharedUnit(all.Select(sum => sum.UnitCode)).Unit);
        }

        var (unit, shared) = SharedUnit(counted.Select(sum => sum.UnitCode));
        return (shared ? counted.Sum(sum => sum.Quantity) : null, unit);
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

    /// <summary>The posted sales of a period against the ledger's revenue; <paramref name="documents"/> is every posted document of it.</summary>
    internal static async Task<ReconciliationView> SalesReconciliationAsync(
        ILedgerBalanceQuery ledger,
        DateOnly from,
        DateOnly to,
        IReadOnlyList<PostedNetInfo> documents,
        Currency currency,
        bool filtered,
        CancellationToken cancellationToken)
    {
        var posted = new HashSet<Guid>(await ledger.PostedSourceIdsAsync(LedgerSourceTypes.SalesInvoice, from, to, cancellationToken));
        posted.UnionWith(await ledger.PostedSourceIdsAsync(LedgerSourceTypes.SalesCreditNote, from, to, cancellationToken));
        var failed = new HashSet<Guid>(await ledger.FailedSourceIdsAsync(LedgerSourceTypes.SalesInvoice, cancellationToken));
        failed.UnionWith(await ledger.FailedSourceIdsAsync(LedgerSourceTypes.SalesCreditNote, cancellationToken));

        // A zero-value document posts no line, so the ledger rightly has no entry for it: it is neither pending nor a difference.
        var pending = documents.Count(document =>
            document.HasValue && !posted.Contains(document.InvoiceId) && !failed.Contains(document.InvoiceId));

        var subLedger = documents.Where(document => posted.Contains(document.InvoiceId)).Sum(document => document.Net);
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
        StockBooks books,
        DateOnly asOf,
        CancellationToken cancellationToken)
    {
        // An opening's entry has a source type of its own; its movements are as much stock movements as a receipt's.
        var posted = await PostedIdsAsync(LedgerSourceTypes.InventoryMovement, null, asOf, cancellationToken);
        posted.UnionWith(await PostedIdsAsync(LedgerSourceTypes.InventoryOpening, null, asOf, cancellationToken));
        var failed = (await ledger.FailedSourceIdsAsync(LedgerSourceTypes.InventoryMovement, cancellationToken))
            .Concat(await ledger.FailedSourceIdsAsync(LedgerSourceTypes.InventoryOpening, cancellationToken))
            .ToHashSet();
        var pending = books.PostableMovements.Count(movement => !posted.Contains(movement.Id) && !failed.Contains(movement.Id));

        // A sale's cost is in its document's entry. Booked at any date counts: an entry dated after the report is not on its way.
        var booked = await PostedIdsAsync(LedgerSourceTypes.SalesInvoice, null, null, cancellationToken);
        booked.UnionWith(await PostedIdsAsync(LedgerSourceTypes.SalesCreditNote, null, null, cancellationToken));
        booked.UnionWith(await ledger.FailedSourceIdsAsync(LedgerSourceTypes.SalesInvoice, cancellationToken));
        booked.UnionWith(await ledger.FailedSourceIdsAsync(LedgerSourceTypes.SalesCreditNote, cancellationToken));
        pending += books.SalesDocuments.Count(document => !booked.Contains(document));

        // Counts have their own rule, because one from before counts were posted must not read as in flight forever. A refused one
        // is neither: the failures banner shows it.
        var unbooked = books.CountMovements
            .Where(movement => !posted.Contains(movement.Id) && !failed.Contains(movement.Id))
            .ToList();
        var since = clock.UtcNow - JournalDelay.Pending;
        pending += unbooked.Count(movement => movement.OccurredAt > since);
        var notPosted = books.NotPostedValue.Amount
            + unbooked.Where(movement => movement.OccurredAt <= since).Sum(movement => movement.TotalCost);

        // The report's own figure: every movement counts, because a sales-driven issue is booked by its invoice's entry and a transfer
        // nets to zero. What the ledger has not booked yet is the pending count; what it never books is NotPostedToLedger.
        var turnover = await ledger.TurnoverAsync("inventory", null, asOf, cancellationToken);
        var ledgerBalance = turnover.Debit - turnover.Credit;
        var subLedger = books.Value.Amount;
        return new ReconciliationView(
            subLedger == ledgerBalance,
            subLedger,
            ledgerBalance,
            subLedger - ledgerBalance,
            pending,
            await ledger.UnresolvedFailureCountAsync(cancellationToken),
            notPosted,
            books.Value.Currency.Code,
            null);
    }

    private async Task<HashSet<Guid>> PostedIdsAsync(
        string sourceType,
        DateOnly? from,
        DateOnly? until,
        CancellationToken cancellationToken) =>
        [.. await ledger.PostedSourceIdsAsync(sourceType, from, until, cancellationToken)];

    private static int PageSize(int limit) => Math.Clamp(limit, 1, ReportingLimits.ExportRows);

    /// <summary>
    /// Keyset paging over the whole result: <paramref name="rows"/> is every group, the page starts after <paramref name="cursor"/>, and
    /// the totals the caller carries are always over the whole set.
    /// </summary>
    private static Paged<T> Page<T>(IReadOnlyList<T> rows, int limit, string? cursor, Func<T, string> key)
    {
        var take = PageSize(limit);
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
