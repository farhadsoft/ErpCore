using System.Globalization;
using System.Text.Json.Serialization;
using ErpCore.Modules.Inventory.Contracts;
using ErpCore.Modules.Reporting.Application;
using ErpCore.SharedKernel;

namespace ErpCore.Modules.Reporting.Endpoints;

/// <summary>
/// The reporting wire. An amount is a decimal string, a date is <c>yyyy-MM-dd</c>, and a page is the rows plus the cursor of the next one;
/// the totals and the reconciliation always cover the whole filtered set, never one page.
/// </summary>
internal static class ReportingWire
{
    public const string DateFormat = "yyyy-MM-dd";

    public static string Date(DateOnly value) => value.ToString(DateFormat, CultureInfo.InvariantCulture);

    /// <summary>The report's period: from the first of the current month to today unless the caller says otherwise.</summary>
    public static Result<(DateOnly From, DateOnly To)> Range(string? from, string? to, DateOnly today)
    {
        if (Parse(from) is { IsFailure: true } invalidFrom)
        {
            return Result.Failure<(DateOnly, DateOnly)>(invalidFrom.Error!);
        }

        if (Parse(to) is { IsFailure: true } invalidTo)
        {
            return Result.Failure<(DateOnly, DateOnly)>(invalidTo.Error!);
        }

        var start = from is null ? new DateOnly(today.Year, today.Month, 1) : DateOnly.ParseExact(from, DateFormat, CultureInfo.InvariantCulture);
        var end = to is null ? today : DateOnly.ParseExact(to, DateFormat, CultureInfo.InvariantCulture);
        return start > end
            ? Result.Failure<(DateOnly, DateOnly)>(new Error("reporting.request_invalid", "The period starts after it ends."))
            : Result.Success((start, end));
    }

    public static Result<DateOnly> AsOf(string? asOf, DateOnly today) =>
        asOf is null
            ? Result.Success(today)
            : Parse(asOf) is { IsFailure: true } invalid
                ? Result.Failure<DateOnly>(invalid.Error!)
                : Result.Success(DateOnly.ParseExact(asOf, DateFormat, CultureInfo.InvariantCulture));

    public static Result<SalesGrouping> Grouping(string? text) => text switch
    {
        null or "period" => Result.Success(SalesGrouping.Period),
        "customer" => Result.Success(SalesGrouping.Customer),
        "product" => Result.Success(SalesGrouping.Product),
        _ => Result.Failure<SalesGrouping>(new Error("reporting.request_invalid", "A grouping is period, customer or product.")),
    };

    /// <summary>The stock report's breakdown: absent is one row per product, as before.</summary>
    public static Result<StockGrouping?> StockGrouping(string? text) => text switch
    {
        null or "" => Result.Success<StockGrouping?>(null),
        "warehouse" => Result.Success<StockGrouping?>(Application.StockGrouping.Warehouse),
        "product" => Result.Success<StockGrouping?>(Application.StockGrouping.Product),
        _ => Result.Failure<StockGrouping?>(new Error("reporting.request_invalid", "A stock grouping is warehouse or product.")),
    };

    /// <summary>The interactive page size: what the caller asked for, but never more than a page a reader waits for (exports use ExportRows).</summary>
    public static int Limit(int? requested) => Math.Clamp(requested ?? ReportingLimits.PageSize, 1, ReportingLimits.PageSize);

    /// <summary>The same, or the whole report: a screen that shows every row takes one turn for it, not one a page.</summary>
    public static int Limit(int? requested, bool? all) => all == true ? ReportingLimits.ExportRows : Limit(requested);

    public static object MonthEnd(MonthEndView view) => new
    {
        month = view.Month.ToString(),
        from = Date(view.Month.First),
        to = Date(view.Month.Last),
        currency = view.Currency,
        checks = view.Checks.Select(check => new
        {
            number = check.Number,
            key = check.Key,
            documents = check.Sides is { } sides ? DecimalText.Amount(sides.Documents) : null,
            journal = check.Sides is { } booked ? DecimalText.Amount(booked.Journal) : null,
            difference = check.Sides is { } compared ? DecimalText.Amount(compared.Difference) : null,
            matches = check.Sides?.Matches,
        }),
    };

