using System.Globalization;
using System.Text.Json.Nodes;
using ErpCore.Infrastructure.Authorization;
using ErpCore.Infrastructure.Persistence;
using ErpCore.Infrastructure.Records;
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
/// The <c>product</c> record provider: the generic form validates the values against the definition, then this class stores them in
/// <c>catalog.products</c> and answers the VAT and unit rules the definition cannot express, because they depend on the company's country
/// and on today's date.
/// </summary>
internal sealed class ProductRecordProvider(
    CatalogDbContext db,
    ITenantContext tenant,
    IClock clock,
    ITenantProfileQuery profiles,
    IProductCodes codes,
    IVatStatusQuery vatStatus,
    IEnumerable<IProductUsageQuery> usage,
    ProductGroupService groups,
    ProductArticles articles,
    ITenantAccessResolver access,
    TenantContext caller,
    ICharacteristicSwitchQuery series) : IRecordProvider
{
    /// <summary>The base fields the definition owns; every other submitted key is a company's custom value.</summary>
    private static readonly HashSet<string> BaseFields =
        new(["code", "article", "group", "name", "kind", "unit", "vatRate", "isActive", SeriesField], StringComparer.Ordinal);

    /// <summary>The mark "Kept by series". Only a file carries it: the definition does not have it, so no form or API call does.</summary>
    private const string SeriesField = "kept_by_series";

    /// <summary>The product's group. The list filter on it reads the group and every subgroup below it.</summary>
    private const string GroupField = "group";

    /// <summary>
    /// The list's filters, search and sort read the table's own columns, so that a product's object is built only when it passes.
    /// A company's custom value of the same name as article or group overrides it in the object, so it does here too.
    /// </summary>
    private static readonly RecordColumns Columns = new(
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["code"] = "f_code",
            ["name"] = "f_name",
            ["article"] = "f_article",
            [GroupField] = "f_group",
            ["kind"] = "f_kind",
            ["unit"] = "f_unit",
            ["vatRate"] = "f_vat_rate",
            ["isActive"] = "f_is_active",
        },
        "f_custom",
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["code"] = "s_code",
            ["name"] = "s_name",
            ["article"] = "s_article",
        });

    private const string UniqueCodeIndex = "ux_products_tenant_code";

    /// <summary>The name the trigger on <c>catalog.products</c> gives its refusal of a doubled article.</summary>
    private const string UniqueArticleRule = "ux_products_article";

    /// <summary>The company's rates in force on the day of the first check: a file of rows is checked against one reading of them.</summary>
    private (DateOnly On, IReadOnlyList<VatRateDto> Rates)? _checkedRates;

    /// <summary>Whether the company keeps stock by series, read once for a file of rows.</summary>
    private bool? _seriesOn;

    public string Entity => "product";

    public string ReadPermission => CatalogPermissions.Read;

    public string WritePermission => CatalogPermissions.Write;

    public async Task<RecordSnapshot?> GetAsync(Guid id, CancellationToken ct)
    {
        var product = await db.Products.FirstOrDefaultAsync(entity => entity.Id == new ProductId(id), ct);
        return product is null ? null : Snapshot(product);
    }

    public Task<bool> ExistsAsync(Guid id, CancellationToken ct) =>
        db.Products.AnyAsync(entity => entity.Id == new ProductId(id), ct);

    public async Task<string?> HeldCustomValueAsync(string field, IReadOnlyCollection<string> values, CancellationToken ct)
    {
        string[] wanted = [.. values];
        return await db.Database.SqlQuery<string>($"""
            SELECT custom ->> {field} AS "Value" FROM catalog.products WHERE custom ->> {field} = ANY({wanted})
            """).FirstOrDefaultAsync(ct);
    }

    public async Task<IReadOnlyList<RecordSnapshot>> QueryAsync(
        RecordQuerySpec spec,
        IReadOnlyDictionary<string, string> fieldTypes,
        int take,
        CancellationToken ct)
    {
        // Article and group are left out when empty, so an old product reads as it did before these fields existed.
        var source = $"""
            SELECT id,
                   jsonb_build_object(
                       'code', code,
                       'name', name,
                       'kind', kind,
                       'unit', unit_code,
                       'vatRate', vat_rate_code,
                       'isActive', is_active)
                   || jsonb_strip_nulls(jsonb_build_object('article', article, 'group', group_id::text))
                   || custom AS data,
                   version, created_at, updated_at, deletion_marked,
                   code AS f_code,
                   name AS f_name,
                   COALESCE(custom ->> 'article', article) AS f_article,
                   COALESCE(custom ->> 'group', group_id::text) AS f_group,
                   kind AS f_kind,
                   unit_code AS f_unit,
                   vat_rate_code AS f_vat_rate,
                   is_active::text AS f_is_active,
                   custom AS f_custom,
                   search_code AS s_code,
                   search_name AS s_name,
                   COALESCE({LikePattern.SearchSql("custom ->> 'article'")}, article_key) AS s_article
              FROM catalog.products
            """;

        spec = await WithSubgroupsAsync(spec, ct);
        var (sql, parameters) = RecordSql.Build(source, [], spec, fieldTypes, take, Columns);
        var rows = await db.Database.SqlQueryRaw<ProductRow>(sql, parameters).ToListAsync(ct);
        return [.. rows.Select(row => new RecordSnapshot(
            row.Id,
            row.Version,
            JsonNode.Parse(row.Data) as JsonObject ?? [],
            row.CreatedAt,
            row.UpdatedAt,
            row.DeletionMarked))];
    }

    public async Task<Result<RecordSnapshot>> CreateAsync(
        JsonObject data,
        IReadOnlyCollection<string> personalCustomFields,
        CancellationToken ct)
    {
        if (tenant.Current is not { } tenantId)
        {
            return Result.Failure<RecordSnapshot>(new Error("catalog.tenant_required", "A product is created inside a company."));
        }

        if (await ValidateAsync(data, storedVatRate: null, ct) is { } invalid)
        {
            return Result.Failure<RecordSnapshot>(invalid);
        }

        var group = await GroupAsync(data, stored: null, ct);
        if (group.IsFailure)
        {
            return Result.Failure<RecordSnapshot>(group.Error!);
        }

        var bySeries = BySeries(data) == true;
        if (bySeries && await SeriesRefusalAsync(data, ct) is { } unkept)
        {
            return Result.Failure<RecordSnapshot>(unkept);
        }

        // Asked before a code is assigned or anything is written; the database holds the same rule for two savings at once.
        var article = Text(data, "article");
        if (await ArticleRefusalAsync(article, except: null, ct) is { } taken)
        {
            return Result.Failure<RecordSnapshot>(taken);
        }

        // isActive in the create data is ignored: the web form sends an unchecked box as false, and a new product is always active.
        // Deactivating is an edit (Update).
        Result<Product> Create(string code)
        {
            var created = Product.Create(
                tenantId,
                code,
                Text(data, "name") ?? string.Empty,
                Kind(data),
                Text(data, "unit") ?? string.Empty,
                Text(data, "vatRate") ?? string.Empty,
                clock.UtcNow,
                tenant.UserId,
                article,
                group.Value);
            if (created.IsSuccess)
            {
                created.Value.SetCustom(MergeCustom("{}", data));

                // Without the lock a marked card takes: nothing can have posted or ordered a product that is not saved yet.
                if (bySeries && created.Value.SetCharacteristicTracking(true, clock.UtcNow, tenant.UserId) is { IsFailure: true } unmarked)
                {
                    return Result.Failure<Product>(unmarked.Error!);
                }
            }

            return created;
        }

        if (Text(data, "code") is not { } typed || string.IsNullOrWhiteSpace(typed))
        {
            return await CreateWithNextCodeAsync(Create, article, ct);
        }

        var product = Create(typed);
        if (product.IsFailure)
        {
            return Result.Failure<RecordSnapshot>(product.Error!);
        }

        db.Products.Add(product.Value);
        return await SaveAsync(product.Value, ct);
    }

    /// <summary>Whether a product saved without a code gets one: the definition then asks for none.</summary>
    public async Task<CodeRule?> CodeRuleAsync(CancellationToken ct) => new((await codes.GetAsync(ct)).Value.Enabled);

    /// <summary>Nobody typed a code, so the company's rule gives it. The day is read first: the counter is locked until the commit.</summary>
    private async Task<Result<RecordSnapshot>> CreateWithNextCodeAsync(
        Func<string, Result<Product>> create,
        string? article,
        CancellationToken ct)
    {
        var day = await profiles.TodayAsync(clock, ct);
        try
        {
            var saved = await db.AddWithGeneratedCodeAsync(
                (transaction, token) => codes.AssignAsync(day, transaction, token),
                create,
                UniqueCode,
                ct);
            return saved.IsSuccess
                ? Result.Success(Snapshot(saved.Value))
                : Result.Failure<RecordSnapshot>(saved.Error!);
        }
        catch (DbUpdateException exception) when (ProductGroupKeys.Violated(exception, ProductGroupKeys.ProductGroupForeignKey))
        {
            return GroupGone();
        }
        catch (DbUpdateException exception) when (ArticleDoubled(exception))
        {
            return await ArticleTakenAsync(article!, except: null, ct);
        }
    }

    public async Task<Result<RecordSnapshot>> UpdateAsync(
        Guid id,
        int version,
        JsonObject data,
        IReadOnlyCollection<string> personalCustomFields,
        CancellationToken ct)
    {
        var product = await db.Products.FirstOrDefaultAsync(entity => entity.Id == new ProductId(id), ct);
        if (product is null)
        {
            return Result.Failure<RecordSnapshot>(new Error("metadata.record_not_found", $"No product record has the id {id}."));
        }

        if (product.Version != version)
        {
            return Result.Failure<RecordSnapshot>(new Error(
                "metadata.record_stale",
                "The record changed since it was loaded; reload and save again."));
        }

        if (await ValidateAsync(data, product.VatRateCode, ct) is { } invalid)
        {
            return Result.Failure<RecordSnapshot>(invalid);
        }

        var group = await GroupAsync(data, product.GroupId, ct);
        if (group.IsFailure)
        {
            return Result.Failure<RecordSnapshot>(group.Error!);
        }

        if (await UnitInUseAsync(product, Text(data, "unit"), ct) is { } inUse)
        {
            return Result.Failure<RecordSnapshot>(inUse);
        }

        // Only a changed article is judged: a product whose article was doubled before is still saved.
        var article = Text(data, "article");
        if (!string.IsNullOrWhiteSpace(article)
            && LikePattern.SearchKey(article.Trim()) != product.ArticleKey
            && await ArticleRefusalAsync(article, product.Id.Value, ct) is { } taken)
        {
            return Result.Failure<RecordSnapshot>(taken);
        }

        var updated = product.Update(
            Text(data, "code") ?? string.Empty,
            Text(data, "name") ?? string.Empty,
            Kind(data),
            Text(data, "unit") ?? string.Empty,
            Text(data, "vatRate") ?? string.Empty,
            Active(data),
            clock.UtcNow,
            tenant.UserId,
            article,
            group.Value);

        if (updated.IsFailure)
        {
            return Result.Failure<RecordSnapshot>(updated.Error!);
        }

        product.SetCustom(MergeCustom(product.Custom, data));
        return await SaveAsync(product, ct);
    }

    /// <summary>
    /// The rules that need the company and the date: the unit is one the catalog knows, and the VAT code exists in the company's country
    /// and is valid today. A typo in the rate becomes a field error, not a wrong invoice later. A rate the company switched off (ADR-0009)
    /// is refused only when it is chosen: on a new product, or when it differs from <paramref name="storedVatRate"/>, so an old product
    /// that still carries it can be renamed.
    /// </summary>
    private async Task<Error?> ValidateAsync(JsonObject data, string? storedVatRate, CancellationToken ct)
    {
        if (UnitProblem(data) is { } unitProblem)
        {
            return unitProblem;
        }

        var vatRate = Text(data, "vatRate");
        var profile = await profiles.GetCurrentAsync(ct);
        if (profile is null)
        {
            return new Error("catalog.tenant_required", "A product is created inside a company.");
        }

        var on = CompanyTime.Today(clock.UtcNow, profile.TimeZone);
        if (vatRate is null || VatRates.Find(profile.CountryCode, vatRate, on) is null)
        {
            return VatRateInvalid(vatRate, profile.CountryCode, on);
        }

        if (string.Equals(vatRate, storedVatRate, StringComparison.Ordinal))
        {
            return null;
        }

        var offered = (await RatesAsync(profile, on, ct)).Any(rate => rate.Code == vatRate && rate.IsEnabled);
        return offered ? null : VatRateDisabled(vatRate);
    }

    private static Error? UnitProblem(JsonObject data)
    {
        var unit = Text(data, "unit");
        return unit is null || !UnitsOfMeasure.Contains(unit)
            ? Field("catalog.unit_invalid", $"'{unit}' is not a unit of measure the catalog knows.", "/unit")
            : null;
    }

    /// <summary>
    /// Stock movements and documents store no unit of their own for stock, so a new unit would relabel old quantities. Saving the same
    /// unit is not a change. A posting at the same instant as the change is not locked against.
    /// </summary>
    private async Task<Error?> UnitInUseAsync(Product product, string? unit, CancellationToken ct)
    {
        if (string.Equals(unit, product.UnitCode, StringComparison.Ordinal))
        {
            return null;
        }

        var uses = new List<ProductUse>();
        foreach (var module in usage)
        {
            uses.AddRange(await module.UsesAsync(product.Id.Value, ct));
        }

        return uses.Count == 0 ? null : UnitInUse(uses);
    }

    /// <summary>The refusal of a new unit names every document that holds the product and what to do (decision 174).</summary>
    private static Error UnitInUse(List<ProductUse> uses)
    {
        var held = string.Join("; ", uses.Select(use =>
        {
            var named = string.Join(", ", use.Documents.Select(Named));
            var words = UseWords[use.Kind];
            return named.Length == 0 ? words : $"{words} {named}{(use.More ? " and more" : string.Empty)}";
        }));
        var what = !uses.All(use => ProductUseKinds.IsRemovable(use.Kind))
            ? "Posted documents keep their unit: create a new product for the new unit."
            : !uses.Any(use => use.Unseen)
                ? "Remove its line there, then change the unit."
                : "Remove its line in each of them; for those you cannot see, ask someone who can. Then change the unit.";
        var message = $"This unit cannot change. The product is on: {held}. {what}";
        return new Error(
            "catalog.unit_in_use",
            message,
            new Dictionary<string, IReadOnlyList<string>> { ["/unit"] = [message] },
            new Dictionary<string, object?> { ["uses"] = uses });
    }

    private static string Named(ProductUseDocument document)
    {
        var marked = document.Marked ? "marked for deletion" : null;
        return document.Number is { } number
            ? marked is null ? number : $"{number} ({marked})"
            : string.Create(
                CultureInfo.InvariantCulture,
                $"of {document.Date:yyyy-MM-dd} ({document.Warehouse}{(marked is null ? string.Empty : $", {marked}")})");
    }

    private static readonly Dictionary<string, string> UseWords = new(StringComparer.Ordinal)
    {
        [ProductUseKinds.CountDraft] = "draft stock count",
        [ProductUseKinds.ReceiptDraft] = "draft goods receipt",
        [ProductUseKinds.TransferDraft] = "draft transfer",
        [ProductUseKinds.OpenOrder] = "open sales order",
        [ProductUseKinds.Count] = "posted stock count",
        [ProductUseKinds.Stock] = "stock document",
        [ProductUseKinds.Sale] = "posted sales document",
    };

    private static Error VatRateInvalid(string? vatRate, string country, DateOnly on) => Field(
        "catalog.vat_rate_invalid",
        $"'{vatRate}' is not a VAT rate of {country} on {on:yyyy-MM-dd}.",
        "/vatRate");

    private static Error VatRateDisabled(string vatRate) => Field(
        "catalog.vat_rate_disabled",
        $"The company does not offer VAT rate {vatRate}; choose a rate it offers or switch this one on.",
        "/vatRate");

    /// <summary>
    /// The group the saved product sits in. A form that does not send <c>group</c> (the field is hidden until the tree panel lands)
    /// keeps <paramref name="stored"/>; an explicit null takes the product out of every group. A sent id is read through the context,
    /// under row-level security, because the foreign key alone would accept another company's group.
    /// </summary>
    private async Task<Result<ProductGroupId?>> GroupAsync(JsonObject data, ProductGroupId? stored, CancellationToken ct)
    {
        if (!data.TryGetPropertyValue(GroupField, out var node))
        {
            return Result.Success(stored);
        }

        if (node is null)
        {
            return Result.Success<ProductGroupId?>(null);
        }

        if (Text(data, GroupField) is not { } text || !Guid.TryParse(text, out var id))
        {
            return Result.Failure<ProductGroupId?>(Field("catalog.group_not_found", "'group' is not a product group id.", "/group"));
        }

        var groupId = new ProductGroupId(id);
        return await db.ProductGroups.AnyAsync(group => group.Id == groupId, ct)
            ? Result.Success<ProductGroupId?>(groupId)
            : Result.Failure<ProductGroupId?>(Field("catalog.group_not_found", "The product group does not exist.", "/group"));
    }

    /// <summary>
    /// The list query with every <c>group</c> condition widened to the group and its subgroups, so browsing a folder shows what is
    /// below it, and with <c>group</c> taken out of the free-text search, whose text is never a group id. The subtree is read under
    /// row-level security: another company's group widens to nothing and matches no product.
    /// </summary>
    private async Task<RecordQuerySpec> WithSubgroupsAsync(RecordQuerySpec spec, CancellationToken ct)
    {
        var conditions = new List<RecordCondition>(spec.Conditions.Count);
        foreach (var condition in spec.Conditions)
        {
            if (condition.Field != GroupField || condition.Op is not ("eq" or "in"))
            {
                conditions.Add(condition);
                continue;
            }

            var roots = condition.Op == "in"
                ? condition.Value!.AsArray().Select(value => value!.GetValue<string>())
                : [condition.Value!.GetValue<string>()];
            var ids = new HashSet<Guid>();
            foreach (var root in roots)
            {
                if (Guid.TryParse(root, out var rootId))
                {
                    ids.UnionWith(await SubtreeAsync(rootId, ct));
                }
            }

            // No group of this company: a condition no stored id can meet, so the page is empty rather than unfiltered.
            JsonArray values = ids.Count == 0
                ? [JsonValue.Create(Guid.Empty.ToString())]
                : [.. ids.Select(id => (JsonNode)JsonValue.Create(id.ToString())!)];
            conditions.Add(condition with { Op = "in", Value = values });
        }

        var search = spec.Search is { } text
            ? text with { Fields = [.. text.Fields.Where(field => field != GroupField)] }
            : null;
        return spec with { Conditions = conditions, Search = search };
    }

    private async Task<List<Guid>> SubtreeAsync(Guid root, CancellationToken ct) =>
        await db.Database.SqlQuery<Guid>($"""
            WITH RECURSIVE tree(id) AS (
                SELECT id FROM catalog.product_groups WHERE id = {root}
                UNION
                SELECT child.id FROM catalog.product_groups child JOIN tree ON child.parent_id = tree.id
            )
            SELECT id AS "Value" FROM tree
            """).ToListAsync(ct);

    /// <summary>
    /// Saves the product. Two database failures are the caller's to act on: a product code another row already has, and a group deleted
    /// after it was read (product saves do not take the tree lock, so the restricting key is what refuses the stale id).
    /// </summary>
    private async Task<Result<RecordSnapshot>> SaveAsync(Product product, CancellationToken ct)
    {
        try
        {
            await db.SaveChangesAsync(ct);
            return Result.Success(Snapshot(product));
        }
        catch (DbUpdateException exception) when (UniqueCode(exception))
        {
            return Result.Failure<RecordSnapshot>(await CodeTakenAsync(product.Code, ct));
        }
        catch (DbUpdateException exception) when (ProductGroupKeys.Violated(exception, ProductGroupKeys.ProductGroupForeignKey))
        {
            return GroupGone();
        }
        catch (DbUpdateException exception) when (ArticleDoubled(exception))
        {
            return await ArticleTakenAsync(product.Article!, product.Id.Value, ct);
        }
    }

    /// <summary>
    /// Whether a refusal may name another product. The write right does not include the read right, so a caller who only writes is told
    /// that the value is taken, not by which product.
    /// </summary>
    private Task<bool> NamesProductsAsync(CancellationToken ct) =>
        AuthorizationSetup.HasPermissionAsync(access, caller, CatalogPermissions.Read, ct);

    /// <summary>The refusal of a code another product carries; it names that product (decision 174) to who may read it.</summary>
    private async Task<Error> CodeTakenAsync(string code, CancellationToken ct)
    {
        db.ChangeTracker.Clear();
        var holder = await db.Products.AsNoTracking()
            .Where(product => product.Code == code)
            .Select(product => new { product.Id, product.Code, product.Name, product.DeletionMarked })
            .FirstOrDefaultAsync(ct);

        // The holder may have been given another code since the save was refused.
        if (holder is null || !await NamesProductsAsync(ct))
        {
            return Field("catalog.code_taken", $"Another product already carries the code {code}.", "/code");
        }

        var marked = holder.DeletionMarked ? " (marked for deletion)" : string.Empty;
        return Field("catalog.code_taken", $"The product \"{holder.Name}\"{marked} already carries the code {code}.", "/code") with
        {
            Extensions = new Dictionary<string, object?>
            {
                ["holder"] = new ArticleHolder(holder.Id.Value, holder.Code, holder.Name, holder.DeletionMarked),
            },
        };
    }

    /// <summary>The refusal when the company forbids a doubled article and another product carries this one; null otherwise.</summary>
    private async Task<Error?> ArticleRefusalAsync(string? article, Guid? except, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(article) || !await articles.IsUniqueAsync(ct))
        {
            return null;
        }

        var same = await articles.FindSameAsync(article, except, ct);
        return same.Total > 0 ? await ArticleTakenAsync(article, same, ct) : null;
    }

    /// <summary>The database refused the article: another product took it at the same moment. It is named like any other.</summary>
    private async Task<Result<RecordSnapshot>> ArticleTakenAsync(string article, Guid? except, CancellationToken ct)
    {
        db.ChangeTracker.Clear();
        return Result.Failure<RecordSnapshot>(await ArticleTakenAsync(article, await articles.FindSameAsync(article, except, ct), ct));
    }

    private async Task<Error> ArticleTakenAsync(string article, SameArticle same, CancellationToken ct) =>
        await NamesProductsAsync(ct) ? ProductArticles.Taken(article.Trim(), same) : ProductArticles.TakenUnnamed(article.Trim(), same.Total);

    private Result<RecordSnapshot> GroupGone()
    {
        db.ChangeTracker.Clear();
        return Result.Failure<RecordSnapshot>(Field("catalog.group_not_found", "The product group does not exist.", "/group"));
    }

    private static bool UniqueCode(DbUpdateException exception) =>
        exception.InnerException is PostgresException
        {
            SqlState: PostgresErrorCodes.UniqueViolation,
            ConstraintName: UniqueCodeIndex,
        };

    private static bool ArticleDoubled(DbUpdateException exception) =>
        exception.InnerException is PostgresException
        {
            SqlState: PostgresErrorCodes.UniqueViolation,
            ConstraintName: UniqueArticleRule,
        };

    /// <summary>The submitted custom values over the stored ones, so a key of an archived field survives an update.</summary>
    private static string MergeCustom(string storedJson, JsonObject submitted)
    {
        var merged = JsonNode.Parse(storedJson) as JsonObject ?? [];
        foreach (var (key, value) in submitted)
        {
            if (!BaseFields.Contains(key))
            {
                merged[key] = value?.DeepClone();
            }
        }

        return merged.ToJsonString();
    }

    private static RecordSnapshot Snapshot(Product product)
    {
        var data = new JsonObject
        {
            ["code"] = product.Code,
            ["name"] = product.Name,
            ["kind"] = product.Kind == ProductKind.Service ? ProductKinds.Service : ProductKinds.Goods,
            ["unit"] = product.UnitCode,
            ["vatRate"] = product.VatRateCode,
            ["isActive"] = product.IsActive,
        };

        if (product.Article is { } article)
        {
            data["article"] = article;
        }

        if (product.GroupId is { } groupId)
        {
            data["group"] = groupId.Value.ToString();
        }

        foreach (var (key, value) in JsonNode.Parse(product.Custom) as JsonObject ?? [])
        {
            data[key] = value?.DeepClone();
        }

        return new RecordSnapshot(
            product.Id.Value,
            product.Version,
            data,
            product.CreatedAt,
            product.UpdatedAt,
            product.DeletionMarked);
    }

    private static string? Text(JsonObject data, string name) =>
        data[name] is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;

    private static bool Active(JsonObject data) =>
        data["isActive"] is not JsonValue value || !value.TryGetValue<bool>(out var active) || active;

    private static bool? BySeries(JsonObject data) =>
        data[SeriesField] is JsonValue value && value.TryGetValue<bool>(out var marked) ? marked : null;

    /// <summary>Why a product that a file marks "Kept by series" cannot be; the rules are the ones its card follows.</summary>
    private async Task<Error?> SeriesRefusalAsync(JsonObject data, CancellationToken ct)
    {
        if (Kind(data) == ProductKind.Service)
        {
            return ServiceBySeries();
        }

        _seriesOn ??= await series.IsOnAsync(ct);
        return _seriesOn == true
            ? null
            : Field(
                "inventory.characteristics_off",
                "Stock by series is off for the company. Switch it on under Settings > Warehouse settings, or leave this cell empty.",
                $"/{SeriesField}");
    }

    private static Error ServiceBySeries() => Field(
        "catalog.kind_tracks_characteristic",
        "A service has no stock, so it is not kept by series. Write no in this cell, or make the product goods.",
        $"/{SeriesField}");

    /// <summary>A file never changes a product the company has, so a mark that says something else is told and not applied.</summary>
    private static RecordNote? SeriesNote(JsonObject data, bool kept, ProductKind kind)
    {
        if (BySeries(data) is not { } wanted || wanted == kept)
        {
            return null;
        }

        // The card of a service has no such mark, so its row is not sent there.
        if (wanted && kind == ProductKind.Service)
        {
            return new RecordNote(ServiceBySeries(), Refuses: false, []);
        }

        var message = $"The product is {(kept ? "kept" : "not kept")} by series, and a file does not change that. Change it on the product's card.";
        return new RecordNote(Field("catalog.series_mark_unchanged", message, $"/{SeriesField}"), Refuses: false, []);
    }

    private static ProductKind Kind(JsonObject data) =>
        Text(data, "kind") == ProductKinds.Service ? ProductKind.Service : ProductKind.Goods;

    private static Error Field(string code, string message, string field) =>
        new(code, message, new Dictionary<string, IReadOnlyList<string>> { [field] = [message] });

    /// <summary>One row of the product list, as the generic query projects it: the jsonb document plus the row's own metadata.</summary>
    private sealed class ProductRow
    {
        public Guid Id { get; set; }

        public string Data { get; set; } = "{}";

        public int Version { get; set; }

        public DateTimeOffset CreatedAt { get; set; }

        public DateTimeOffset UpdatedAt { get; set; }

        public bool DeletionMarked { get; set; }
    }

    /// <summary>The group column of an export shows the group's name, not its id.</summary>
    public async Task<IReadOnlyDictionary<string, string>?> DisplayNamesAsync(string field, CancellationToken ct) =>
        field == GroupField
            ? await db.ProductGroups.AsNoTracking().ToDictionaryAsync(group => group.Id.Value.ToString(), group => group.Name, StringComparer.Ordinal, ct)
            : null;

    /// <summary>
    /// A row without a unit is counted in pieces, one without a kind is goods, and one without a VAT rate gets the rate the product
    /// form starts with. The rules are the ones a save applies, the domain's own included; a field the row lacks is left to the
    /// import, which also asks for the code: it is how a second load of the same file finds the product.
    /// </summary>
    public async Task<RecordCheck> CheckAsync(JsonObject data, string country, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(data);
        var row = (JsonObject)data.DeepClone();
        row.TryAdd("unit", UnitsOfMeasure.Pieces);
        row.TryAdd("kind", ProductKinds.Goods);

        var problems = new List<Error>();
        if (UnitProblem(row) is { } unitProblem)
        {
            problems.Add(unitProblem);
        }

        if (_checkedRates is not { } reading)
        {
            var profile = await profiles.GetCurrentAsync(ct)
                ?? throw new InvalidOperationException("A product row is checked inside a company.");
            var today = CompanyTime.Today(clock.UtcNow, profile.TimeZone);
            _checkedRates = reading = (today, await RatesAsync(profile, today, ct));
        }

        var (on, rates) = reading;
        if (row.ContainsKey("vatRate"))
        {
            var vatRate = Text(row, "vatRate");
            var rate = rates.FirstOrDefault(candidate => candidate.Code == vatRate);
            if (rate is not { IsEnabled: true })
            {
                problems.Add(rate is null ? VatRateInvalid(vatRate, country, on) : VatRateDisabled(rate.Code));
            }
        }
        else if (rates.FirstOrDefault(rate => rate is { IsEnabled: true, IsDefault: true }) is { } standard)
        {
            row["vatRate"] = standard.Code;
        }
        else
        {
            problems.Add(Field("catalog.vat_rate_no_default", "The company has no default VAT rate; write the rate in the row.", "/vatRate"));
        }

        if (BySeries(row) == true && await SeriesRefusalAsync(row, ct) is { } unkept)
        {
            problems.Add(unkept);
        }

        var draft = Product.Create(
            tenant.Current ?? throw new InvalidOperationException("A product row is checked inside a company."),
            Text(row, "code") ?? string.Empty,
            Text(row, "name") ?? string.Empty,
            Kind(row),
            Text(row, "unit") ?? string.Empty,
            Text(row, "vatRate") ?? string.Empty,
            clock.UtcNow,
            tenant.UserId,
            Text(row, "article"),
            groupId: null);
        if (draft.Error is { Fields: { } fields } refused
            && fields.Keys.All(field => row.ContainsKey(field[1..]) && !problems.Any(problem => problem.Fields?.ContainsKey(field) == true)))
        {
            problems.Add(refused);
        }

        return new RecordCheck(row, problems);
    }

    public Task<RecordFolders> FoldersAsync(IReadOnlyList<string> paths, bool create, CancellationToken ct) =>
        groups.FoldersAsync(paths, create, ct);

    /// <summary>
    /// A product is its code, compared as the unique index does: trimmed, and with letter case kept. A row that would make a new
    /// product is also told that its article is taken or stands on other rows of the file (decision 188): a warning, or a refusal
    /// when the company forbids a doubled article.
    /// </summary>
    public async Task<IReadOnlyList<RecordMatch>> FindExistingAsync(IReadOnlyList<JsonObject> rows, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(rows);
        var codes = rows.Select(row => Text(row, "code")?.Trim() is { Length: > 0 } code ? code : null).ToList();
        string[] wanted = [.. codes.OfType<string>().Distinct(StringComparer.Ordinal)];
        var stored = await db.Products.AsNoTracking()
            .Where(product => wanted.Contains(product.Code))
            .Select(product => new { product.Code, product.Id, product.IsActive, product.DeletionMarked, product.HasCharacteristics, product.Kind })
            .ToDictionaryAsync(product => product.Code, StringComparer.Ordinal, ct);
        var byCode = codes.Select((code, index) => (code, index))
            .Where(row => row.code is not null)
            .ToLookup(row => row.code!, row => row.index, StringComparer.Ordinal);
        var notes = await ArticleNotesAsync(rows, index => codes[index] is { } code && stored.ContainsKey(code), ct);

        return
        [
            .. codes.Select((code, index) =>
            {
                var match = code is null
                    ? RecordMatch.None
                    : new RecordMatch(
                        stored.TryGetValue(code, out var product)
                            ? new ExistingRecord(product.Id.Value, product.IsActive, product.DeletionMarked)
                            : null,
                        null,
                        [.. byCode[code].Where(other => other != index)]);
                if (code is not null && stored.TryGetValue(code, out var held) && SeriesNote(rows[index], held.HasCharacteristics, held.Kind) is { } unchanged)
                {
                    return match with { Notes = [unchanged] };
                }

                return notes.TryGetValue(index, out var said) ? match with { Notes = said } : match;
            }),
        ];
    }

    /// <summary>What to say of the article of each row that would be saved; a row the company already has is left as it is.</summary>
    private async Task<Dictionary<int, IReadOnlyList<RecordNote>>> ArticleNotesAsync(
        IReadOnlyList<JsonObject> rows,
        Func<int, bool> existing,
        CancellationToken ct)
    {
        (int Index, string Article, string Key)[] typed =
        [
            .. rows.Select((row, index) => (index, article: Text(row, "article")?.Trim()))
                .Where(row => row.article is { Length: > 0 } && !existing(row.index))
                .Select(row => (row.index, row.article!, LikePattern.SearchKey(row.article!))),
        ];
        if (typed.Length == 0)
        {
            return [];
        }

        var unique = await articles.IsUniqueAsync(ct);
        string[] keys = [.. typed.Select(row => row.Key).Distinct(StringComparer.Ordinal)];
        // The database counts each article's products and cuts them: a filler article may stand on thousands.
        var groups = await db.Products.AsNoTracking()
            .Where(product => keys.Contains(product.ArticleKey!))
            .GroupBy(product => product.ArticleKey)
            .Select(group => new
            {
                group.Key,
                Total = group.Count(),
                First = group.OrderBy(product => product.Code).Take(ProductArticles.Named).ToList(),
            })
            .ToListAsync(ct);
        var holders = groups.ToDictionary(
            group => group.Key!,
            group => new SameArticle(
                unique,
                group.Total,
                [.. group.First.Select(product => new ArticleHolder(product.Id.Value, product.Code, product.Name, product.DeletionMarked))]),
            StringComparer.Ordinal);
        return ProductArticles.FileNotes(typed, holders, unique);
    }

    /// <summary>The VAT rates the company offers today; the definition knows the field only as text.</summary>
    public async Task<IReadOnlyList<RecordFieldChoice>> ChoicesAsync(string field, CancellationToken ct)
    {
        if (field != "vatRate" || await profiles.GetCurrentAsync(ct) is not { } profile)
        {
            return [];
        }

        var rates = await RatesAsync(profile, CompanyTime.Today(clock.UtcNow, profile.TimeZone), ct);
        return [.. rates.Where(rate => rate.IsEnabled).Select(rate => new RecordFieldChoice(rate.Code, rate.Label, rate.IsDefault))];
    }

    private async Task<IReadOnlyList<VatRateDto>> RatesAsync(TenantProfile profile, DateOnly on, CancellationToken ct) =>
        VatRateSettings.Merge(
            VatRates.For(profile.CountryCode, on),
            await db.VatRateSettings.AsNoTracking().Where(setting => setting.TenantId == profile.TenantId).ToListAsync(ct),
            on,
            await vatStatus.LastNonPayerDayAsync(on, ct),
            profile.TimeZone);
}
