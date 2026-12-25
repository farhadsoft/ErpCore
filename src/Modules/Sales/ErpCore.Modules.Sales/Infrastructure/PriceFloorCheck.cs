using System.Diagnostics;
using System.Globalization;
using ErpCore.Infrastructure.Auditing;
using ErpCore.Infrastructure.Authorization;
using ErpCore.Infrastructure.Tenancy;
using ErpCore.Modules.Catalog.Contracts;
using ErpCore.Modules.Identity.Contracts;
using ErpCore.Modules.Sales.Contracts;
using ErpCore.Modules.Sales.Domain;
using ErpCore.SharedKernel;
using Microsoft.Extensions.DependencyInjection;

namespace ErpCore.Modules.Sales.Infrastructure;

/// <summary>
/// What a save asks about its prices. <paramref name="Stored"/> are the lines the document already held under the same customer, price
/// list and date (none when one of them changed): an unchanged line is not asked about again. <paramref name="PriceDate"/> is the day the
/// prices are compared on. <paramref name="DateField"/> names the date a limited member may only set to today, null when the document has
/// no such rule; <paramref name="AlwaysToday"/> asks it even when no line is new. <paramref name="CreatedBy"/> is the document's creator.
/// </summary>
internal sealed record PriceFloorRequest(
    IReadOnlyList<PricedLine> Lines,
    IReadOnlyList<PricedLine> Stored,
    DateOnly PriceDate,
    Guid? CreatedBy,
    string? DateField,
    bool AlwaysToday = false,
    string PriceField = "unitPrice");

