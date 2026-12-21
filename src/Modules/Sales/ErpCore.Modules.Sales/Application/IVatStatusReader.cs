namespace ErpCore.Modules.Sales.Application;

/// <summary>The current company's VAT status on a document date, read from <c>sales.vat_statuses</c>.</summary>
internal interface IVatStatusReader
{
    /// <summary>True when the company is a VAT payer on <paramref name="date"/>; a company with no recorded status is one.</summary>
    Task<bool> IsPayerOnAsync(DateOnly date, CancellationToken cancellationToken);
}
