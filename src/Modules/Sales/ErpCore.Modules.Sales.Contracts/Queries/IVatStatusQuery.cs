namespace ErpCore.Modules.Sales.Contracts;

/// <summary>Whether the current company is a VAT payer: a report of a company that is not one shows no VAT columns.</summary>
public interface IVatStatusQuery
{
    /// <summary>True when the company is a VAT payer on <paramref name="onDate"/>; a company with no recorded status is one.</summary>
    Task<bool> IsPayerOnAsync(DateOnly onDate, CancellationToken cancellationToken);
}