/// <summary>
/// The one check of a sales price against the member who saves it (decisions 82 to 84); every write of a sales line calls it. A holder of
/// <see cref="SalesPermissions.PriceOverride"/> passes and leaves an audit entry when the price is below the creator's lowest one. A
/// member with a selling limit stays at or above their own price list less their own discount, whatever list the document names. Everybody
/// else is not limited. The limit is read once per save. No cost is read here.
/// </summary>
internal sealed class PriceFloorCheck(
    ITenantContext tenant,
    IClock clock,
    ITenantAccessResolver access,
    ISellingLimitQuery limits,
    IPriceListQuery priceLists,
    IProductQuery products,
    ITenantProfileQuery profiles,
    IAuditSink audit,
    IServiceScopeFactory scopes)
{
    public const string BelowMinimum = "sales.price_below_minimum";

    private const string DateNotAllowed = "sales.price_date_not_allowed";

    private static readonly Error ActorRequired = new(
        "sales.actor_required",
        "Saving a sales document needs the user who saves it: their price limit is checked.");

    private static readonly Error CompanyRequired = new("sales.tenant_required", "Sales documents live inside a company.");

    /// <summary>
    /// Refuses the first line the member may not sell at its price. On success the answer holds the 0-based positions of the lines an
    /// override let through, for <see cref="AuditAsync"/>.
    /// </summary>
    public async Task<Result<IReadOnlyList<int>>> CheckAsync(PriceFloorRequest request, CancellationToken cancellationToken)
    {
        if (tenant.UserId is not { } userId)
        {
            return Result.Failure<IReadOnlyList<int>>(ActorRequired);
        }

        if (tenant.Current is null || await profiles.GetCurrentAsync(cancellationToken) is not { } profile)
        {
            return Result.Failure<IReadOnlyList<int>>(CompanyRequired);
        }

        var kept = PriceFloor.Kept(request.Lines, request.Stored);
        var open = Enumerable.Range(0, request.Lines.Count).Where(index => !kept[index]).ToList();
        var productIds = open.Select(index => request.Lines[index].ProductId).Distinct().ToList();

        if (await MayOverrideAsync(userId, cancellationToken))
        {
            // A limit left over from before its member got the override binds nobody, so nothing is measured against it.
            var creator = request.CreatedBy is { } createdBy && !await CreatorMayOverrideAsync(createdBy, cancellationToken)
                ? await limits.ForUserAsync(createdBy, cancellationToken)
                : null;
            var expected = await ListPricesAsync(creator?.PriceListId, productIds, request.PriceDate, profile, cancellationToken);
            return Result.Success<IReadOnlyList<int>>([.. open.Where(index =>
                expected.TryGetValue(request.Lines[index].ProductId, out var price)
                && !Allows(request.Lines[index], price, creator?.MaxDiscountPercent ?? 0m))]);
        }

        if (await limits.ForUserAsync(userId, cancellationToken) is not { } limit)
        {
            return Result.Success<IReadOnlyList<int>>([]);
        }

        if (request.DateField is { } field
            && (request.AlwaysToday || open.Count > 0)
            && NotToday(request.PriceDate, CompanyTime.Today(clock.UtcNow, profile.TimeZone), field) is { } dated)
        {
            return Result.Failure<IReadOnlyList<int>>(dated);
        }

        var prices = await ListPricesAsync(limit.PriceListId, productIds, request.PriceDate, profile, cancellationToken);
        foreach (var index in open)
        {
            var line = request.Lines[index];
            if (!prices.TryGetValue(line.ProductId, out var price))
            {
                return Result.Failure<IReadOnlyList<int>>(await NoPriceAsync(index, line, cancellationToken));
            }

            if (!Allows(line, price, limit.MaxDiscountPercent))
            {
                var lowest = PriceFloor.Lowest(price, limit.MaxDiscountPercent);
                return Result.Failure<IReadOnlyList<int>>(await TooLowAsync(index, line, lowest, request.PriceField, cancellationToken));
            }
        }

        return Result.Success<IReadOnlyList<int>>([]);
    }

    /// <summary>
    /// Records the prices an override let through, one entry per save, in the transaction <paramref name="source"/> has open: it commits
    /// or rolls back with the lines. It names the lines, the products and the rule, never an amount.
    /// </summary>
    public async Task AuditAsync(
        SalesDbContext source,
        Guid documentId,
        IReadOnlyList<PricedLine> lines,
        IReadOnlyList<int> below,
        CancellationToken cancellationToken)
    {
        if (below.Count == 0)
        {
            return;
        }

        await audit.WriteAsync(
            [
                new AuditRecord(
                    "sales.price_limit",
                    documentId.ToString(),
                    "below_floor",
                    [
                        new AuditFieldChange("rule", null, BelowMinimum),
                        .. below.Select(index => new AuditFieldChange(
                            string.Create(CultureInfo.InvariantCulture, $"line {index + 1}"),
                            null,
                            lines[index].ProductId.ToString())),
                    ],
                    tenant.UserId,
                    tenant.Current?.Value,
                    clock.UtcNow,
                    Activity.Current?.TraceId.ToString()),
            ],
            source,
            cancellationToken);
    }

    /// <summary>The refusal of a limited member who posts an invoice of another day than <paramref name="today"/>.</summary>
    public async Task<Error?> PostingDateAsync(DateOnly issueDate, DateOnly today, CancellationToken cancellationToken) =>
        await OwnLimitAsync(cancellationToken) is null ? null : NotToday(issueDate, today, "/issueDate");

    /// <summary>The refusal of a limited member who posts lines last saved on an earlier day, when one is below their lowest price today.</summary>
    public async Task<Error?> PostingPriceAsync(IReadOnlyList<PricedLine> lines, DateOnly today, CancellationToken cancellationToken) =>
        await OwnLimitAsync(cancellationToken) is null
            ? null
            : (await CheckAsync(new PriceFloorRequest(lines, [], today, null, null), cancellationToken)).Error;

    /// <summary>The price list a new document of this member starts with: the one the limit that binds them names, while a document may use it.</summary>
    public async Task<Guid?> StartingListAsync(CancellationToken cancellationToken)
    {
        if (await OwnLimitAsync(cancellationToken) is not { PriceListId: { } listId }
            || await profiles.GetCurrentAsync(cancellationToken) is not { } profile)
        {
            return null;
        }

        return await UsableAsync(listId, profile, cancellationToken) ? listId : null;
    }

    /// <summary>
    /// The lowest price of each product for the signed-in member today, null when nothing limits them. A product no list has a price for
    /// is absent: the member cannot sell it.
    /// </summary>
    public async Task<IReadOnlyDictionary<Guid, decimal>?> LowestAsync(IReadOnlyList<Guid> productIds, CancellationToken cancellationToken)
    {
        if (await OwnLimitAsync(cancellationToken) is not { } limit
            || await profiles.GetCurrentAsync(cancellationToken) is not { } profile)
        {
            return null;
        }

        var today = CompanyTime.Today(clock.UtcNow, profile.TimeZone);
        var prices = await ListPricesAsync(limit.PriceListId, [.. productIds.Distinct()], today, profile, cancellationToken);
        return prices.ToDictionary(price => price.Key, price => PriceFloor.Lowest(price.Value, limit.MaxDiscountPercent));
    }

    private static bool Allows(PricedLine line, decimal listPrice, decimal maxDiscountPercent) =>
        PriceFloor.Allows(line.UnitPrice, line.DiscountPercent, listPrice, maxDiscountPercent);

    /// <summary>The limit that binds the signed-in member; null when they have none or may go below it.</summary>
    private async Task<SellingLimit?> OwnLimitAsync(CancellationToken cancellationToken) =>
        tenant.UserId is { } userId && !await MayOverrideAsync(userId, cancellationToken)
            ? await limits.ForUserAsync(userId, cancellationToken)
            : null;

    private async Task<bool> MayOverrideAsync(Guid userId, CancellationToken cancellationToken) =>
        tenant.Current is { } tenantId
        && (await access.GetAsync(userId, tenantId, cancellationToken)).Has(SalesPermissions.PriceOverride);

    /// <summary>
    /// The same question about the document's creator, asked in a scope of its own: reading a member's access publishes that member as the
    /// current user of its scope, and everything this request records must keep naming the one who saves.
    /// </summary>
    private async Task<bool> CreatorMayOverrideAsync(Guid createdBy, CancellationToken cancellationToken)
    {
        if (tenant.Current is not { } tenantId)
        {
            return false;
        }

        await using var scope = scopes.CreateAsyncScope();
        var creators = scope.ServiceProvider.GetRequiredService<ITenantAccessResolver>();
        return (await creators.GetAsync(createdBy, tenantId, cancellationToken)).Has(SalesPermissions.PriceOverride);
    }

    /// <summary>
    /// The prices a limit is measured from: the member's own list, and the company's default list for a product it has no price for, or
    /// for all of them when the member has no list, or it is gone or in another currency.
    /// </summary>
    private async Task<Dictionary<Guid, decimal>> ListPricesAsync(
        Guid? listId,
        List<Guid> productIds,
        DateOnly on,
        TenantProfile profile,
        CancellationToken cancellationToken)
    {
        var found = new Dictionary<Guid, decimal>();
        if (productIds.Count > 0 && listId is { } own && await UsableAsync(own, profile, cancellationToken))
        {
            await AddAsync(own, productIds);
        }

        var missing = productIds.Where(product => !found.ContainsKey(product)).ToList();
        if (missing.Count > 0
            && (await priceLists.ListAsync(cancellationToken)).FirstOrDefault(list => list.IsDefault) is { } standard
            && standard.Currency == profile.BaseCurrency.Code)
        {
            await AddAsync(standard.Id, missing);
        }

        return found;

        async Task AddAsync(Guid list, List<Guid> wanted)
        {
            foreach (var (product, price) in await priceLists.PricesAsync(list, wanted, on, cancellationToken))
            {
                found[product] = price.UnitPrice;
            }
        }
    }

    private async Task<bool> UsableAsync(Guid listId, TenantProfile profile, CancellationToken cancellationToken) =>
        await priceLists.FindAsync(listId, cancellationToken) is { } list && list.Currency == profile.BaseCurrency.Code;

    private static Error? NotToday(DateOnly date, DateOnly today, string field)
    {
        if (date == today)
        {
            return null;
        }

        var message = string.Create(
            CultureInfo.InvariantCulture,
            $"Your prices are limited, so the document is dated today ({today:yyyy-MM-dd}), not {date:yyyy-MM-dd}.");
        return new Error(DateNotAllowed, message, new Dictionary<string, IReadOnlyList<string>> { [field] = [message] });
    }

    private async Task<Error> NoPriceAsync(int index, PricedLine line, CancellationToken cancellationToken)
    {
        var product = await products.GetAsync(line.ProductId, cancellationToken);
        var message = $"\"{product?.Name}\" has no price in your price list or the default one, so you cannot sell it.";
        return new Error(
            "sales.price_not_in_list",
            message,
            new Dictionary<string, IReadOnlyList<string>> { [$"/lines/{index}/productId"] = [message] },
            new Dictionary<string, object?> { ["productCode"] = product?.Code, ["productName"] = product?.Name });
    }

    private async Task<Error> TooLowAsync(int index, PricedLine line, decimal lowest, string priceField, CancellationToken cancellationToken)
    {
        var product = await products.GetAsync(line.ProductId, cancellationToken);
        var amount = lowest.ToString("0.####", CultureInfo.InvariantCulture);
        var message = $"The price of \"{product?.Name}\" after the discount is below your lowest price {amount}.";
        var field = priceField == "unitPrice" && line.DiscountPercent > 0m ? "discountPercent" : priceField;
        return new Error(
            BelowMinimum,
            message,
            new Dictionary<string, IReadOnlyList<string>> { [$"/lines/{index}/{field}"] = [message] },
            new Dictionary<string, object?>
            {
                ["productCode"] = product?.Code,
                ["productName"] = product?.Name,
                ["lowestPrice"] = amount,
            });
    }
}
