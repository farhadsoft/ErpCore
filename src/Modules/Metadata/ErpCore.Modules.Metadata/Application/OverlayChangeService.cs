using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using ErpCore.Infrastructure.Records;
using ErpCore.Infrastructure.Tenancy;
using ErpCore.SharedKernel;
using Json.Patch;
using Microsoft.Extensions.Options;

namespace ErpCore.Modules.Metadata.Application;

/// <summary>
/// The one pipeline every definition change goes through: resolve the entity, check the caller is editing the version that is
/// still active, refuse a patch that reaches outside the overlay, apply it, validate the result against the overlay schema, apply
/// the limits, check field permanence and that no record holds a removed option, merge over the base definition and validate the
/// definition a company would get. A preview stops after the merge; an apply appends the overlay as the next version and activates it.
/// </summary>
internal sealed class OverlayChangeService(
    IOverlayStore store,
    MetadataValidator validator,
    ITenantContext tenant,
    IClock clock,
    IOptions<MetadataLimits> options,
    IRecordStore records,
    IEnumerable<IRecordProvider> providers)
{
    private static readonly Error StaleError =
        new("metadata.overlay_stale", "The definition changed since it was loaded; reload and apply the change again.");

    private static readonly Error TenantError =
        new("metadata.tenant_required", "Metadata is changed inside a company.");

    private MetadataLimits Limits => options.Value;

    /// <summary>What the patch would produce, without writing anything.</summary>
    public async Task<Result<OverlayPreview>> PreviewAsync(
        string entity,
        int baseVersion,
        JsonPatch patch,
        CancellationToken cancellationToken)
    {
        var known = RequireKnownEntity(entity);
        if (known is not null)
        {
            return Result.Failure<OverlayPreview>(known);
        }

        if (tenant.Current is not { } tenantId)
        {
            return Result.Failure<OverlayPreview>(TenantError);
        }

        var snapshot = await store.ReadAsync(entity, cancellationToken);
        if (Stale(snapshot, baseVersion) is { } stale)
        {
            return Result.Failure<OverlayPreview>(stale);
        }

        var prepared = await PrepareAsync(entity, tenantId, snapshot, patch, cancellationToken);
        if (prepared.IsFailure)
        {
            return Result.Failure<OverlayPreview>(prepared.Error!);
        }

        // The diff is the change under review: today's overlay against the one the patch produced. The merged definition it
        // leads to travels separately in Effective, so the diff never restates the base fields.
        var before = JsonNode.Parse(snapshot.Document) ?? new JsonObject();
        var diff = before.CreatePatch(prepared.Value.Overlay);
        return Result.Success(new OverlayPreview(prepared.Value.Merged, JsonSerializer.SerializeToNode(diff)!));
    }

    /// <summary>Appends the patched overlay as the next version and activates it; returns the version number.</summary>
    public async Task<Result<int>> ApplyAsync(
        string entity,
        int baseVersion,
        JsonPatch patch,
        CancellationToken cancellationToken)
    {
        var known = RequireKnownEntity(entity);
        if (known is not null)
        {
            return Result.Failure<int>(known);
        }

        if (tenant.Current is not { } tenantId)
        {
            return Result.Failure<int>(TenantError);
        }

        var snapshot = await store.LockAsync(entity, cancellationToken);
        try
        {
            if (Stale(snapshot, baseVersion) is { } stale)
            {
                await store.RollbackAsync(cancellationToken);
                return Result.Failure<int>(stale);
            }

            var prepared = await PrepareAsync(entity, tenantId, snapshot, patch, cancellationToken);
            if (prepared.IsFailure)
            {
                await store.RollbackAsync(cancellationToken);
                return Result.Failure<int>(prepared.Error!);
            }

            var outcome = await store.AppendAsync(
                entity,
                prepared.Value.Overlay.ToJsonString(),
                clock.UtcNow,
                tenant.UserId,
                cancellationToken);
            if (outcome.Stale)
            {
                await store.RollbackAsync(cancellationToken);
                return Result.Failure<int>(StaleError);
            }

            await store.CommitAsync(cancellationToken);
            return Result.Success(outcome.Version);
        }
        catch
        {
            await store.RollbackAsync(cancellationToken);
            throw;
        }
    }

    /// <summary>Activates an earlier version (or <c>0</c>, the base definition). Nothing is deleted or rewritten.</summary>
    public async Task<Result<int>> RollbackAsync(
        string entity,
        int baseVersion,
        int toVersion,
        CancellationToken cancellationToken)
    {
        var known = RequireKnownEntity(entity);
        if (known is not null)
        {
            return Result.Failure<int>(known);
        }

        if (tenant.Current is null)
        {
            return Result.Failure<int>(TenantError);
        }

        var snapshot = await store.LockAsync(entity, cancellationToken);
        try
        {
            if (Stale(snapshot, baseVersion) is { } stale)
            {
                await store.RollbackAsync(cancellationToken);
                return Result.Failure<int>(stale);
            }

            var versions = await store.VersionsAsync(entity, cancellationToken);
            if (toVersion < 0 || (toVersion > 0 && versions.Versions.All(row => row.Version != toVersion)))
            {
                await store.RollbackAsync(cancellationToken);
                return Result.Failure<int>(new Error(
                    "metadata.version_not_found",
                    $"Version {toVersion} was never written for '{entity}'."));
            }

            // Going back is a change like any other: the version returned to may lack an option records have taken since.
            var documents = await store.DocumentsAsync(entity, cancellationToken);
            var target = toVersion == 0 ? "{}" : documents[versions.Versions.Count(row => row.Version < toVersion)];
            if (await OptionsInUseAsync(entity, Overlay(target), Overlay(snapshot.Document), documents, cancellationToken)
                is { } held)
            {
                await store.RollbackAsync(cancellationToken);
                return Result.Failure<int>(held);
            }

            var outcome = await store.ActivateAsync(entity, toVersion, clock.UtcNow, cancellationToken);
            if (outcome.Stale)
            {
                await store.RollbackAsync(cancellationToken);
                return Result.Failure<int>(StaleError);
            }

            await store.CommitAsync(cancellationToken);
            return Result.Success(outcome.Version);
        }
        catch
        {
            await store.RollbackAsync(cancellationToken);
            throw;
        }
    }

    /// <summary>The active overlay document, as the Studio edits it.</summary>
    public async Task<Result<OverlayView>> OverlayAsync(string entity, CancellationToken cancellationToken)
    {
        var known = RequireKnownEntity(entity);
        if (known is not null)
        {
            return Result.Failure<OverlayView>(known);
        }

        var snapshot = await store.ReadAsync(entity, cancellationToken);
        return Result.Success(new OverlayView(
            snapshot.ActiveVersion,
            (JsonObject)(JsonNode.Parse(snapshot.Document) ?? new JsonObject())));
    }

    public async Task<Result<OverlayVersions>> VersionsAsync(string entity, CancellationToken cancellationToken)
    {
        var known = RequireKnownEntity(entity);
        return known is not null
            ? Result.Failure<OverlayVersions>(known)
            : Result.Success(await store.VersionsAsync(entity, cancellationToken));
    }

    /// <summary>Steps 3 to 9 of the pipeline, shared by preview and apply.</summary>
    private async Task<Result<PreparedOverlay>> PrepareAsync(
        string entity,
        TenantId tenantId,
        OverlaySnapshot snapshot,
        JsonPatch patch,
        CancellationToken cancellationToken)
    {
        var operations = JsonSerializer.SerializeToNode(patch);
        var guarded = PatchGuard.Check(operations);
        if (guarded.IsFailure)
        {
            return Result.Failure<PreparedOverlay>(guarded.Error!);
        }

        var current = (JsonObject)(JsonNode.Parse(snapshot.Document) ?? new JsonObject());

        // A first change targets an empty overlay, and JSON Patch cannot add into a member that is not there yet. The two containers
        // a patch reaches into are always present; empty ones are dropped again before the document is stored.
        current["baseFields"] ??= new JsonObject();
        current["customFields"] ??= new JsonArray();
        OpenBaseFields((JsonObject)current["baseFields"]!, operations);

        var applied = patch.Apply(current);
        if (!applied.IsSuccess)
        {
            return Result.Failure<PreparedOverlay>(new Error(
                "metadata.patch_failed",
                applied.Error ?? "The patch could not be applied to the active overlay."));
        }

        if (applied.Result is not JsonObject overlay)
        {
            return Result.Failure<PreparedOverlay>(new Error(
                "metadata.patch_failed",
                "The patch replaced the overlay with something that is not a JSON object."));
        }

        Prune(overlay);

        var valid = validator.ValidateOverlay(overlay);
        if (valid.IsFailure)
        {
            return Result.Failure<PreparedOverlay>(valid.Error!);
        }

        if (await LimitAsync(entity, overlay, snapshot, cancellationToken) is { } exceeded)
        {
            return Result.Failure<PreparedOverlay>(exceeded);
        }

        var baseDefinition = BaseDefinitions.Find(entity);
        var documents = await store.DocumentsAsync(entity, cancellationToken);
        var active = Overlay(snapshot.Document);
        if (Semantics(overlay, active, baseDefinition, OverlayHistory.From(documents)) is { } refused)
        {
            return Result.Failure<PreparedOverlay>(refused);
        }

        if (await OptionsInUseAsync(entity, overlay, active, documents, cancellationToken) is { } used)
        {
            return Result.Failure<PreparedOverlay>(used);
        }

        var merged = OverlayMerger.Merge(baseDefinition?.Copy(), overlay, entity);
        var validated = validator.Validate(merged);
        return validated.IsSuccess
            ? Result.Success(new PreparedOverlay(overlay, merged))
            : Result.Failure<PreparedOverlay>(validated.Error!);
    }

    private async Task<Error?> LimitAsync(
        string entity,
        JsonObject overlay,
        OverlaySnapshot snapshot,
        CancellationToken cancellationToken)
    {
        var fields = overlay["customFields"] as JsonArray;
        if (fields is not null && fields.Count > Limits.MaxCustomFieldsPerEntity)
        {
            return new Error(
                "metadata.limit_exceeded",
                $"An entity may hold at most {Limits.MaxCustomFieldsPerEntity} custom fields; this overlay has {fields.Count}.");
        }

        var bytes = Encoding.UTF8.GetByteCount(overlay.ToJsonString());
        if (bytes > Limits.MaxOverlayBytes)
        {
            return new Error(
                "metadata.limit_exceeded",
                $"An overlay may be at most {Limits.MaxOverlayBytes} bytes; this one is {bytes}.");
        }

        // Only a company's own entity counts against the entity limit, and only while its first version is being written.
        if (!EntityNames.IsCustom(entity) || snapshot.Exists)
        {
            return null;
        }

        var custom = await store.ActiveCustomEntitiesAsync(cancellationToken);
        var others = custom.Count(name => !string.Equals(name, entity, StringComparison.Ordinal));
        return others + 1 > Limits.MaxCustomEntitiesPerTenant
            ? new Error(
                "metadata.limit_exceeded",
                $"A company may have at most {Limits.MaxCustomEntitiesPerTenant} of its own entities; this one would be {others + 1}.")
            : null;
    }

    /// <summary>
    /// Field permanence. A custom field's name is a key records already store values under: it may come back with the same type or
    /// a wider one, and it may never stop being personal data. Both are read from every version ever written, not just the active
    /// one, because a rollback does not take the stored values away.
    /// </summary>
    private static Error? Semantics(
        JsonObject overlay,
        JsonObject activeOverlay,
        BaseDefinition? baseDefinition,
        IReadOnlyDictionary<string, FieldHistory> history)
    {
        if (overlay["baseFields"] is JsonObject baseFields && baseFields.Count > 0)
        {
            HashSet<string> known = baseDefinition is null
                ? []
                : baseDefinition.Node["fields"]!.AsArray()
                    .OfType<JsonObject>()
                    .Select(field => field["name"]!.GetValue<string>())
                    .ToHashSet(StringComparer.Ordinal);

            foreach (var (name, _) in baseFields)
            {
                if (!known.Contains(name))
                {
                    return new Error(
                        "metadata.unknown_base_field",
                        $"'{name}' is not a field of the base definition of '{baseDefinition?.Name ?? "this entity"}'.");
                }
            }
        }

        if (overlay["customFields"] is not JsonArray customFields)
        {
            return null;
        }

        var active = Declared(customFields: activeOverlay["customFields"] as JsonArray);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var field in customFields.OfType<JsonObject>())
        {
            var name = field["name"]?.GetValue<string>();
            var type = field["type"]?.GetValue<string>();
            if (name is null || type is null)
            {
                // The overlay schema already refused a field without a name or type.
                continue;
            }

            if (!seen.Add(name))
            {
                return new Error(
                    "metadata.duplicate_field",
                    $"The custom field '{name}' is declared twice.",
                    Extensions: Refused(name));
            }

            if (!history.TryGetValue(name, out var declared))
            {
                continue;
            }

            if (active.TryGetValue(name, out var current))
            {
                // The field is in use right now: changing its type would reinterpret the values stored under it.
                if (!Widening(current, type))
                {
                    return new Error(
                        "metadata.type_change_refused",
                        $"'{name}' is '{current}' and records may hold values of that type; '{type}' is not a widening of it.");
                }
            }
            else if (!Widening(declared.Type, type))
            {
                // The name is coming back from an archived or rolled-back version: same rule, its own message.
                return new Error(
                    "metadata.field_name_reused",
                    $"'{name}' was declared as '{declared.Type}' earlier and records may hold values under that name; " +
                    $"{type} is not a widening of it.",
                    Extensions: Refused(name, type, declared.Type));
            }

            var personal = field["personal"] is JsonValue value && value.TryGetValue<bool>(out var flag) && flag;
            if (declared.Personal && !personal)
            {
                return new Error(
                    "metadata.personal_downgrade_refused",
                    $"'{name}' was declared as personal data; it stays personal, so the audit trail keeps blanking it out.",
                    Extensions: Refused(name));
            }
        }

        return null;
    }

    /// <summary>
    /// A record stores an option's value, so an option records hold stays: without it the value would name nothing and the record
    /// could not be saved again. Options may be added, relabelled and reordered, and one no record holds may be removed. "Removed"
    /// is measured against the active declaration, or, for a name that is not active, against every version that declared it.
    /// </summary>
    private async Task<Error?> OptionsInUseAsync(
        string entity,
        JsonObject next,
        JsonObject active,
        IReadOnlyList<string> documents,
        CancellationToken cancellationToken)
    {
        foreach (var field in (next["customFields"] as JsonArray)?.OfType<JsonObject>() ?? [])
        {
            if (field["type"]?.GetValue<string>() != "enum" || field["name"]?.GetValue<string>() is not { } name)
            {
                continue;
            }

            var removed = OptionValues(active, name);
            if (removed.Count == 0)
            {
                removed = documents.SelectMany(document => OptionValues(Overlay(document), name))
                    .ToHashSet(StringComparer.Ordinal);
            }

            removed.ExceptWith(OptionValues(next, name));
            if (removed.Count == 0)
            {
                continue;
            }

            var provider = providers.FirstOrDefault(candidate => candidate.Entity == entity);
            var held = provider is null
                ? await records.HeldValueAsync(entity, name, removed, cancellationToken)
                : await provider.HeldCustomValueAsync(name, removed, cancellationToken);
            if (held is not null)
            {
                return new Error(
                    "metadata.option_in_use",
                    $"Records hold the option '{held}' of '{name}', so it cannot be removed. Change those records first, or keep the option.",
                    Extensions: Refused(name, option: held));
            }
        }

        return null;
    }

    /// <summary>What was refused, as facts beside the English message, so the Studio can say it in the user's language.</summary>
    private static Dictionary<string, object?> Refused(
        string name,
        string? type = null,
        string? earlierType = null,
        string? option = null)
    {
        var facts = new Dictionary<string, object?> { ["name"] = name };
        if (type is not null)
        {
            facts["type"] = type;
        }

        if (earlierType is not null)
        {
            facts["earlierType"] = earlierType;
        }

        if (option is not null)
        {
            facts["option"] = option;
        }

        return new() { ["refusedField"] = facts };
    }

    private static HashSet<string> OptionValues(JsonObject overlay, string fieldName) =>
        ((overlay["customFields"] as JsonArray)?.OfType<JsonObject>() ?? [])
            .Where(field => field["type"]?.GetValue<string>() == "enum" && field["name"]?.GetValue<string>() == fieldName)
            .SelectMany(field => (field["options"] as JsonArray)?.OfType<JsonObject>() ?? [])
            .Select(option => option["value"]!.GetValue<string>())
            .ToHashSet(StringComparer.Ordinal);

    private static JsonObject Overlay(string document) => (JsonObject)(JsonNode.Parse(document) ?? new JsonObject());

    private static Dictionary<string, string> Declared(JsonArray? customFields)
    {
        var declared = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var field in customFields?.OfType<JsonObject>() ?? [])
        {
            if (field["name"]?.GetValue<string>() is { } name && field["type"]?.GetValue<string>() is { } type)
            {
                declared[name] = type;
            }
        }

        return declared;
    }

    /// <summary>The only type change data survives: text stores a string unchanged, a number would reinterpret it.</summary>
    private static bool Widening(string from, string to) => from == to || (from == "string" && to == "text");

    /// <summary>Drops the two containers the pipeline makes sure exist when a change left them empty, so a stored overlay says only what it changes.</summary>
    /// <summary>
    /// The first change to a built-in field sets one property, such as <c>/baseFields/phone/hidden</c>, and JSON Patch cannot add
    /// into the field's entry before it exists. The entry is opened empty, so the properties already overridden stay.
    /// </summary>
    private static void OpenBaseFields(JsonObject baseFields, JsonNode? operations)
    {
        foreach (var operation in operations as JsonArray ?? [])
        {
            var segments = operation?["path"]?.GetValue<string>().Split('/');
            if (segments is [_, "baseFields", var name, _, ..] && !baseFields.ContainsKey(name))
            {
                baseFields[name] = new JsonObject();
            }
        }
    }

    private static void Prune(JsonObject overlay)
    {
        if (overlay["baseFields"] is JsonObject baseFields)
        {
            foreach (var name in baseFields.Where(pair => pair.Value is JsonObject { Count: 0 }).Select(pair => pair.Key).ToList())
            {
                baseFields.Remove(name);
            }
        }

        foreach (var name in new[] { "baseFields", "customFields" })
        {
            if (overlay[name] is JsonObject { Count: 0 } or JsonArray { Count: 0 })
            {
                overlay.Remove(name);
            }
        }
    }

    private static Error? RequireKnownEntity(string entity) =>
        EntityNames.IsKnown(entity) ? null : new Error("metadata.entity_not_found", $"No entity is named '{entity}'.");

    private static Error? Stale(OverlaySnapshot snapshot, int baseVersion) =>
        snapshot.ActiveVersion == baseVersion ? null : StaleError;

    private sealed record PreparedOverlay(JsonObject Overlay, JsonObject Merged);
}