    public static object Sales(SalesReportView view) => new
    {
        from = Date(view.From),
        to = Date(view.To),
        groupBy = view.Grouping,
        currency = view.Currency,
        rows = view.Rows.Select(row => new
        {
            key = row.Key,
            label = row.Label,
            net = DecimalText.Amount(row.Net),
            vat = DecimalText.Amount(row.Vat),
            gross = DecimalText.Amount(row.Gross),
            quantity = Quantity(row.Quantity),
            unit = row.Unit,
        }),
        nextCursor = view.NextCursor,
        totals = new
        {
            net = DecimalText.Amount(view.Totals.Net),
            vat = DecimalText.Amount(view.Totals.Vat),
            gross = DecimalText.Amount(view.Totals.Gross),
            quantity = Quantity(view.Totals.Quantity),
            unit = view.Totals.Unit,
        },
        reconciliation = Reconciliation(view.Reconciliation),
    };

    public static object Stock(StockReportView view) => view.Grouping is null
        ? new
        {
            asOf = Date(view.AsOf),
            currency = view.Currency,
            rows = view.Rows.Select(StockRow),
            totalQuantity = Quantity(view.TotalQuantity),
            totalUnit = view.TotalUnit,
            totalValue = Cost(view.TotalValue),
            totalReserved = Quantity(view.TotalReserved),
            totalFree = Quantity(view.TotalFree),
            nextCursor = view.NextCursor,
            reconciliation = view.Reconciliation is null ? null : Reconciliation(view.Reconciliation, view.PartsCheck),
        }
        : new
        {
            asOf = Date(view.AsOf),
            currency = view.Currency,
            groupBy = view.Grouping == Application.StockGrouping.Warehouse ? "warehouse" : "product",
            rows = view.Rows.Select(StockRow),
            onTheWayGroups = (view.OnTheWayGroups ?? []).Select(OnTheWay),
            onTheWayTotal = view.OnTheWayTotal is null ? null : OnTheWay(view.OnTheWayTotal),
            onTheWayInTotal = view.OnTheWayInTotal,
            groups = (view.Groups ?? []).Select(group => new
            {
                id = group.Id,
                name = group.Name,
                quantity = Quantity(group.Quantity),
                unit = group.Unit,
                value = Cost(group.Value),
                reserved = Quantity(group.Reserved),
                free = Quantity(group.Free),
            }),
            totalQuantity = Quantity(view.TotalQuantity),
            totalUnit = view.TotalUnit,
            totalValue = Cost(view.TotalValue),
            totalReserved = Quantity(view.TotalReserved),
            totalFree = Quantity(view.TotalFree),
            nextCursor = view.NextCursor,
            reconciliation = view.Reconciliation is null ? null : Reconciliation(view.Reconciliation, view.PartsCheck),
        } as object;

    public static object StockReconciliation(StockReconciliationView view) => new
    {
        asOf = Date(view.AsOf),
        reconciliation = view.Reconciliation is null ? null : Reconciliation(view.Reconciliation, view.PartsCheck),
    };

    private static object OnTheWay(Application.StockOnTheWayTotal total) => new
    {
        warehouseId = total.WarehouseId,
        warehouseName = total.WarehouseName,
        onTheWay = total.OnTheWay,
        quantity = Quantity(total.Quantity),
        unit = total.Unit,
        value = Cost(total.Value),
    };

    /// <summary>A stock value, or null for a caller who may not read costs.</summary>
    private static string? Cost(decimal? value) => value is { } cost ? DecimalText.Amount(cost) : null;

    /// <summary>An amount, or null for a caller who may not read it.</summary>
    private static string? Optional(decimal? value) => value is { } amount ? DecimalText.Amount(amount) : null;

    /// <summary>A quantity, or null when the report has none: reserved on a past date, or a sum of different units.</summary>
    private static string? Quantity(decimal? value) => value is { } quantity ? DecimalText.Format(quantity) : null;

    private static StockReportRowResponse StockRow(StockRow row) => new(
        row.WarehouseId,
        row.WarehouseName,
        row.ProductId,
        row.ProductName,
        DecimalText.Format(row.Quantity),
        row.Unit,
        Cost(row.Value),
        Quantity(row.Reserved),
        Quantity(row.Free),
        row.OnTheWay,
        row.Parts is null
            ? null
            : [.. row.Parts.Select(part => new StockReportPartResponse(
                part.CharacteristicId,
                part.Characteristic,
                part.StateId,
                part.State,
                part.CanBeSold,
                DecimalText.Format(part.Quantity)))],
        Quantity(row.SellableQuantity));

