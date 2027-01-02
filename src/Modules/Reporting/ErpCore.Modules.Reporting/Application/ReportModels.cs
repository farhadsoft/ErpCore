using ErpCore.Modules.Inventory.Contracts;

namespace ErpCore.Modules.Reporting.Application;

/// <summary>What a report may group by: the month of the document, the customer, or the product.</summary>
internal enum SalesGrouping
{
    Period,
    Customer,
    Product,
}

/// <summary>The caps of phase 5: a page an interactive reader waits for, and the most rows an export may hold.</summary>
internal static class ReportingLimits
{
    public const int PageSize = 500;

    /// <summary>A page of a report by product: 100 lines, then "show 100 more".</summary>
    public const int ProductPageSize = 100;

    public const int ExportRows = ErpCore.Infrastructure.Export.ExportLimits.Rows;
}

internal sealed record SalesReportQuery(
    DateOnly From,
    DateOnly To,
    SalesGrouping Grouping,
    Guid? CustomerId,
    Guid? ProductId,
    int Limit,
    string? Cursor);

/// <summary>
/// The stock report's question. Without <see cref="Grouping"/> it is one row per product, as before grouping; with it, one row per
/// warehouse and product plus the subtotals of the chosen group. The filters narrow the rows and the totals, never the reconciliation.
/// <see cref="WithCost"/> says the caller may read costs; without it the report carries no money figure at all, only quantities.
/// <see cref="WithParts"/> asks for the split by series and state, and is set only for a caller who may read stock.
/// <see cref="WithReconciliation"/> is off for a reader that asks for the comparison with the ledger apart, or not at all: it reads
/// the whole history, and the rows need not wait for it.
/// </summary>
internal sealed record StockReportQuery(
    DateOnly AsOf,
    int Limit,
    string? Cursor,
    StockGrouping? Grouping = null,
    Guid? WarehouseId = null,
    string? ProductContains = null,
    bool WithReserved = false,
    bool WithCost = false,
    bool WithParts = false,
    bool WithReconciliation = true)
{
    public bool Filtered => WarehouseId is not null || !string.IsNullOrWhiteSpace(ProductContains);
}

/// <summary>Which level of the warehouse breakdown comes first: warehouse then product, or product then warehouse.</summary>
internal enum StockGrouping
{
    Warehouse,
    Product,
}

internal sealed record ReceivablesReportQuery(DateOnly AsOf, Guid? CustomerId, int Limit, string? Cursor);

/// <summary>
/// Which tiles of the dashboard the caller may see; the endpoint asks the permissions, the report does not. Callers with an equal
/// query share one answer (<c>SharedDashboard</c>), so everything that changes a figure is in here. <see cref="IncludeDay"/> says that
/// <see cref="Today"/> is the company's own today and not the end of a past month: only then is there a day to show by shop.
/// </summary>
internal sealed record DashboardQuery(
    DateOnly Today,
    bool IncludeSales,
    bool IncludeReceivables,
    bool IncludeStock,
    bool IncludeStockValue,
    bool IncludeMoney = false,
    bool IncludeDay = false);

internal sealed record SalesReportView(
    DateOnly From,
    DateOnly To,
    string Grouping,
    string Currency,
    IReadOnlyList<SalesRow> Rows,
    string? NextCursor,
    SalesTotals Totals,
    ReconciliationView Reconciliation);

/// <remarks>
/// <see cref="Quantity"/> is null when the row adds products of different units, which is no quantity; <see cref="Unit"/> is the
/// unit code every product in it shares.
/// </remarks>
internal sealed record SalesRow(string Key, string Label, decimal Net, decimal Vat, decimal Gross, decimal? Quantity, string? Unit = null);

internal sealed record SalesTotals(decimal Net, decimal Vat, decimal Gross, decimal? Quantity, string? Unit = null);

/// <summary>The comparison of the stock with the ledger at a date; null for a caller who may not read costs.</summary>
internal sealed record StockReconciliationView(DateOnly AsOf, ReconciliationView? Reconciliation, StockPartsCheck? PartsCheck);

/// <remarks>The money figures and the reconciliation are null for a caller who may not read costs, never zero.</remarks>
internal sealed record StockReportView(
    DateOnly AsOf,
    string Currency,
    IReadOnlyList<StockRow> Rows,
    decimal? TotalQuantity,
    decimal? TotalValue,
    string? NextCursor,
    ReconciliationView? Reconciliation,
    StockGrouping? Grouping = null,
    IReadOnlyList<StockGroupTotal>? Groups = null,
    decimal? TotalReserved = null,
    string? TotalUnit = null,
    StockPartsCheck? PartsCheck = null,
    IReadOnlyList<StockOnTheWayTotal>? OnTheWayGroups = null,
    StockOnTheWayTotal? OnTheWayTotal = null,
    bool OnTheWayInTotal = true)
{
    /// <summary>The label of reservations whose order names no warehouse; the web shows its own translation.</summary>
    public const string NoWarehouse = "No warehouse";

    /// <summary>Balance minus reserved over every row, not one page; null when the report has no reservations (a past date).</summary>
    public decimal? TotalFree => TotalReserved is { } reserved ? TotalQuantity - reserved : null;

    /// <summary>The same report without its money figures: the one place that says which figures are a cost.</summary>
    public StockReportView WithoutCost() => this with
    {
        Rows = [.. Rows.Select(row => row with { Value = null })],
        Groups = Groups is null ? null : [.. Groups.Select(group => group with { Value = null })],
        OnTheWayGroups = OnTheWayGroups is null ? null : [.. OnTheWayGroups.Select(group => group with { Value = null })],
        OnTheWayTotal = OnTheWayTotal is null ? null : OnTheWayTotal with { Value = null },
        TotalValue = null,
        Reconciliation = null,
        PartsCheck = null,
    };
}

