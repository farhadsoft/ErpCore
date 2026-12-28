using ErpCore.Infrastructure.Tenancy;
using ErpCore.Modules.Catalog.Application;
using ErpCore.Modules.Identity.Contracts;
using Microsoft.Extensions.DependencyInjection;

namespace ErpCore.Modules.Catalog.Infrastructure;

/// <summary>
/// A new Azerbaijani company that says it pays VAT starts with 18 % as its default rate (decision 181), so its first imported or
/// typed product needs no setting. Runs in a scope of its own, as <see cref="StandardPriceTypesRunner"/> does. If it fails, the
/// company chooses the default under Settings, VAT rates.
/// </summary>
internal sealed class DefaultVatRateAtSignUp(IServiceScopeFactory scopes) : ICompanyCreatedHandler
{
    public async Task HandleAsync(NewCompany company, CancellationToken cancellationToken)
    {
        if (company is not { IsVatPayer: true, CountryCode: "AZ" })
        {
            return;
        }

        await using var scope = scopes.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<TenantContext>().Current = company.Id;
        var set = await scope.ServiceProvider.GetRequiredService<IVatRateSettingsService>()
            .SetAsync("18", new VatRateSettingInput(IsEnabled: true, IsDefault: true), cancellationToken);
        if (set.IsFailure)
        {
            throw new InvalidOperationException($"The default VAT rate was refused: {set.Error!.Code}.");
        }
    }
}
