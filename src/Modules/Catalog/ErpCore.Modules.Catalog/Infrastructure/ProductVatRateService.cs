using ErpCore.Infrastructure.Records;
using ErpCore.Infrastructure.Tenancy;
using ErpCore.Modules.Catalog.Application;
using ErpCore.Modules.Catalog.Contracts;
using ErpCore.Modules.Catalog.Domain;
using ErpCore.Modules.Identity.Contracts;
using ErpCore.Modules.Sales.Contracts;
using ErpCore.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace ErpCore.Modules.Catalog.Infrastructure;

/// <summary>
/// Lists and moves the products at "not subject to VAT". A product marked for deletion is left out; an inactive one is listed, since it
/// can be switched on again. The products change through the change tracker, so each one is audited.
/// </summary>
internal sealed class ProductVatRateService(
    CatalogDbContext db,
    ITenantContext tenant,
    IClock clock,
    ITenantProfileQuery profiles,
    IVatStatusQuery vatStatus) : IProductVatRateService
{
    private const int DefaultPage = 50;

    private const int MaxPage = 200;

    /// <summary>The most products one request names; the whole list is changed with <c>all</c>.</summary>
    private const int MaxChosen = 500;

    private const int MaxSearch = 100;

    /// <summary>A save that loses to another one is read and tried again, so the product that changed is reported, not the request.</summary>
    private const int Attempts = 3;

    private const string Changed = "catalog.product_changed";

    public async Task<Result<NotSubjectPage>> ListNotSubjectAsync(
        string? search,
        string? after,
        int? limit,
        CancellationToken cancellationToken)
    {
        if (search?.Length > MaxSearch)
        {
            return Result.Failure<NotSubjectPage>(SearchTooLong);
        }

        if (await profiles.GetCurrentAsync(cancellationToken) is not { } profile)
        {
            return Result.Failure<NotSubjectPage>(TenantRequired);
        }

        var matching = NotSubject(profile, search);
        var total = await matching.CountAsync(cancellationToken);
        var take = Math.Clamp(limit ?? DefaultPage, 1, MaxPage);
        if (!string.IsNullOrEmpty(after))
        {
            // Compared by the database, in the order the page is sorted by.
#pragma warning disable CA1309
            matching = matching.Where(product => string.Compare(product.Code, after) > 0);
#pragma warning restore CA1309
        }

        var rows = await matching
            .OrderBy(product => product.Code)
            .Take(take + 1)
            .Select(product => new NotSubjectProduct(product.Id.Value, product.Code, product.Name, product.Version))
            .ToListAsync(cancellationToken);
        var items = rows.Take(take).ToList();
        return Result.Success(new NotSubjectPage(total, items, rows.Count > take ? items[^1].Code : null));
    }

    public async Task<Result<VatRateChange>> ChangeAsync(VatRateChangeInput input, CancellationToken cancellationToken)
    {
        var all = input.All == true;
        if (all == (input.Products is { Count: > 0 }))
        {
            return Result.Failure<VatRateChange>(Invalid("Name the products to change, or set all to true, not both.", "/products"));
        }

        if (input.Products is { Count: > MaxChosen })
        {
            return Result.Failure<VatRateChange>(Invalid($"One request names at most {MaxChosen} products.", "/products"));
        }

        if (input.Products is { } named && named.Any(product => product is null))
        {
            return Result.Failure<VatRateChange>(Invalid("A product in the list is empty.", "/products"));
        }

        if (input.Search?.Length > MaxSearch)
        {
            return Result.Failure<VatRateChange>(SearchTooLong);
        }

        if (await profiles.GetCurrentAsync(cancellationToken) is not { } profile)
        {
            return Result.Failure<VatRateChange>(TenantRequired);
        }

        if (await RefusalAsync(profile, input.VatRate, cancellationToken) is { } refusal)
        {
            return Result.Failure<VatRateChange>(refusal);
        }

        for (var attempt = 1; ; attempt++)
        {
            var result = all
                ? await ChangeAllAsync(profile, input, cancellationToken)
                : await ChangeChosenAsync(profile, input, cancellationToken);
            try
            {
                await db.SaveChangesAsync(cancellationToken);
                return Result.Success(result);
            }
            catch (DbUpdateConcurrencyException) when (attempt < Attempts)
            {
                db.ChangeTracker.Clear();
            }
            catch (DbUpdateConcurrencyException)
            {
                db.ChangeTracker.Clear();
                return Result.Failure<VatRateChange>(new Error(
                    "catalog.write_contended",
                    "The products kept changing while they were saved; try again."));
            }
        }
    }

    private async Task<VatRateChange> ChangeAllAsync(TenantProfile profile, VatRateChangeInput input, CancellationToken cancellationToken)
    {
        var excluded = (input.Except ?? []).Select(id => new ProductId(id)).ToList();
        var products = await NotSubject(profile, input.Search)
            .AsTracking()
            .Where(product => !excluded.Contains(product.Id))
            .ToListAsync(cancellationToken);
        foreach (var product in products)
        {
            product.ChangeVatRate(input.VatRate!, clock.UtcNow, tenant.UserId);
        }

        return new VatRateChange(products.Count, []);
    }

    private async Task<VatRateChange> ChangeChosenAsync(TenantProfile profile, VatRateChangeInput input, CancellationToken cancellationToken)
    {
        var chosen = input.Products!.DistinctBy(product => product.Id).ToList();
        var ids = chosen.Select(product => new ProductId(product.Id)).ToList();
        var found = await db.Products
            .AsTracking()
            .Where(product => ids.Contains(product.Id))
            .ToDictionaryAsync(product => product.Id.Value, cancellationToken);
        var notSubject = NotSubjectCodes(profile);
        var changed = 0;
        var notChanged = new List<NotChangedProduct>();
        foreach (var seen in chosen)
        {
            if (!found.TryGetValue(seen.Id, out var product))
            {
                notChanged.Add(new NotChangedProduct(seen.Id, null, null, "catalog.not_found"));
            }
            else if (product.VatRateCode == input.VatRate)
            {
                // Already there: a repeat of the request changes nothing and reports nothing.
                continue;
            }
            else if (product.Version != seen.Version || product.DeletionMarked || !notSubject.Contains(product.VatRateCode))
            {
                notChanged.Add(new NotChangedProduct(seen.Id, product.Code, product.Name, Changed));
            }
            else
            {
                product.ChangeVatRate(input.VatRate!, clock.UtcNow, tenant.UserId);
                changed++;
            }
        }

        return new VatRateChange(changed, notChanged);
    }

    /// <summary>The new rate is one the company's country has today, is not "not subject", and is one the company offers.</summary>
    private async Task<Error?> RefusalAsync(TenantProfile profile, string? code, CancellationToken cancellationToken)
    {
        var on = CompanyTime.Today(clock.UtcNow, profile.TimeZone);
        var rate = code is null ? null : VatRates.Find(profile.CountryCode, code, on);
        if (rate is null || rate.Category == VatCategory.NotSubject)
        {
            return new Error(
                "catalog.vat_rate_invalid",
                $"'{code}' is not a VAT rate that puts VAT on a product of {profile.CountryCode} on {on:yyyy-MM-dd}.",
                new Dictionary<string, IReadOnlyList<string>> { ["/vatRate"] = ["Choose a VAT rate the company offers."] });
        }

        var offered = VatRateSettings.Merge(
                VatRates.For(profile.CountryCode, on),
                await db.VatRateSettings.AsNoTracking().Where(setting => setting.TenantId == profile.TenantId).ToListAsync(cancellationToken),
                on,
                await vatStatus.LastNonPayerDayAsync(on, cancellationToken),
                profile.TimeZone)
            .Any(candidate => candidate.Code == code && candidate.IsEnabled);
        return offered
            ? null
            : new Error(
                "catalog.vat_rate_disabled",
                $"The company does not offer VAT rate {code}; choose a rate it offers or switch this one on.",
                new Dictionary<string, IReadOnlyList<string>> { ["/vatRate"] = ["Choose a VAT rate the company offers."] });
    }

    private IQueryable<Product> NotSubject(TenantProfile profile, string? search)
    {
        var codes = NotSubjectCodes(profile);
        var query = db.Products.AsNoTracking().Where(product => !product.DeletionMarked && codes.Contains(product.VatRateCode));
        if (string.IsNullOrWhiteSpace(search))
        {
            return query;
        }

        // Folded as the record lists are, so qızıl finds QIZIL.
        var patterns = LikePattern.ContainsWords(search);
        return query.Where(product => patterns.All(pattern => EF.Functions.Like(EF.Property<string>(product, CatalogDbContext.SearchCode), pattern))
            || patterns.All(pattern => EF.Functions.Like(EF.Property<string>(product, CatalogDbContext.SearchName), pattern)));
    }

    private List<string> NotSubjectCodes(TenantProfile profile) =>
        [.. VatRates.For(profile.CountryCode, CompanyTime.Today(clock.UtcNow, profile.TimeZone))
            .Where(rate => rate.Category == VatCategory.NotSubject)
            .Select(rate => rate.Code)];

    private static Error Invalid(string message, string field) =>
        new("catalog.request_invalid", message, new Dictionary<string, IReadOnlyList<string>> { [field] = [message] });

    private static Error SearchTooLong => Invalid($"A search is at most {MaxSearch} characters.", "/search");

    private static Error TenantRequired => new("catalog.tenant_required", "Products belong to a company.");
}