    public static object Receivables(ReceivablesReportView view) => new
    {
        asOf = Date(view.AsOf),
        currency = view.Currency,
        rows = view.Rows.Select(row => new
        {
            customerId = row.CustomerId,
            customerName = row.CustomerName,
            current = DecimalText.Amount(row.Current),
            days1To30 = DecimalText.Amount(row.Days1To30),
            days31To60 = DecimalText.Amount(row.Days31To60),
            days61To90 = DecimalText.Amount(row.Days61To90),
            over90 = DecimalText.Amount(row.Over90),
            creditBalance = DecimalText.Amount(row.CreditBalance),
            total = DecimalText.Amount(row.Total),
        }),
        nextCursor = view.NextCursor,
        totals = new
        {
            current = DecimalText.Amount(view.Totals.Current),
            days1To30 = DecimalText.Amount(view.Totals.Days1To30),
            days31To60 = DecimalText.Amount(view.Totals.Days31To60),
            days61To90 = DecimalText.Amount(view.Totals.Days61To90),
            over90 = DecimalText.Amount(view.Totals.Over90),
            creditBalance = DecimalText.Amount(view.Totals.CreditBalance),
            total = DecimalText.Amount(view.Totals.Total),
        },
        reconciliation = Reconciliation(view.Reconciliation),
        oldAdvances = new
        {
            total = DecimalText.Amount(view.OldAdvances.Sum(row => row.Amount)),
            rows = view.OldAdvances.Select(row => new
            {
                customerId = row.CustomerId,
                customerName = row.CustomerName,
                amount = DecimalText.Amount(row.Amount),
            }),
        },
    };

    public static object Dashboard(DashboardView view) => new
    {
        today = Date(view.Today),
        currency = view.Currency,
        sales = view.SalesThisMonth is null && view.SalesLastMonth is null
            ? null
            : new
            {
                thisMonth = view.SalesThisMonth is { } current ? DecimalText.Amount(current) : null,
                lastMonth = view.SalesLastMonth is { } previous ? DecimalText.Amount(previous) : null,
                trend = view.SalesTrend?.Select(point => new { month = point.Month, amount = DecimalText.Amount(point.Amount) }),
                top = view.Top is not { } top
                    ? null
                    : new
                    {
                        rows = top.Rows.Select(row => new { customerId = row.Id, name = row.Name, net = DecimalText.Amount(row.Net) }),
                        others = top.Others,
                        othersNet = DecimalText.Amount(top.OthersNet),
                        total = DecimalText.Amount(top.Total),
                    },
            },
        receivables = view.OpenReceivables is null && view.OverdueReceivables is null
            ? null
            : new
            {
                open = view.OpenReceivables is { } open ? DecimalText.Amount(open) : null,
                overdue = view.OverdueReceivables is { } overdue ? DecimalText.Amount(overdue) : null,
            },
        stock = view.StockValue is null && view.OutOfStockProducts is null
            ? null
            : new
            {
                value = Cost(view.StockValue),
                outOfStockProducts = view.OutOfStockProducts,
                onTheWay = (view.StockOnTheWay ?? []).Select(OnTheWay),
            },
        day = view.Day is { } day ? Day(day) : null,
    };

    public static object ShopsDay(ShopsDayView view) => new
    {
        today = Date(view.Today),
        currency = view.Currency,
        day = Day(view.Day),
    };

    private static object Day(ShopsDay day) => new
    {
        sales = Optional(day.Sales),
        money = Optional(day.Money),
        shops = day.Rows.Select(row => new
        {
            warehouseId = row.WarehouseId,
            name = row.Name,
            sales = Optional(row.Sales),
            money = Optional(row.Money),
        }),
    };

