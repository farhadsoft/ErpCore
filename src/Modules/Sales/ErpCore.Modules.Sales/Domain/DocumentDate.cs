namespace ErpCore.Modules.Sales.Domain;

/// <summary>
/// The latest day a sales document is dated, the same last year the day totals answer for. A date past it is a typing error,
/// and on 31 December 9999 the due date cannot be counted at all.
/// </summary>
internal static class DocumentDate
{
    public static readonly DateOnly Latest = new(2100, 12, 31);
}
