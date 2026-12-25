namespace ErpCore.Modules.Reporting.Application;

/// <summary>
/// The question of a report by product. The period is the documents' own issue dates, so a credit note counts in its own period.
/// <see cref="Search"/> is a part of a name or code, or a whole barcode. The rows are one page; every total is over the whole result.
/// </summary>
internal sealed record ProductReportQuery(
    DateOnly From,
    DateOnly To,
    Guid? WarehouseId,
    string? Search,
    int Limit,
    ProductPosition? After,
    bool WithLedgerCheck = true);

/// <summary>
/// The labels and sums both reports share. <see cref="Quantity"/> and <see cref="Unit"/> are null when the product was sold in
/// different units, which add up to no quantity.
/// </summary>
internal sealed record ProductFigures(
    Guid ProductId,
    string Name,
    string Code,
    string? Unit,
    decimal? Quantity,
    decimal Net,
    decimal Vat,
    decimal Gross)
{
    public ProductPosition Position => new(Name, ProductId);
}

/// <remarks>
/// <see cref="ShowVat"/> is false for a company that is no VAT payer and charged none in the report: its screen and files have no VAT
/// columns. <see cref="LedgerCheck"/> is null on a later page, with a shop chosen and with a search: the journal knows neither.
/// </remarks>
internal sealed record ProductSalesView(
    DateOnly From,
    DateOnly To,
    string Currency,
    bool ShowVat,
    IReadOnlyList<ProductFigures> Rows,
    int RowCount,
    string? NextCursor,
    SalesTotals Totals,
    ReconciliationView? LedgerCheck);

/// <summary>
/// One product's income. <see cref="Cost"/> is null for a service, whose income is its sales, and for a row with
/// <see cref="NoPrice"/>, which has no income either.
/// </summary>
internal sealed record ProductIncomeRow(ProductFigures Product, decimal? Cost, decimal? Income, bool NoPrice);

/// <remarks>
/// <see cref="Net"/> has every row; <see cref="Cost"/> and <see cref="Income"/> leave out the <see cref="NoPriceProducts"/>, whose
/// sales are <see cref="LeftOutNet"/>. So <c>Net = Cost + Income + LeftOutNet</c>.
/// </remarks>
internal sealed record ProductIncomeTotals(
    decimal? Quantity,
    string? Unit,
    decimal Net,
    decimal Cost,
    decimal Income,
    int NoPriceProducts,
    decimal LeftOutNet);

/// <remarks><see cref="PriceListId"/> is null when the sales are compared with their booked cost.</remarks>
internal sealed record ProductIncomeView(
    DateOnly From,
    DateOnly To,
    string Currency,
    bool ShowVat,
    Guid? PriceListId,
    string? PriceListName,
    IReadOnlyList<ProductIncomeRow> Rows,
    int RowCount,
    string? NextCursor,
    ProductIncomeTotals Totals,
    ReconciliationView? LedgerCheck);
