namespace ErpCore.Modules.Sales.Contracts;

/// <summary>
/// Whether the current company is a VAT payer: a report of a company that is not one shows no VAT columns, and its default VAT rate
/// for a new product is "not subject".
/// </summary>
public interface IVatStatusQuery
{
    /// <summary>True when the company is a VAT payer on <paramref name="onDate"/>; a company with no recorded status is one.</summary>
    Task<bool> IsPayerOnAsync(DateOnly onDate, CancellationToken cancellationToken);

    /// <summary>
    /// The latest day up to <paramref name="onDate"/> on which the company was not a VAT payer: <paramref name="onDate"/> itself when it
    /// is not one then, null when it has been a payer on every day so far.
    /// </summary>
    Task<DateOnly?> LastNonPayerDayAsync(DateOnly onDate, CancellationToken cancellationToken);
}
