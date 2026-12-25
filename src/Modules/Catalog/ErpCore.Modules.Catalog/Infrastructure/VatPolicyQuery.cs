using ErpCore.Modules.Catalog.Contracts;
using ErpCore.Modules.Catalog.Domain;
using ErpCore.Modules.Identity.Contracts;
using ErpCore.Modules.Sales.Contracts;
using Microsoft.EntityFrameworkCore;

namespace ErpCore.Modules.Catalog.Infrastructure;

/// <summary>
/// The VAT policy of the current company on a date: the legal rates of the company's country from the static rate table, each
/// flagged with the company's own setting (ADR-0009) and its VAT status on that date. The settings are read under the table's row-level policy, so a company only
/// ever sees its own.
/// </summary>
internal sealed class VatPolicyQuery(ITenantProfileQuery profiles, CatalogDbContext db, IVatStatusQuery vatStatus) : IVatPolicyQuery
{
    public async Task<VatPolicy?> GetAsync(DateOnly asOf, CancellationToken cancellationToken)
    {
        var profile = await profiles.GetCurrentAsync(cancellationToken);
        if (profile is null)
        {
            return null;
        }

        var rates = VatRates.For(profile.CountryCode, asOf);
        if (rates.Count == 0)
        {
            return null;
        }

        var settings = await db.VatRateSettings
            .AsNoTracking()
            .Where(setting => setting.TenantId == profile.TenantId)
            .ToListAsync(cancellationToken);
        return new VatPolicy(
            profile.CountryCode,
            VatRounding.For(profile.CountryCode),
            VatRounding.Decimals,
            VatRounding.Midpoint,
            VatRateSettings.Merge(
                rates, settings, asOf, await vatStatus.LastNonPayerDayAsync(asOf, cancellationToken), profile.TimeZone));
    }
}
