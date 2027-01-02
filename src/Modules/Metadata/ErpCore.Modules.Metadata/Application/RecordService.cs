using System.Text.Json.Nodes;
using ErpCore.Infrastructure.Records;
using ErpCore.Infrastructure.Tenancy;
using ErpCore.Modules.Metadata.Application.Import;
using ErpCore.Modules.Metadata.Contracts;
using ErpCore.Modules.Metadata.Domain;
using ErpCore.SharedKernel;

namespace ErpCore.Modules.Metadata.Application;

/// <summary>
/// Records through their entity's definition. A write validates the submitted values against the generated schema, parses every money
/// value into <see cref="Money"/> (decimal, never a float) and checks every reference exists inside the company; a read returns the
/// fields in force only, while the stored document keeps the keys of archived and rolled-back fields. An update replaces the active
/// fields, keeps the rest, and loses to a concurrent writer with <c>metadata.record_stale</c>.
///
/// An entity whose base definition names a module in <c>source.module</c> is stored by that module: validation happens here, then the
/// call is delegated to the one <see cref="IRecordProvider"/> registered for the entity, and the module's own permission decides who
/// may read or write it.
/// </summary>
internal sealed class RecordService(
    IRecordStore store,
    RecordSchemas schemas,
    IClock clock,
    ITenantContext tenant,
    IEnumerable<IRecordProvider> providers)
{
    private static readonly Error TenantError =
        new("metadata.tenant_required", "Records are written inside a company.");

    private static readonly Error StaleError =
        new("metadata.record_stale", "The record changed since it was loaded; reload and save again.");

    private readonly IRecordProvider[] _providers = [.. providers];

    /// <param name="addOnly">The caller holds the entity's add right and not its write right.</param>
    /// <param name="file">The profile of the file the record comes from: its row may carry fields the record API does not take.</param>
    public async Task<Result<RecordView>> CreateAsync(
        string entity,
        JsonObject data,
        CancellationToken cancellationToken,
        bool addOnly = false,
        ImportProfile? file = null)
    {
        var schema = file is null
            ? await schemas.GetAsync(entity, cancellationToken)
            : await schemas.GetForImportAsync(file, cancellationToken);
        if (schema.IsFailure)
        {
            return Result.Failure<RecordView>(schema.Error!);
        }

        if (tenant.Current is not { } tenantId)
        {
            return Result.Failure<RecordView>(TenantError);
        }

        if (await ValidateAsync(schema.Value, data, cancellationToken) is { } invalid)
        {
            return Result.Failure<RecordView>(invalid);
        }

        if (Provider(entity) is { } provider)
        {
            var personal = PersonalFields(schema.Value.Definition);
            var created = addOnly
                ? await provider.AddAsync(data, personal, cancellationToken)
                : await provider.CreateAsync(data, personal, cancellationToken);
            return created.IsSuccess
                ? Result.Success(View(created.Value, schema.Value.Definition))
                : Result.Failure<RecordView>(created.Error!);
        }

        var record = new Record(tenantId, entity, data.ToJsonString(), clock.UtcNow, tenant.UserId)
        {
            PersonalFieldNames = PersonalFields(schema.Value.Definition),
        };

        store.Add(record);
        if (!await store.SaveAsync(cancellationToken))
        {
            return Result.Failure<RecordView>(StaleError);
        }

        return Result.Success(View(record, schema.Value.Definition));
    }

    public async Task<Result<RecordView>> UpdateAsync(
        string entity,
        Guid id,
        int version,
        JsonObject data,
        CancellationToken cancellationToken)
    {
        var schema = await schemas.GetAsync(entity, cancellationToken);
        if (schema.IsFailure)
        {
            return Result.Failure<RecordView>(schema.Error!);
        }

        if (tenant.Current is null)
        {
            return Result.Failure<RecordView>(TenantError);
        }

        if (await ValidateAsync(schema.Value, data, cancellationToken) is { } invalid)
        {
            return Result.Failure<RecordView>(invalid);
        }

        if (Provider(entity) is { } provider)
        {
            var updated = await provider.UpdateAsync(
                id,
                version,
                data,
                PersonalFields(schema.Value.Definition),
                cancellationToken);
            return updated.IsSuccess
                ? Result.Success(View(updated.Value, schema.Value.Definition))
                : Result.Failure<RecordView>(updated.Error!);
        }

        var record = await store.FindAsync(entity, id, cancellationToken);
        if (record is null)
        {
            return Result.Failure<RecordView>(NotFound(entity, id));
        }

        if (record.Version != version)
        {
            return Result.Failure<RecordView>(StaleError);
        }

        // Set before the save: the audit interceptor asks the entity which stored values are personal.
        record.PersonalFieldNames = PersonalFields(schema.Value.Definition);
        record.Update(
            Merge(record.Data, data, schema.Value.Definition).ToJsonString(),
            clock.UtcNow,
            tenant.UserId);

        if (!await store.SaveAsync(cancellationToken))
        {
            return Result.Failure<RecordView>(StaleError);
        }

        return Result.Success(View(record, schema.Value.Definition));
    }

    public async Task<Result<RecordView>> GetAsync(string entity, Guid id, CancellationToken cancellationToken)
    {
        var schema = await schemas.GetAsync(entity, cancellationToken);
        if (schema.IsFailure)
        {
            return Result.Failure<RecordView>(schema.Error!);
        }

        if (Provider(entity) is { } provider)
        {
            var snapshot = await provider.GetAsync(id, cancellationToken);
            return snapshot is null
                ? Result.Failure<RecordView>(NotFound(entity, id))
                : Result.Success(View(snapshot, schema.Value.Definition));
        }

        var record = await store.FindAsync(entity, id, cancellationToken);
        return record is null
            ? Result.Failure<RecordView>(NotFound(entity, id))
            : Result.Success(View(record, schema.Value.Definition));
    }

    /// <summary>
    /// One page of records: the query is checked against the definition before a statement is built from it. <paramref name="q"/>
    /// searches the definition's filterable string and text fields that are in force.
    /// </summary>
    public async Task<Result<RecordList>> ListAsync(
        string entity,
        string? where,
        string? sort,
        int? limit,
        string? cursor,
        CancellationToken cancellationToken,
        string? q = null,
        int maxLimit = RecordFilter.MaxLimit)
    {
        var schema = await schemas.GetAsync(entity, cancellationToken);
        if (schema.IsFailure)
        {
            return Result.Failure<RecordList>(schema.Error!);
        }

        var parsed = RecordFilter.Parse(schema.Value.Definition, where, sort, limit, cursor, maxLimit);
        if (parsed.IsFailure)
        {
            return Result.Failure<RecordList>(parsed.Error!);
        }

        var spec = parsed.Value;
        if (!string.IsNullOrWhiteSpace(q))
        {
            var text = q.Trim();
            if (text.Length > 200)
            {
                return Result.Failure<RecordList>(new Error(
                    "metadata.query_invalid",
                    "The search text is at most 200 characters.",
                    new Dictionary<string, IReadOnlyList<string>> { ["q"] = ["The search text is at most 200 characters."] }));
            }

            // PostgreSQL text cannot hold U+0000, and no control character belongs in a search box (as in the global search).
            if (text.Any(char.IsControl))
            {
                return Result.Failure<RecordList>(new Error(
                    "metadata.query_invalid",
                    "The search text cannot hold control characters.",
                    new Dictionary<string, IReadOnlyList<string>> { ["q"] = ["The search text cannot hold control characters."] }));
            }

            spec = spec with { Search = new RecordSearch(text, SearchableFields(schema.Value.Definition)) };
        }

        // One row more than asked for is how "is there another page" costs nothing extra.
        IReadOnlyList<RecordSnapshot> rows = Provider(entity) is { } provider
            ? await provider.QueryAsync(
                spec,
                FieldTypes(schema.Value.Definition),
                spec.Limit + 1,
                cancellationToken)
            : [.. (await store.QueryAsync(entity, spec, schema.Value.Definition, spec.Limit + 1, cancellationToken)).Select(Snapshot)];

        var items = rows.Take(spec.Limit)
            .Select(row => View(row, schema.Value.Definition))
            .ToList();

        string? next = null;
        if (rows.Count > spec.Limit)
        {
            var last = rows[spec.Limit - 1];
            next = RecordCursorCodec.Encode(SortValue(last.Data, spec), last.Id);
        }

        return Result.Success(new RecordList(items, next));
    }

    /// <summary>
    /// The fields in force of an entity, in the definition's order, with their type and English label: the columns of a record export.
    /// </summary>
    public async Task<Result<IReadOnlyList<RecordField>>> FieldsAsync(string entity, CancellationToken cancellationToken)
    {
        var schema = await schemas.GetAsync(entity, cancellationToken);
        if (schema.IsFailure)
        {
            return Result.Failure<IReadOnlyList<RecordField>>(schema.Error!);
        }

        IReadOnlyList<RecordField> fields =
        [
            .. (schema.Value.Definition["fields"]?.AsArray().OfType<JsonObject>() ?? [])
                .Where(field => field["archived"]?.GetValue<bool>() != true)
                .Select(field =>
                {
                    var name = field["name"]!.GetValue<string>();
                    var label = (field["label"] as JsonObject)?["en"] is JsonValue english
                        && english.TryGetValue<string>(out var text)
                            ? text
                            : null;
                    var precision = field["precision"] is JsonValue declared && declared.TryGetValue<int>(out var digits) ? digits : (int?)null;
                    return new RecordField(name, field["type"]?.GetValue<string>() ?? "string", label ?? name, precision);
                }),
        ];
        return Result.Success(fields);
    }

    /// <summary>
    /// For each of <paramref name="fields"/> whose stored value is an internal id, the names an export writes instead. An
    /// entity kept in <c>metadata.records</c>, and any field its provider does not name, is left out.
    /// </summary>
    public async Task<IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>>> DisplayNamesAsync(
        string entity,
        IEnumerable<string> fields,
        CancellationToken ct)
    {
        var names = new Dictionary<string, IReadOnlyDictionary<string, string>>(StringComparer.Ordinal);
        if (Provider(entity) is not { } provider)
        {
            return names;
        }

        foreach (var field in fields)
        {
            if (await provider.DisplayNamesAsync(field, ct) is { } map)
            {
                names[field] = map;
            }
        }

        return names;
    }

    /// <summary>
    /// The permission that authorizes an operation on the entity: the module's own permission when the entity is bound to one, the
    /// metadata record permission otherwise. An unknown entity answers with the metadata permission, so its not-found result does not
    /// turn into a 403 first.
    /// </summary>
    public string PermissionFor(string entity, bool write) =>
        Provider(entity) is { } provider
            ? (write ? provider.WritePermission : provider.ReadPermission)
            : (write ? MetadataPermissions.RecordsWrite : MetadataPermissions.RecordsRead);

    /// <summary>The narrower right that only adds a record of the entity, or null when it has none.</summary>
    public string? AddPermissionFor(string entity) => Provider(entity)?.AddPermission;

    /// <summary>
    /// The provider that stores a bound entity, or null for an entity kept in <c>metadata.records</c>. A bound entity with zero or two
    /// providers is a build bug, not a tenant error, so it throws.
    /// </summary>
    internal IRecordProvider? Provider(string entity)
    {
        var module = BaseDefinitions.Find(entity)?.Node["source"]?["module"]?.GetValue<string>();
        if (module is null)
        {
            return null;
        }

        var serving = _providers.Where(provider => string.Equals(provider.Entity, entity, StringComparison.Ordinal)).ToList();
        return serving.Count == 1
            ? serving[0]
            : throw new InvalidOperationException($"Entity '{entity}' is bound to '{module}' but {serving.Count} record providers serve it.");
    }

    /// <summary>
    /// Writes the company's code rule into <paramref name="definition"/>, a copy the caller owns: with the rule on <c>code</c> may be left
    /// out and carries <c>autoCode</c>, with the rule off it is required. The cached definition and the schema a save is checked against
    /// know nothing of the rule; the module itself refuses an empty code it does not fill. False when the entity has no rule.
    /// </summary>
    public async Task<bool> ApplyCodeRuleAsync(string entity, JsonObject definition, CancellationToken cancellationToken)
    {
        if (Provider(entity) is not { } provider || await provider.CodeRuleAsync(cancellationToken) is not { } rule)
        {
            return false;
        }

        var code = definition["fields"]!.AsArray().OfType<JsonObject>().Single(field => field["name"]!.GetValue<string>() == "code");
        code["required"] = !rule.Enabled;
        if (rule.Enabled)
        {
            code["autoCode"] = true;
        }

        return true;
    }

    /// <summary>Schema, money and reference checks, in that order: each message names the field the caller has to fix.</summary>
    internal async Task<Error?> ValidateAsync(RecordSchema schema, JsonObject data, CancellationToken cancellationToken)
    {
        if (RecordSchemaBuilder.Problems(schema.Schema, schema.Definition, data) is { } problems)
        {
            return new Error(
                "metadata.record_invalid",
                problems.Description,
                problems.Fields,
                new Dictionary<string, object?> { ["fieldRules"] = FieldRule.Wire(problems.Rules) });
        }

        foreach (var field in schema.Definition["fields"]?.AsArray().OfType<JsonObject>() ?? [])
        {
            var name = field["name"]!.GetValue<string>();
            if (!data.TryGetPropertyValue(name, out var value) || value is null)
            {
                continue;
            }

            var problem = field["type"]?.GetValue<string>() switch
            {
                "money" => MoneyProblem(name, value),
                "reference" => await ReferenceProblemAsync(field, name, value, cancellationToken),
                _ => null,
            };

            if (problem is not null)
            {
                return problem;
            }
        }

        return null;
    }

    private static Error? MoneyProblem(string name, JsonNode value)
    {
        var amount = value["amount"]?.GetValue<string>();
        var currency = value["currency"]?.GetValue<string>();
        if (!DecimalText.TryParseAmount(amount, out var parsed) || currency is null)
        {
            return FieldProblem(name, $"'{name}' is not a money value the API can carry.", "money_invalid");
        }

        try
        {
            _ = new Money(parsed, new Currency(currency));
            return null;
        }
        catch (ArgumentException)
        {
            return FieldProblem(name, $"'{name}' has an invalid currency: '{currency}'.", "currency_invalid");
        }
    }

    private async Task<Error?> ReferenceProblemAsync(
        JsonObject field,
        string name,
        JsonNode value,
        CancellationToken cancellationToken)
    {
        var target = field["reference"]?.GetValue<string>();
        if (target is null || !Guid.TryParse(value.GetValue<string>(), out var id))
        {
            return FieldProblem(name, $"'{name}' is not a reference id.", "reference_invalid");
        }

        var exists = Provider(target) is { } provider
            ? await provider.ExistsAsync(id, cancellationToken)
            : await store.ExistsAsync(target, id, cancellationToken);

        return exists
            ? null
            : new Error(
                "metadata.reference_not_found",
                $"'{name}' points at a {target} that does not exist: {id}.",
                new Dictionary<string, IReadOnlyList<string>> { [$"/{name}"] = [$"'{name}' points at a {target} that does not exist."] });
    }

    /// <summary>A failure that belongs to one input: the form puts the message beside that field.</summary>
    private static Error FieldProblem(string name, string message, string rule) =>
        new(
            "metadata.record_invalid",
            message,
            new Dictionary<string, IReadOnlyList<string>> { [$"/{name}"] = [message] },
            new Dictionary<string, object?>
            {
                ["fieldRules"] = FieldRule.Wire(
                    new Dictionary<string, IReadOnlyList<FieldRule>> { [$"/{name}"] = [new FieldRule(rule)] }),
            });

    /// <summary>The submitted active fields, plus every stored key the definition no longer holds (archived or rolled back).</summary>
    private static JsonObject Merge(string storedJson, JsonObject submitted, JsonObject definition)
    {
        var merged = (JsonObject)submitted.DeepClone();
        var active = ActiveFields(definition);
        if (JsonNode.Parse(storedJson) is JsonObject stored)
        {
            foreach (var (key, value) in stored)
            {
                if (!active.Contains(key))
                {
                    merged[key] = value?.DeepClone();
                }
            }
        }

        return merged;
    }

    /// <summary>A stored row as the generic API presents it: the active fields, its version and its timestamps.</summary>
    private static RecordSnapshot Snapshot(Record record) =>
        new(
            record.Id.Value,
            record.Version,
            JsonNode.Parse(record.Data) as JsonObject ?? [],
            record.CreatedAt,
            record.UpdatedAt);

    private static RecordView View(Record record, JsonObject definition) => View(Snapshot(record), definition);

    private static RecordView View(RecordSnapshot snapshot, JsonObject definition)
    {
        var active = ActiveFields(definition);
        var data = new JsonObject();
        foreach (var (key, value) in snapshot.Data)
        {
            if (active.Contains(key))
            {
                data[key] = value?.DeepClone();
            }
        }

        return new RecordView(
            snapshot.Id,
            snapshot.Version,
            data,
            snapshot.CreatedAt,
            snapshot.UpdatedAt,
            snapshot.MarkedForDeletion);
    }

    /// <summary>The sort key of one row as the query's own expression sees it: the amount for money, the text otherwise.</summary>
    private static string? SortValue(JsonObject data, RecordQuerySpec spec)
    {
        if (spec.SortField is not { } field || !data.TryGetPropertyValue(field, out var value) || value is null)
        {
            return null;
        }

        return value switch
        {
            JsonObject money => $"{money["currency"]?.GetValue<string>()}|{money["amount"]?.GetValue<string>()}",
            JsonValue text when text.TryGetValue<string>(out var stored) => stored,
            _ => value.ToJsonString(),
        };
    }

    private static Dictionary<string, string> FieldTypes(JsonObject definition) =>
        definition["fields"]!.AsArray().OfType<JsonObject>()
            .ToDictionary(
                field => field["name"]!.GetValue<string>(),
                field => field["type"]!.GetValue<string>(),
                StringComparer.Ordinal);

    /// <summary>The fields a free-text search reads: the filterable string and text fields that are not archived.</summary>
    private static List<string> SearchableFields(JsonObject definition) =>
        [
            .. (definition["fields"]?.AsArray().OfType<JsonObject>() ?? [])
                .Where(field => field["archived"]?.GetValue<bool>() != true
                    && field["filterable"]?.GetValue<bool>() == true
                    && field["type"]?.GetValue<string>() is "string" or "text")
                .Select(field => field["name"]!.GetValue<string>()),
        ];

    private static HashSet<string> ActiveFields(JsonObject definition) =>
        new(
            (definition["fields"]?.AsArray().OfType<JsonObject>() ?? [])
            .Where(field => field["archived"]?.GetValue<bool>() != true)
            .Select(field => field["name"]!.GetValue<string>()),
            StringComparer.Ordinal);

    private static IReadOnlyCollection<string> PersonalFields(JsonObject definition) =>
        [
            .. (definition["fields"]?.AsArray().OfType<JsonObject>() ?? [])
                .Where(field => field["personal"]?.GetValue<bool>() == true)
                .Select(field => field["name"]!.GetValue<string>()),
        ];

    private static Error NotFound(string entity, Guid id) =>
        new("metadata.record_not_found", $"No {entity} record has the id {id}.");
}
