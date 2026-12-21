using System.Text.Json.Nodes;
using ErpCore.Infrastructure.Records;
using ErpCore.Infrastructure.Tenancy;
using ErpCore.Modules.Catalog.Contracts;
using ErpCore.Modules.Catalog.Domain;
using ErpCore.Modules.Identity.Contracts;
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
    ITenantProfileQuery profiles) : IRecordProvider
{
    /// <summary>The base fields the definition owns; every other submitted key is a company's custom value.</summary>
    private static readonly HashSet<string> BaseFields =
        new(["code", "article", "group", "name", "kind", "unit", "vatRate", "isActive"], StringComparer.Ordinal);

    /// <summary>The product's group. The list filter on it reads the group and every subgroup below it.</summary>
    private const string GroupField = "group";

    private const string UniqueCodeIndex = "ux_products_tenant_code";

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
        const string Source = """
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
                   version, created_at, updated_at, deletion_marked
              FROM catalog.products
            """;

        spec = await WithSubgroupsAsync(spec, ct);
        var (sql, parameters) = RecordSql.Build(Source, [], spec, fieldTypes, take);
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

        // isActive in the create data is ignored: the web form sends an unchecked box as false, and a new product is always active.
        // Deactivating is an edit (Update).
        var created = Product.Create(
            tenantId,
            Text(data, "code") ?? string.Empty,
            Text(data, "name") ?? string.Empty,
            Kind(data),
            Text(data, "unit") ?? string.Empty,
            Text(data, "vatRate") ?? string.Empty,
            clock.UtcNow,
            tenant.UserId,
            Text(data, "article"),
            group.Value);

        if (created.IsFailure)
        {
            return Result.Failure<RecordSnapshot>(created.Error!);
        }

        var product = created.Value;
        product.SetCustom(MergeCustom("{}", data));
        db.Products.Add(product);
        return await SaveAsync(product, ct);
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

        var updated = product.Update(
            Text(data, "code") ?? string.Empty,
            Text(data, "name") ?? string.Empty,
            Kind(data),
            Text(data, "unit") ?? string.Empty,
            Text(data, "vatRate") ?? string.Empty,
            Active(data),
            clock.UtcNow,
            tenant.UserId,
            Text(data, "article"),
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
        var unit = Text(data, "unit");
        if (unit is null || !UnitsOfMeasure.Contains(unit))
        {
            return Field("catalog.unit_invalid", $"'{unit}' is not a unit of measure the catalog knows.", "/unit");
        }

        var vatRate = Text(data, "vatRate");
        var profile = await profiles.GetCurrentAsync(ct);
        if (profile is null)
        {
            return new Error("catalog.tenant_required", "A product is created inside a company.");
        }

        var on = DateOnly.FromDateTime(clock.UtcNow.UtcDateTime);
        if (vatRate is null || VatRates.Find(profile.CountryCode, vatRate, on) is null)
        {
            return Field(
                "catalog.vat_rate_invalid",
                $"'{vatRate}' is not a VAT rate of {profile.CountryCode} on {on:yyyy-MM-dd}.",
                "/vatRate");
        }

        if (string.Equals(vatRate, storedVatRate, StringComparison.Ordinal))
        {
            return null;
        }

        var switchedOff = await db.VatRateSettings.AnyAsync(
            setting => setting.TenantId == profile.TenantId && setting.RateCode == vatRate && !setting.IsEnabled,
            ct);
        return switchedOff
            ? Field(
                "catalog.vat_rate_disabled",
                $"The company does not offer VAT rate {vatRate}; choose a rate it offers or switch this one on.",
                "/vatRate")
            : null;
    }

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
            db.ChangeTracker.Clear();
            var message = $"Another product already carries the code {product.Code}.";
            return Result.Failure<RecordSnapshot>(Field("catalog.code_taken", message, "/code"));
        }
        catch (DbUpdateException exception) when (ProductGroupKeys.Violated(exception, ProductGroupKeys.ProductGroupForeignKey))
        {
            db.ChangeTracker.Clear();
            return Result.Failure<RecordSnapshot>(Field("catalog.group_not_found", "The product group does not exist.", "/group"));
        }
    }

    private static bool UniqueCode(DbUpdateException exception) =>
        exception.InnerException is PostgresException
        {
            SqlState: PostgresErrorCodes.UniqueViolation,
            ConstraintName: UniqueCodeIndex,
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
}
