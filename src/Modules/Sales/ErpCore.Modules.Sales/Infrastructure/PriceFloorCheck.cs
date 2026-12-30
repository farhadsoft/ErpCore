using System.Diagnostics;
using System.Globalization;
using ErpCore.Infrastructure.Auditing;
using ErpCore.Infrastructure.Authorization;
using ErpCore.Infrastructure.Tenancy;
using ErpCore.Modules.Catalog.Contracts;
using ErpCore.Modules.Identity.Contracts;
using ErpCore.Modules.Sales.Application;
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
/// <paramref name="List"/> is the price list a member without the right to change prices is held to, null where the price is not theirs to type.
/// </summary>
internal sealed record PriceFloorRequest(
    IReadOnlyList<PricedLine> Lines,
    IReadOnlyList<PricedLine> Stored,
    DateOnly PriceDate,
    Guid? CreatedBy,
    string? DateField,
    bool AlwaysToday = false,
    string PriceField = "unitPrice",
    ListTerms? List = null);

/// <summary>
/// The price list of a written document: the one it is sent with, and the one <paramref name="Saved"/> on it, null on a new document and
/// when its customer changes. <paramref name="Kept"/> are the lines that stand as they were, whatever the list says now: saved under the
/// same customer, list and date, or taken from an order at the price the server put on it.
/// </summary>
internal sealed record ListTerms(Guid? Sent, Guid? Saved, IReadOnlyList<PricedLine> Kept);

/// <summary>A line below a lowest price, by its 0-based position; <paramref name="Lowest"/> is null when no list has a price for its product.</summary>
internal sealed record BelowLine(int Index, decimal? Lowest);

