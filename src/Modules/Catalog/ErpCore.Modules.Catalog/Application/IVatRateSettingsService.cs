using ErpCore.Modules.Catalog.Contracts;
using ErpCore.SharedKernel;

namespace ErpCore.Modules.Catalog.Application;

/// <summary>The body of <c>PUT /api/catalog/vat-rates/{code}</c>. Both fields are required: a missing one is refused, never read as false.</summary>
internal sealed record VatRateSettingInput(bool? IsEnabled, bool? IsDefault);

/// <summary>
/// Sets a company's choice about one legal VAT rate of its country (ADR-0009): whether it is offered for new products and whether it is
/// the default. Returns the rate as the list shows it after the change.
/// </summary>
internal interface IVatRateSettingsService
{
    Task<Result<VatRateDto>> SetAsync(string code, VatRateSettingInput input, CancellationToken cancellationToken);
}
