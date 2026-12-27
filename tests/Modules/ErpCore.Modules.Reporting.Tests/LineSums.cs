using ErpCore.Modules.Sales.Contracts;

namespace ErpCore.Modules.Reporting.Tests;

/// <summary>
/// The sums the sales contract would give for these lines, one row for each line: the reports must add the rows up themselves. That
/// the database adds the same is proven in <c>SalesTotalsReadTests</c> of the integration tests.
/// </summary>
internal static class LineSums
{
    public static IReadOnlyList<PostedTotalInfo> Totals(IReadOnlyList<PostedLineInfo> lines, PostedTotalsQuery query) =>
    [
        .. lines
            .Where(line => query.CustomerId is not { } customer || line.CustomerId == customer)
            .Where(line => query.ProductId is not { } product || line.ProductId == product)
            .Select(line => new PostedTotalInfo(
                query.By == PostedTotalsBy.Month ? new DateOnly(line.IssueDate.Year, line.IssueDate.Month, 1) : null,
                query.By == PostedTotalsBy.Customer ? line.CustomerId : null,
                query.By == PostedTotalsBy.Product ? line.ProductId : null,
                query.By == PostedTotalsBy.Product ? line.ProductName : null,
                line.Currency,
                line.UnitCode,
                line.Quantity != 0m,
                Signed(line, line.Quantity),
                Signed(line, line.Net),
                Signed(line, line.Vat),
                Signed(line, line.Gross),
                line.Vat != 0m)),
    ];

    public static IReadOnlyList<PostedNetInfo> Nets(IReadOnlyList<PostedLineInfo> lines) =>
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
}