/// <summary>
/// The one check of a sales price against the member who saves it (decisions 82 to 84); every write of a sales line calls it. A holder of
/// <see cref="SalesPermissions.PriceOverride"/> passes and leaves an audit entry when the price is below the creator's lowest one. A
/// member with a selling limit stays at or above their own price list less their own discount, whatever list the document names; which list
/// they may name is asked too, because a colleague held to the list sells at its prices. A holder of
/// <see cref="SalesPermissions.PriceEdit"/> sets any price and names any list. Everybody else sells at the price of the document's list, without a discount
/// (decision 36). The limit is read once per save. No cost is read here.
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

    private const string NotInList = "sales.price_not_in_list";

    private static readonly Error ActorRequired = new(
        "sales.actor_required",
        "Saving a sales document needs the user who saves it: their price limit is checked.");

    private static readonly Error CompanyRequired = new("sales.tenant_required", "Sales documents live inside a company.");

    /// <summary>
    /// Refuses every line the member may not sell at its price, all in one answer (decision 174). On success the answer holds the 0-based
    /// positions of the lines an override let through, for <see cref="AuditAsync"/>.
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
            var creator = await LimitOfAsync(request.CreatedBy, cancellationToken);
            var expected = await ListPricesAsync(creator?.PriceListId, productIds, request.PriceDate, profile, cancellationToken);
            return Result.Success<IReadOnlyList<int>>([.. open.Where(index =>
                expected.TryGetValue(request.Lines[index].ProductId, out var price)
                && !Allows(request.Lines[index], price, creator?.MaxDiscountPercent ?? 0m))]);
        }

        if (await limits.ForUserAsync(userId, cancellationToken) is not { } limit)
        {
            return request.List is { } terms
                && !await HasAsync(userId, SalesPermissions.PriceEdit, cancellationToken)
                && await ListRefusalAsync(request, terms, profile, cancellationToken) is { } offList
                    ? Result.Failure<IReadOnlyList<int>>(offList)
                    : Result.Success<IReadOnlyList<int>>([]);
        }

        if (request.List is { } named
            && await LimitedListRefusalAsync(userId, limit, named, profile, cancellationToken) is { } otherList)
        {
            return Result.Failure<IReadOnlyList<int>>(otherList);
        }

        if (request.DateField is { } field
            && (request.AlwaysToday || open.Count > 0)
            && NotToday(request.PriceDate, CompanyTime.Today(clock.UtcNow, profile.TimeZone), field) is { } dated)
        {
            return Result.Failure<IReadOnlyList<int>>(dated);
        }

        var prices = await ListPricesAsync(limit.PriceListId, productIds, request.PriceDate, profile, cancellationToken);
        var refused = open
            .Where(index => !prices.TryGetValue(request.Lines[index].ProductId, out var price)
                || !Allows(request.Lines[index], price, limit.MaxDiscountPercent))
            .ToList();
        return refused.Count == 0
            ? Result.Success<IReadOnlyList<int>>([])
            : Result.Failure<IReadOnlyList<int>>(await RefusalAsync(request, refused, prices, limit, profile, cancellationToken));
    }

    /// <summary>The entry of the lines an override let through, by their 0-based positions; null when there are none.</summary>
    public static PriceLimitEntry? Entry(Guid documentId, IReadOnlyList<PricedLine> lines, IReadOnlyList<int> below) => below.Count == 0
        ? null
        : new PriceLimitEntry(
            "sales.price_limit",
            documentId,
            "below_floor",
            [
                new("rule", BelowMinimum),
                .. below.Select(index => new KeyValuePair<string, string>(
                    string.Create(CultureInfo.InvariantCulture, $"line {index + 1}"),
                    lines[index].ProductId.ToString())),
            ]);

    /// <summary>
    /// Records the prices an override let through, one entry per save, in the transaction <paramref name="source"/> has open: it commits
    /// or rolls back with the lines.
    /// </summary>
    public async Task AuditAsync(
        SalesDbContext source,
        Guid documentId,
        IReadOnlyList<PricedLine> lines,
        IReadOnlyList<int> below,
        CancellationToken cancellationToken)
    {
        if (Entry(documentId, lines, below) is not { } entry)
        {
            return;
        }

        await audit.WriteAsync(
            [
                new AuditRecord(
                    entry.EntityType,
                    entry.DocumentId.ToString(),
                    entry.Action,
                    [.. entry.Fields.Select(field => new AuditFieldChange(field.Key, null, field.Value))],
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

    /// <summary>
    /// The refusal of a limited member who posts a line below their lowest price today. <paramref name="standing"/> are the lines whose
    /// price is not asked again.
    /// </summary>
    public async Task<Error?> PostingPriceAsync(
        IReadOnlyList<PricedLine> lines,
        IReadOnlyList<PricedLine> standing,
        DateOnly today,
        CancellationToken cancellationToken) =>
        await OwnLimitAsync(cancellationToken) is null
            ? null
            : (await CheckAsync(new PriceFloorRequest(lines, standing, today, null, null), cancellationToken)).Error;

    /// <summary>The 0-based positions of the lines the signed-in member could not sell today by their own limit; none when nothing limits them.</summary>
    public async Task<IReadOnlySet<int>> BeyondOwnLimitAsync(IReadOnlyList<PricedLine> lines, CancellationToken cancellationToken) =>
        await OwnLimitAsync(cancellationToken) is { } limit
            ? (await BelowAsync(limit, lines, cancellationToken)).Select(line => line.Index).ToHashSet()
            : new HashSet<int>();

    /// <summary>
    /// The lines below the lowest price their document's creator could give today, or without a price in any list. A creator nothing
    /// limits is measured by the default list.
    /// </summary>
    public async Task<IReadOnlyList<BelowLine>> BelowCreatorsAsync(
        Guid? createdBy, IReadOnlyList<PricedLine> lines, CancellationToken cancellationToken) =>
        await BelowAsync(await LimitOfAsync(createdBy, cancellationToken), lines, cancellationToken);

    /// <summary>
    /// What each product costs today for the signed-in member: its price in <paramref name="listId"/>, or in the default list when that one
    /// has none, raised to their lowest price. A product without a price, or one they cannot sell, is absent. A raised price came from no
    /// price document.
    /// </summary>
    public async Task<IReadOnlyDictionary<Guid, TodayPrice>> TodayPricesAsync(
        Guid? listId, IReadOnlyList<Guid> productIds, CancellationToken cancellationToken)
    {
        if (await profiles.GetCurrentAsync(cancellationToken) is not { } profile)
        {
            return new Dictionary<Guid, TodayPrice>();
        }

        var today = CompanyTime.Today(clock.UtcNow, profile.TimeZone);
        var prices = await PriceRowsAsync(listId, [.. productIds.Distinct()], today, profile, cancellationToken);
        var lowest = await LowestAsync(productIds, cancellationToken);
        return prices
            .Where(price => lowest is null || lowest.ContainsKey(price.Key))
            .ToDictionary(
                price => price.Key,
                price => lowest is not null && lowest[price.Key] > price.Value.UnitPrice
                    ? new TodayPrice(lowest[price.Key], null)
                    : new TodayPrice(price.Value.UnitPrice, price.Value.SourceDocumentId));
    }

    /// <summary>At which prices the signed-in member may sell, for a form that opens its price fields or keeps them closed.</summary>
    public async Task<PriceRule> RuleAsync(CancellationToken cancellationToken) =>
        await OwnLimitAsync(cancellationToken) is not null ? PriceRule.Limit
        : await HeldToListAsync(cancellationToken) ? PriceRule.List
        : PriceRule.Free;

    /// <summary>
    /// The price list a new document of this member starts with: the one the limit that binds them names, while a document may use it, and
    /// the default one for a member held to the list.
    /// </summary>
    public async Task<Guid?> StartingListAsync(CancellationToken cancellationToken)
    {
        if (await profiles.GetCurrentAsync(cancellationToken) is not { } profile)
        {
            return null;
        }

        if (await OwnLimitAsync(cancellationToken) is { } limit)
        {
            return limit.PriceListId is { } listId && await UsableAsync(listId, profile, cancellationToken) ? listId : null;
        }

        return await HeldToListAsync(cancellationToken) ? (await DefaultListAsync(profile, cancellationToken))?.Id : null;
    }

    /// <summary>
    /// The price list a change is saved with: the one it was sent with. A member held to the list who sends none, and changed more than
    /// what <paramref name="kept"/> stands for, gets the default one; an old document without a list is saved unchanged without one.
    /// </summary>
    public async Task<Guid?> ListOfChangeAsync(
        Guid? sent, IReadOnlyList<PricedLine> lines, IReadOnlyList<PricedLine> kept, CancellationToken cancellationToken) =>
        sent is null
        && !PriceFloor.Kept(lines, kept).All(line => line)
        && await HeldToListAsync(cancellationToken)
        && await profiles.GetCurrentAsync(cancellationToken) is { } profile
            ? (await DefaultListAsync(profile, cancellationToken))?.Id
            : sent;

    /// <summary>
    /// The lowest price of each product for the signed-in member today, null when nothing limits them. A product no list has a price for
    /// is absent: the member cannot sell it.
    /// </summary>
    public async Task<IReadOnlyDictionary<Guid, decimal>?> LowestAsync(IReadOnlyList<Guid> productIds, CancellationToken cancellationToken)
    {
        return await OwnLimitAsync(cancellationToken) is { } limit ? await LowestAsync(limit, productIds, cancellationToken) : null;
    }

    /// <summary>
    /// The lowest price of each product that <paramref name="userId"/> could give today; the default list's price when nothing limits
    /// them. A product no list has a price for is absent.
    /// </summary>
    public async Task<IReadOnlyDictionary<Guid, decimal>> LowestOfAsync(
        Guid userId, IReadOnlyList<Guid> productIds, CancellationToken cancellationToken) =>
        await LowestAsync(await LimitOfAsync(userId, cancellationToken), productIds, cancellationToken) ?? new Dictionary<Guid, decimal>();

    private async Task<Dictionary<Guid, decimal>?> LowestAsync(
        SellingLimit? limit, IReadOnlyList<Guid> productIds, CancellationToken cancellationToken)
    {
        if (await profiles.GetCurrentAsync(cancellationToken) is not { } profile)
        {
            return null;
        }

        var today = CompanyTime.Today(clock.UtcNow, profile.TimeZone);
        var prices = await ListPricesAsync(limit?.PriceListId, [.. productIds.Distinct()], today, profile, cancellationToken);
        return prices.ToDictionary(price => price.Key, price => PriceFloor.Lowest(price.Value, limit?.MaxDiscountPercent ?? 0m));
    }

    private async Task<IReadOnlyList<BelowLine>> BelowAsync(
        SellingLimit? limit, IReadOnlyList<PricedLine> lines, CancellationToken cancellationToken)
    {
        if (lines.Count == 0 || await profiles.GetCurrentAsync(cancellationToken) is not { } profile)
        {
            return [];
        }

        var today = CompanyTime.Today(clock.UtcNow, profile.TimeZone);
        var discount = limit?.MaxDiscountPercent ?? 0m;
        var prices = await ListPricesAsync(
            limit?.PriceListId, [.. lines.Select(line => line.ProductId).Distinct()], today, profile, cancellationToken);
        var below = new List<BelowLine>();
        foreach (var (index, line) in lines.Index())
        {
            if (!prices.TryGetValue(line.ProductId, out var price))
            {
                below.Add(new BelowLine(index, null));
            }
            else if (!Allows(line, price, discount))
            {
                below.Add(new BelowLine(index, PriceFloor.Lowest(price, discount)));
            }
        }

        return below;
    }

    private static bool Allows(PricedLine line, decimal listPrice, decimal maxDiscountPercent) =>
        PriceFloor.Allows(line.UnitPrice, line.DiscountPercent, listPrice, maxDiscountPercent);

    /// <summary>The limit that binds the signed-in member; null when they have none or may go below it.</summary>
    private async Task<SellingLimit?> OwnLimitAsync(CancellationToken cancellationToken) =>
        tenant.UserId is { } userId && !await MayOverrideAsync(userId, cancellationToken)
            ? await limits.ForUserAsync(userId, cancellationToken)
            : null;

    private Task<bool> MayOverrideAsync(Guid userId, CancellationToken cancellationToken) =>
        HasAsync(userId, SalesPermissions.PriceOverride, cancellationToken);

    private async Task<bool> HasAsync(Guid userId, string permission, CancellationToken cancellationToken) =>
        tenant.Current is { } tenantId && (await access.GetAsync(userId, tenantId, cancellationToken)).Has(permission);

    /// <summary>Whether the signed-in member sells at the list's prices only: no limit of their own, and no right to change a price.</summary>
    private async Task<bool> HeldToListAsync(CancellationToken cancellationToken) =>
        tenant.UserId is { } userId
        && !await MayOverrideAsync(userId, cancellationToken)
        && !await HasAsync(userId, SalesPermissions.PriceEdit, cancellationToken)
        && await limits.ForUserAsync(userId, cancellationToken) is null;

    /// <summary>
    /// The limit that binds a member, such as a document's creator; null when none does. A limit left over from before its member got the
    /// override binds nobody, so nothing is measured against it.
    /// </summary>
    private async Task<SellingLimit?> LimitOfAsync(Guid? userId, CancellationToken cancellationToken) =>
        userId is { } member && !await MemberMayOverrideAsync(member, cancellationToken)
            ? await limits.ForUserAsync(member, cancellationToken)
            : null;

    /// <summary>
    /// The same question about any member, asked in a scope of its own: reading a member's access publishes that member as the
    /// current user of its scope, and everything this request records must keep naming the one who saves.
    /// </summary>
    private async Task<bool> MemberMayOverrideAsync(Guid userId, CancellationToken cancellationToken)
    {
        if (tenant.Current is not { } tenantId)
        {
            return false;
        }

        await using var scope = scopes.CreateAsyncScope();
        var members = scope.ServiceProvider.GetRequiredService<ITenantAccessResolver>();
        return (await members.GetAsync(userId, tenantId, cancellationToken)).Has(SalesPermissions.PriceOverride);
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
        CancellationToken cancellationToken) =>
        (await PriceRowsAsync(listId, productIds, on, profile, cancellationToken)).ToDictionary(row => row.Key, row => row.Value.UnitPrice);

    /// <summary>The same prices, each with the price document that wrote it.</summary>
    private async Task<Dictionary<Guid, PriceListPrice>> PriceRowsAsync(
        Guid? listId,
        List<Guid> productIds,
        DateOnly on,
        TenantProfile profile,
        CancellationToken cancellationToken)
    {
        var found = new Dictionary<Guid, PriceListPrice>();
        if (productIds.Count > 0 && listId is { } own && await UsableAsync(own, profile, cancellationToken))
        {
            await AddAsync(own, productIds);
        }

        var missing = productIds.Where(product => !found.ContainsKey(product)).ToList();
        if (missing.Count > 0 && await DefaultListAsync(profile, cancellationToken) is { } standard)
        {
            await AddAsync(standard.Id, missing);
        }

        return found;

        async Task AddAsync(Guid list, List<Guid> wanted)
        {
            foreach (var (product, price) in await priceLists.PricesAsync(list, wanted, on, cancellationToken))
            {
                found[product] = price;
            }
        }
    }

    private async Task<bool> UsableAsync(Guid listId, TenantProfile profile, CancellationToken cancellationToken) =>
        await priceLists.FindAsync(listId, cancellationToken) is { } list && list.Currency == profile.BaseCurrency.Code;

    /// <summary>The company's default price list; null when there is none or a document may not use it.</summary>
    private async Task<PriceListInfo?> DefaultListAsync(TenantProfile profile, CancellationToken cancellationToken) =>
        (await priceLists.ListAsync(cancellationToken)).FirstOrDefault(list => list.IsDefault) is { } standard
        && standard.Currency == profile.BaseCurrency.Code
            ? standard
            : null;

    /// <summary>
    /// The refusal of the lines that are not sold at their list's price without a discount, all in one answer. The list is the default one
    /// or the one already saved on the document: choosing another would choose the price. That is asked of a save without a new line too,
    /// or the next save would find the other list on the document.
    /// </summary>
    private async Task<Error?> ListRefusalAsync(
        PriceFloorRequest request, ListTerms terms, TenantProfile profile, CancellationToken cancellationToken)
    {
        var kept = PriceFloor.Kept(request.Lines, terms.Kept);
        var open = Enumerable.Range(0, request.Lines.Count).Where(index => !kept[index]).ToList();
        if (open.Count == 0 && (terms.Sent is null || terms.Sent == terms.Saved))
        {
            return null;
        }

        var standard = await DefaultListAsync(profile, cancellationToken);
        if (open.Count == 0)
        {
            return terms.Sent == standard?.Id ? null : OtherList(standard);
        }

        var saved = terms.Sent is { } sent && sent == terms.Saved ? await priceLists.FindAsync(sent, cancellationToken) : null;
        if ((saved ?? standard) is not { } list)
        {
            return Refusal([.. open.Select(NoList)]);
        }

        if (request.DateField is { } field
            && NotToday(request.PriceDate, CompanyTime.Today(clock.UtcNow, profile.TimeZone), field) is { } dated)
        {
            return dated;
        }

        List<Guid> productIds = [.. open.Select(index => request.Lines[index].ProductId).Distinct()];
        var prices = await priceLists.PricesAsync(list.Id, productIds, request.PriceDate, cancellationToken);
        var otherList = terms.Sent is { } named && named != list.Id;
        var wrong = open
            .Where(index => otherList
                || !prices.TryGetValue(request.Lines[index].ProductId, out var price)
                || request.Lines[index].UnitPrice != price.UnitPrice
                || request.Lines[index].DiscountPercent != 0m)
            .ToList();
        if (wrong.Count == 0)
        {
            return null;
        }

        var found = await products.GetManyAsync([.. wrong.Select(index => request.Lines[index].ProductId).Distinct()], cancellationToken);
        return Refusal([.. wrong.Select(index =>
        {
            var line = request.Lines[index];
            var product = found.GetValueOrDefault(line.ProductId);
            return !prices.TryGetValue(line.ProductId, out var price) ? NoListPrice(index, product, list.Name, request.PriceDate)
                : otherList || line.UnitPrice != price.UnitPrice ? Changed(index, product, list.Name, price.UnitPrice)
                : Discounted(index, product);
        })]);
    }

    /// <summary>
    /// The refusal of a list a limited member may not name: only their own, the default one, the one already saved on the document, or none.
    /// Their own prices are held by the limit; the list is what a colleague held to it would sell at (ERPCO-912).
    /// </summary>
    private async Task<Error?> LimitedListRefusalAsync(
        Guid userId, SellingLimit limit, ListTerms terms, TenantProfile profile, CancellationToken cancellationToken)
    {
        if (terms.Sent is not { } sent
            || sent == terms.Saved
            || await HasAsync(userId, SalesPermissions.PriceEdit, cancellationToken))
        {
            return null;
        }

        var own = limit.PriceListId is { } listId && await UsableAsync(listId, profile, cancellationToken)
            ? await priceLists.FindAsync(listId, cancellationToken)
            : null;
        var standard = await DefaultListAsync(profile, cancellationToken);
        return sent == own?.Id || sent == standard?.Id ? null : OtherList(own ?? standard);
    }

    /// <summary>The refusal of a list the member may not put on the document; <paramref name="standard"/> is the one to use instead.</summary>
    private static Error OtherList(PriceListInfo? standard)
    {
        var message = standard is null
            ? "You may not choose the price list, and the company has no default one."
            : $"You may not choose another price list than \"{standard.Name}\".";
        return new Error(
            standard is null ? "sales.price_list_missing" : "sales.price_list_change_not_allowed",
            message,
            new Dictionary<string, IReadOnlyList<string>> { ["/priceListId"] = [message] },
            standard is null ? null : new Dictionary<string, object?> { ["listName"] = standard.Name });
    }

    private static Error? NotToday(DateOnly date, DateOnly today, string field)
    {
        if (date == today)
        {
            return null;
        }

        var message = string.Create(
            CultureInfo.InvariantCulture,
            $"Lines are added and priced on a document dated today ({today:yyyy-MM-dd}), not {date:yyyy-MM-dd}.");
        return new Error(
            DateNotAllowed,
            message,
            new Dictionary<string, IReadOnlyList<string>> { [field] = [message] },
            new Dictionary<string, object?> { ["from"] = Day(today), ["to"] = Day(today), ["date"] = Day(date) });
    }

    private static string Day(DateOnly date) => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    /// <summary>
    /// The refusal of the lines at these 0-based positions: a pointer for each, with the code and the facts of the first. With several, all
    /// of them stand in <c>priceLines</c>.
    /// </summary>
    private async Task<Error> RefusalAsync(
        PriceFloorRequest request,
        List<int> refused,
        Dictionary<Guid, decimal> prices,
        SellingLimit limit,
        TenantProfile profile,
        CancellationToken cancellationToken)
    {
        var found = await products.GetManyAsync([.. refused.Select(index => request.Lines[index].ProductId).Distinct()], cancellationToken);
        var listName = refused.Any(index => !prices.ContainsKey(request.Lines[index].ProductId))
            ? await ListToFillAsync(limit.PriceListId, profile, cancellationToken)
            : null;
        var faults = refused
            .Select(index =>
            {
                var line = request.Lines[index];
                var product = found.GetValueOrDefault(line.ProductId);
                return prices.TryGetValue(line.ProductId, out var price)
                    ? TooLow(index, line, product, PriceFloor.Lowest(price, limit.MaxDiscountPercent), request.PriceField)
                    : NoPrice(index, product, listName, request.PriceDate);
            })
            .ToList();
        return Refusal(faults);
    }

    /// <summary>One answer for every fault: the code and the facts of the first, and with several, all of them in <c>priceLines</c>.</summary>
    private static Error Refusal(List<PriceFault> faults)
    {
        var extensions = new Dictionary<string, object?>(faults[0].Facts);
        if (faults.Count > 1)
        {
            extensions["priceLines"] = faults
                .Select(fault => new Dictionary<string, object?>(fault.Facts) { ["code"] = fault.Code, ["line"] = fault.Line })
                .ToList();
        }

        return new Error(
            faults[0].Code,
            string.Join(' ', faults.Select(fault => fault.Message)),
            faults.ToDictionary(fault => $"/lines/{fault.Line}/{fault.Field}", fault => (IReadOnlyList<string>)[fault.Message]),
            extensions);
    }

    /// <summary>The name of the list to add a missing price to: the member's own while a document may use it, else the default one.</summary>
    private async Task<string?> ListToFillAsync(Guid? listId, TenantProfile profile, CancellationToken cancellationToken)
    {
        var list = listId is { } own && await UsableAsync(own, profile, cancellationToken)
            ? await priceLists.FindAsync(own, cancellationToken)
            : (await priceLists.ListAsync(cancellationToken)).FirstOrDefault(candidate => candidate.IsDefault);
        return list?.Name;
    }

    private static PriceFault NoPrice(int index, ProductInfo? product, string? listName, DateOnly on) => new(
        index,
        NotInList,
        "productId",
        $"\"{product?.Name}\" has no price in your price list or the default one, so you cannot sell it.",
        new Dictionary<string, object?>
        {
            ["productCode"] = product?.Code,
            ["productName"] = product?.Name,
            ["listName"] = listName,
            ["on"] = Day(on),
        });

    private static PriceFault NoListPrice(int index, ProductInfo? product, string listName, DateOnly on) =>
        NoPrice(index, product, listName, on) with
        {
            Field = "unitPrice",
            Message = $"\"{product?.Name}\" has no price in the price list \"{listName}\" on {Day(on)}.",
        };

    private static PriceFault NoList(int index) => new(
        index,
        "sales.price_list_missing",
        "unitPrice",
        "The company has no price list to take the price from, and you may not type one.",
        []);

    private static PriceFault Changed(int index, ProductInfo? product, string listName, decimal listPrice)
    {
        var amount = listPrice.ToString("0.####", CultureInfo.InvariantCulture);
        return new PriceFault(
            index,
            "sales.price_change_not_allowed",
            "unitPrice",
            $"You may not change prices. \"{product?.Name}\" costs {amount} in the price list \"{listName}\".",
            new Dictionary<string, object?>
            {
                ["productCode"] = product?.Code,
                ["productName"] = product?.Name,
                ["listName"] = listName,
                ["listPrice"] = amount,
            });
    }

    private static PriceFault Discounted(int index, ProductInfo? product) => new(
        index,
        "sales.discount_change_not_allowed",
        "discountPercent",
        $"You may not give a discount. The discount of \"{product?.Name}\" must be 0.",
        new Dictionary<string, object?>
        {
            ["productCode"] = product?.Code,
            ["productName"] = product?.Name,
        });

    private static PriceFault TooLow(int index, PricedLine line, ProductInfo? product, decimal lowest, string priceField)
    {
        var amount = lowest.ToString("0.####", CultureInfo.InvariantCulture);
        return new PriceFault(
            index,
            BelowMinimum,
            priceField == "unitPrice" && line.DiscountPercent > 0m ? "discountPercent" : priceField,
            $"The price of \"{product?.Name}\" after the discount is below your lowest price {amount}.",
            new Dictionary<string, object?>
            {
                ["productCode"] = product?.Code,
                ["productName"] = product?.Name,
                ["lowestPrice"] = amount,
            });
    }

    /// <summary>What is wrong with the price of one line, by its 0-based position.</summary>
    private sealed record PriceFault(int Line, string Code, string Field, string Message, Dictionary<string, object?> Facts);
}

/// <summary>What a product costs today, and the price document that set it (GH #775), null when none did.</summary>
internal sealed record TodayPrice(decimal UnitPrice, Guid? PriceDocumentId);
