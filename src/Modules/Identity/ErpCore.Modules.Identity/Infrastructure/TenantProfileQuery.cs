using ErpCore.Infrastructure.Tenancy;
using ErpCore.Modules.Identity.Contracts;
using ErpCore.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace ErpCore.Modules.Identity.Infrastructure;

/// <summary>
/// The current company's row in <c>identity.tenants</c>: the country and base currency the catalog and the inventory cost in. No cache:
/// a company changes its profile rarely, and a stale VAT country would misprice a document.
/// </summary>
internal sealed class TenantProfileQuery(IdentityDbContext db, ITenantContext tenant) : ITenantProfileQuery
{
    public async Task<TenantProfile?> GetCurrentAsync(CancellationToken cancellationToken)
    {
        if (tenant.Current is not { } tenantId)
        {
            return null;
        }

        var profile = await db.Tenants
            .AsNoTracking()
            .Where(entity => entity.Id == tenantId)
            .Select(entity => new
            {
                entity.CountryCode,
                entity.BaseCurrency,
                entity.Name,
                entity.TaxId,
                entity.AddressLine1,
                entity.AddressLine2,
                entity.City,
                entity.PostalCode,
                entity.Email,
                entity.Phone,
                entity.LogoPath,
                entity.LogoContentType,
                entity.Iban,
                entity.SecondTaxId,
                entity.LegalForm,
                entity.IssueEQaime,
                entity.TimeZone,
                entity.ClosedUntil,
                entity.DisplayFormat,
                entity.DefaultPaymentTermDays,
            })
            .FirstOrDefaultAsync(cancellationToken);

        if (profile is null)
        {
            return null;
        }

        // Half an address prints worse than none: a document either carries the line and the city or no address block at all.
        var address = profile.AddressLine1 is { Length: > 0 } line1 && profile.City is { Length: > 0 } city
            ? new CompanyAddress(line1, profile.AddressLine2, city, profile.PostalCode)
            : null;

        return new TenantProfile(
            tenantId,
            profile.CountryCode,
            new Currency(profile.BaseCurrency),
            profile.Name,
            profile.TaxId,
            address,
            profile.Email,
            profile.Phone,
            profile.LogoPath,
            profile.LogoContentType,
            profile.Iban,
            profile.SecondTaxId,
            profile.LegalForm,
            profile.IssueEQaime,
            CompanyTime.Effective(profile.CountryCode, profile.TimeZone),
            profile.ClosedUntil,
            profile.DisplayFormat,
            profile.DefaultPaymentTermDays);
    }
}