    public static object ProductSales(ProductSalesView view) => new
    {
        from = Date(view.From),
        to = Date(view.To),
        currency = view.Currency,
        showVat = view.ShowVat,
        rows = view.Rows.Select(row => new
        {
            productId = row.ProductId,
            name = row.Name,
            code = row.Code,
            unit = row.Unit,
            quantity = Quantity(row.Quantity),
            net = view.ShowVat ? DecimalText.Amount(row.Net) : null,
            vat = view.ShowVat ? DecimalText.Amount(row.Vat) : null,
            gross = DecimalText.Amount(row.Gross),
        }),
        rowCount = view.RowCount,
        nextCursor = view.NextCursor,
        totals = new
        {
            unit = view.Totals.Unit,
            quantity = Quantity(view.Totals.Quantity),
            net = view.ShowVat ? DecimalText.Amount(view.Totals.Net) : null,
            vat = view.ShowVat ? DecimalText.Amount(view.Totals.Vat) : null,
            gross = DecimalText.Amount(view.Totals.Gross),
        },
        reconciliation = view.LedgerCheck is null ? null : Reconciliation(view.LedgerCheck),
    };

    public static object ProductIncome(ProductIncomeView view) => new
    {
        from = Date(view.From),
        to = Date(view.To),
        currency = view.Currency,
        showVat = view.ShowVat,
        priceListId = view.PriceListId,
        priceListName = view.PriceListName,
        rows = view.Rows.Select(row => new
        {
            productId = row.Product.ProductId,
            name = row.Product.Name,
            code = row.Product.Code,
            unit = row.Product.Unit,
            quantity = Quantity(row.Product.Quantity),
            sales = DecimalText.Amount(row.Product.Net),
            cost = Cost(row.Cost),
            income = Cost(row.Income),
            noPrice = row.NoPrice,
        }),
        rowCount = view.RowCount,
        nextCursor = view.NextCursor,
        totals = new
        {
            unit = view.Totals.Unit,
            quantity = Quantity(view.Totals.Quantity),
            sales = DecimalText.Amount(view.Totals.Net),
            cost = DecimalText.Amount(view.Totals.Cost),
            income = DecimalText.Amount(view.Totals.Income),
            noPriceProducts = view.Totals.NoPriceProducts,
            leftOutSales = DecimalText.Amount(view.Totals.LeftOutNet),
        },
        reconciliation = view.LedgerCheck is null ? null : Reconciliation(view.LedgerCheck),
    };

    private static ReconciliationResponse Reconciliation(ReconciliationView view, StockPartsCheck? parts = null) => new(
        view.Matches,
        DecimalText.Amount(view.SubLedger),
        DecimalText.Amount(view.Ledger),
        DecimalText.Amount(view.Difference),
        view.PendingPostings,
        view.UnresolvedFailures,
        DecimalText.Amount(view.NotPostedToLedger),
        view.Currency,
        view.Note,
        parts is null ? null : new PartsCheckResponse(parts.Matches, parts.Mismatched));

    private static Result Parse(string? value) =>
        value is null || DateOnly.TryParseExact(value, DateFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out _)
            ? Result.Success()
            : Result.Failure(new Error("reporting.request_invalid", $"A date is {DateFormat}."));
}

/// <summary>
/// A report's comparison with the ledger. <c>partsCheck</c> is the stock report's alone, and only of a company that uses goods states:
/// whether the parts by state add up to the balances.
/// </summary>
internal sealed record ReconciliationResponse(
    bool Matches,
    string SubLedger,
    string Ledger,
    string Difference,
    int PendingPostings,
    int UnresolvedFailures,
    string NotPostedToLedger,
    string Currency,
    string? Note,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] PartsCheckResponse? PartsCheck);

internal sealed record PartsCheckResponse(bool Matches, int Mismatched);

/// <summary>
/// A row of the stock report. <c>warehouseId</c> is set with a grouping, and on goods on the way, where it is the warehouse they are
/// going to. <c>parts</c> and <c>sellableQuantity</c> are left out of a row without a split by series or state.
/// </summary>
internal sealed record StockReportRowResponse(
    Guid? WarehouseId,
    string? WarehouseName,
    Guid ProductId,
    string ProductName,
    string Quantity,
    string? Unit,
    string? Value,
    string? Reserved,
    string? Free,
    string? OnTheWay,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<StockReportPartResponse>? Parts,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? SellableQuantity);

internal sealed record StockReportPartResponse(
    Guid? CharacteristicId,
    string? Characteristic,
    Guid? StateId,
    string State,
    bool CanBeSold,
    string Quantity);
