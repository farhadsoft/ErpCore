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
/// </summary>
internal sealed record StockReportQuery(
    DateOnly AsOf,
    int Limit,
    string? Cursor,
    StockGrouping? Grouping = null,
    Guid? WarehouseId = null,
    string? ProductContains = null,
    bool WithReserved = false)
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

/// <summary>Which tiles of the dashboard the caller may see; the endpoint asks the permissions, the report does not.</summary>
internal sealed record DashboardQuery(DateOnly Today, bool IncludeSales, bool IncludeReceivables, bool IncludeStock);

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

internal sealed record StockReportView(
    DateOnly AsOf,
    string Currency,
    IReadOnlyList<StockRow> Rows,
    decimal? TotalQuantity,
    decimal TotalValue,
    string? NextCursor,
    ReconciliationView Reconciliation,
    StockGrouping? Grouping = null,
    IReadOnlyList<StockGroupTotal>? Groups = null,
    decimal? TotalReserved = null,
    string? TotalUnit = null)
{
    /// <summary>The label of reservations whose order names no warehouse; the web shows its own translation.</summary>
    public const string NoWarehouse = "No warehouse";

    /// <summary>Balance minus reserved over every row, not one page; null when the report has no reservations (a past date).</summary>
    public decimal? TotalFree => TotalReserved is { } reserved ? TotalQuantity - reserved : null;
}

/// <summary>
/// One product's holding; with a grouping, one warehouse's holding of one product. <see cref="Reserved"/> is null on a past date
/// <see cref="Free"/> is the balance minus it, and may be negative.
/// </summary>
internal sealed record StockRow(
    Guid ProductId,
    string ProductName,
    decimal Quantity,
    decimal Value,
    Guid? WarehouseId = null,
    string? WarehouseName = null,
    decimal? Reserved = null,
    string? Unit = null)
{
    public decimal? Free => Reserved is { } reserved ? Quantity - reserved : null;
}

/// <summary>The subtotal of one group of the breakdown (a warehouse, or a product), summed on the server over every row, not one page.</summary>
/// <remarks>A null <see cref="Id"/> is the "No warehouse" group of reservations whose order names none.</remarks>
internal sealed record StockGroupTotal(Guid? Id, string Name, decimal? Quantity, decimal Value, decimal? Reserved = null, string? Unit = null)
{
    public decimal? Free => Reserved is { } reserved ? Quantity - reserved : null;
}

internal sealed record ReceivablesReportView(
    DateOnly AsOf,
    string Currency,
    IReadOnlyList<ReceivablesRow> Rows,
    string? NextCursor,
    ReceivablesTotals Totals,
    ReconciliationView Reconciliation);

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
/// <see cref="NotPostedToLedger"/> is the value the ledger never posts itself (transfers, count adjustments).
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
    int? OutOfStockProducts);

internal sealed record TrendPoint(string Month, decimal Amount);