/// <summary>
/// One product's holding; with a grouping, one warehouse's holding of one product. <see cref="Reserved"/> is null on a past date
/// <see cref="Free"/> is the balance minus it, and may be negative. A row with <see cref="OnTheWay"/> (<c>to</c> or <c>back</c>) is
/// goods in no warehouse, going to <see cref="WarehouseId"/>: it comes after every other row and is in no warehouse's or group's figures.
/// </summary>
internal sealed record StockRow(
    Guid ProductId,
    string ProductName,
    decimal Quantity,
    decimal? Value,
    Guid? WarehouseId = null,
    string? WarehouseName = null,
    decimal? Reserved = null,
    string? Unit = null,
    string? OnTheWay = null,
    IReadOnlyList<StockPart>? Parts = null,
    decimal? SellableQuantity = null)
{
    public decimal? Free => Reserved is { } reserved ? Quantity - reserved : null;
}

/// <summary>
/// The subtotal of the goods on the way to one warehouse in one direction (<c>to</c> or <c>back</c>), or of all of them when the
/// warehouse and the direction are null. Summed on the server over every row, not one page.
/// </summary>
internal sealed record StockOnTheWayTotal(
    Guid? WarehouseId,
    string? WarehouseName,
    string? OnTheWay,
    decimal? Quantity,
    decimal? Value,
    string? Unit = null);

/// <summary>The subtotal of one group of the breakdown (a warehouse, or a product), summed on the server over every row, not one page.</summary>
/// <remarks>A null <see cref="Id"/> is the "No warehouse" group of reservations whose order names none.</remarks>
internal sealed record StockGroupTotal(Guid? Id, string Name, decimal? Quantity, decimal? Value, decimal? Reserved = null, string? Unit = null)
{
    public decimal? Free => Reserved is { } reserved ? Quantity - reserved : null;
}

internal sealed record ReceivablesReportView(
    DateOnly AsOf,
    string Currency,
    IReadOnlyList<ReceivablesRow> Rows,
    string? NextCursor,
    ReceivablesTotals Totals,
    ReconciliationView Reconciliation,
    IReadOnlyList<OldAdvancesRow> OldAdvances);

/// <summary>
/// What one customer's advances from the old program still hold at the date. The company owes it to the customer; it stands beside the debts
/// and is taken off none of them.
/// </summary>
internal sealed record OldAdvancesRow(Guid CustomerId, string CustomerName, decimal Amount);

/// <summary>One customer's balance split by how late it is; <see cref="CreditBalance"/> is the negative part, shown separately.</summary>
internal sealed record ReceivablesRow(
    Guid CustomerId,
    string CustomerName,
    decimal Current,
    decimal Days1To30,
    decimal Days31To60,
    decimal Days61To90,
    decimal Over90,
    decimal CreditBalance,
    decimal Total);

internal sealed record ReceivablesTotals(
    decimal Current,
    decimal Days1To30,
    decimal Days31To60,
    decimal Days61To90,
    decimal Over90,
    decimal CreditBalance,
    decimal Total);

/// <summary>
/// How the report's own figures compare with the ledger. <see cref="SubLedger"/> is the report's figure for the ledger's side of the
/// comparison: sales count only documents the ledger has posted, receivables count only posted invoices, credit notes and payments, and
/// stock counts its whole value (a sales-driven issue is booked by its invoice's entry and a transfer nets to zero). A posting still in
/// flight is <see cref="PendingPostings"/> rather than a difference, and the report's totals are over everything either way.
/// <see cref="NotPostedToLedger"/> is the value the ledger never posts itself (transfers, and counts recorded before counts were posted).
/// </summary>
internal sealed record ReconciliationView(
    bool Matches,
    decimal SubLedger,
    decimal Ledger,
    decimal Difference,
    int PendingPostings,
    int UnresolvedFailures,
    decimal NotPostedToLedger,
    string Currency,
    string? Note);

/// <summary>The reconciliation notes the backend returns; codes, never prose, so the web layer owns the wording.</summary>
internal static class ReconciliationNotes
{
    /// <summary>A filtered sales report still reconciles the whole period, because the ledger's lines carry no customer or product.</summary>
    public const string UnfilteredOnly = "reconciliation.unfiltered_only";
}

internal sealed record DashboardView(
    DateOnly Today,
    string Currency,
    decimal? SalesThisMonth,
    decimal? SalesLastMonth,
    IReadOnlyList<TrendPoint>? SalesTrend,
    decimal? OpenReceivables,
    decimal? OverdueReceivables,
    decimal? StockValue,
    int? OutOfStockProducts,
    IReadOnlyList<StockOnTheWayTotal>? StockOnTheWay = null,
    TopCustomers? Top = null,
    ShopsDay? Day = null);

/// <summary>The largest customers of the month by sales without VAT, and what the others bought together.</summary>
internal sealed record TopCustomers(IReadOnlyList<TopCustomer> Rows, int Others, decimal OthersNet, decimal Total);

internal sealed record TopCustomer(Guid Id, string Name, decimal Net);

/// <summary>Today by shop. The sales, with VAT, or the money is null for a reader without the right to it.</summary>
internal sealed record ShopsDay(IReadOnlyList<ShopDayRow> Rows, decimal? Sales, decimal? Money);

/// <summary>Today by shop without the rest of the dashboard, for a caller who may read both the sales and the money.</summary>
internal sealed record ShopsDayView(DateOnly Today, string Currency, ShopsDay Day);

/// <summary>One shop's day; a null shop is what was recorded without one.</summary>
internal sealed record ShopDayRow(Guid? WarehouseId, string? Name, decimal? Sales, decimal? Money);

internal sealed record TrendPoint(string Month, decimal Amount);
