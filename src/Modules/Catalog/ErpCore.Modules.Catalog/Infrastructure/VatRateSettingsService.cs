using ErpCore.Infrastructure.Tenancy;
using ErpCore.Modules.Catalog.Application;
using ErpCore.Modules.Catalog.Contracts;
using ErpCore.Modules.Catalog.Domain;
using ErpCore.Modules.Identity.Contracts;
using ErpCore.Modules.Sales.Contracts;
using ErpCore.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace ErpCore.Modules.Catalog.Infrastructure;

/// <summary>
/// Writes a company's choice about one legal VAT rate of its country (ADR-0009). Every write of one company runs under one
/// transaction-scoped advisory lock, taken before anything is counted, so the rules below hold also when the company has no rows yet:
/// a default is offered, the default is never switched off (move it first), one rate always stays offered, and a new default clears the
/// old one in an earlier save of the same transaction. Rows go through the change tracker, so the save interceptor audits each change.
/// </summary>
internal sealed class VatRateSettingsService(
    CatalogDbContext db,
    ITenantContext tenant,
    IClock clock,
    ITenantProfileQuery profiles,
    IVatStatusQuery vatStatus) : IVatRateSettingsService
{
    /// <summary>
    /// The prefix of the per-company lock key. It is not the bare company id the Ledger locks on every posting, so a VAT setting never
    /// waits on a posting of the same company.
    /// </summary>
    internal const string LockPrefix = "catalog.vat:";

    private const string CodeIndex = "ux_vat_rate_settings_tenant_code";

    private const string DefaultIndex = "ux_vat_rate_settings_tenant_default";

    public async Task<Result<VatRateDto>> SetAsync(string code, VatRateSettingInput input, CancellationToken cancellationToken)
    {
        if (input.IsEnabled is not { } isEnabled || input.IsDefault is not { } isDefault)
        {
            const string Message = "Both isEnabled and isDefault are required.";
            return Result.Failure<VatRateDto>(new Error(
                "catalog.vat_setting_invalid",
                Message,
                new Dictionary<string, IReadOnlyList<string>>
                {
                    [input.IsEnabled is null ? "/isEnabled" : "/isDefault"] = [Message],
                }));
        }

        if (tenant.Current is not { } tenantId)
        {
            return Result.Failure<VatRateDto>(new Error("catalog.tenant_required", "A VAT rate is set inside a company."));
        }

        var profile = await profiles.GetCurrentAsync(cancellationToken);
        if (profile is null)
        {
            return Result.Failure<VatRateDto>(new Error("catalog.tenant_required", "The company profile is missing."));
        }

        var on = CompanyTime.Today(clock.UtcNow, profile.TimeZone);
        var rates = VatRates.For(profile.CountryCode, on);
        var rate = rates.FirstOrDefault(candidate => string.Equals(candidate.Code, code, StringComparison.Ordinal));
        if (rate is null)
        {
            return Result.Failure<VatRateDto>(new Error(
                "catalog.vat_rate_unknown",
                $"'{code}' is not a VAT rate of {profile.CountryCode} on {on:yyyy-MM-dd}."));
        }

        if (isDefault && !isEnabled)
        {
            return Result.Failure<VatRateDto>(new Error(
                "catalog.vat_default_must_be_enabled",
                "The default VAT rate must be one the company offers."));
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await LockAsync(tenantId, cancellationToken);

        var settings = await db.VatRateSettings
            .Where(setting => setting.TenantId == tenantId)
            .ToListAsync(cancellationToken);
        var current = settings.FirstOrDefault(setting => setting.RateCode == rate.Code);
        var lastNonPayerDay = await vatStatus.LastNonPayerDayAsync(on, cancellationToken);
        var inForce = VatRateSettings.Merge(rates, settings, on, lastNonPayerDay, profile.TimeZone);
        var was = inForce.Single(candidate => candidate.Code == rate.Code);
        var wasEnabled = was.IsEnabled;
        var wasDefault = was.IsDefault;

        if (isDefault && !wasDefault && lastNonPayerDay >= on
            && inForce.Any(other => other is { IsDefault: true, Category: VatCategory.NotSubject }))
        {
            return Result.Failure<VatRateDto>(new Error(
                "catalog.vat_not_payer",
                "The company is not a VAT payer, so its default VAT rate is \"not subject\"."));
        }

        if (wasDefault && !isEnabled)
        {
            return Result.Failure<VatRateDto>(new Error(
                "catalog.vat_default_in_use",
                $"VAT rate {rate.Code} is the company's default and cannot be switched off; set another default first."));
        }

        if (wasEnabled && !isEnabled && !rates.Any(other => other.Code != rate.Code && Offered(settings, other.Code)))
        {
            return Result.Failure<VatRateDto>(new Error(
                "catalog.vat_last_rate",
                $"VAT rate {rate.Code} is the last rate the company offers; at least one must stay on."));
        }

        var now = clock.UtcNow;
        try
        {
            if (isDefault && settings.FirstOrDefault(setting => setting.IsDefault && setting.RateCode != rate.Code) is { } previous)
            {
                // Cleared and saved before the new default is set, so the partial unique index never sees two defaults, whatever order
                // EF would give the statements of one save.
                previous.Set(previous.IsEnabled, isDefault: false, now);
                await db.SaveChangesAsync(cancellationToken);
            }

            if (current is null)
            {
                current = VatRateSetting.Create(tenantId, rate.Code, isEnabled, isDefault, now);
                db.VatRateSettings.Add(current);
                settings.Add(current);
            }
            else if (current.IsEnabled != isEnabled || current.IsDefault != isDefault || (isDefault && !wasDefault))
            {
                // The last case chooses again a default from before the company was a non-payer: the new date makes it count.
                current.Set(isEnabled, isDefault, now);
            }

            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (UniqueViolation(exception))
        {
            db.ChangeTracker.Clear();
            return Result.Failure<VatRateDto>(new Error(
                "catalog.vat_rate_conflict",
                $"VAT rate {rate.Code} was changed by another request at the same time; reload and try again."));
        }

        // Answered as the list reads it, not as it was sent: a non-payer's "not subject" stays the default (#1191).
        return Result.Success(VatRateSettings.Merge(rates, settings, on, lastNonPayerDay, profile.TimeZone)
            .Single(candidate => candidate.Code == rate.Code));
    }

    /// <summary>
    /// The company's VAT settings lock. It is transaction-scoped, so it only holds inside the open transaction the caller began; outside
    /// one it would be released when its own statement ends.
    /// </summary>
    private async Task LockAsync(TenantId tenantId, CancellationToken cancellationToken)
    {
        if (db.Database.CurrentTransaction is null)
        {
            throw new InvalidOperationException("The VAT settings lock is taken inside the write's transaction.");
        }

        await db.Database.ExecuteSqlAsync(
            $"SELECT pg_advisory_xact_lock(hashtext({LockPrefix + tenantId.Value}))",
            cancellationToken);
    }

    /// <summary>A rate with no row is offered; a row says whether it is.</summary>
    private static bool Offered(IEnumerable<VatRateSetting> settings, string code) =>
        settings.FirstOrDefault(setting => setting.RateCode == code)?.IsEnabled ?? true;

    private static bool UniqueViolation(DbUpdateException exception) =>
        exception.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation } postgres
        && postgres.ConstraintName is CodeIndex or DefaultIndex;
}
