using System.Buffers.Text;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using ErpCore.Infrastructure.Records;
using ErpCore.SharedKernel;

namespace ErpCore.Modules.Metadata.Application;

/// <summary>
/// Reads the list parameters of one entity. Everything here is a caller error when it does not fit (<c>metadata.filter_invalid</c>,
/// <c>metadata.filter_not_allowed</c>, <c>metadata.sort_not_allowed</c>, <c>metadata.invalid_cursor</c>): nothing reaches SQL until
/// the field is in force, is filterable (or sortable), the operator suits its type and the value fits its schema.
/// </summary>
internal static class RecordFilter
{
    public const int MaxConditions = 10;

    public const int MaxWhereLength = 4096;

    public const int MaxInValues = 50;

    public const int DefaultLimit = 25;

    public const int MaxLimit = 100;

    private static readonly string[] ComparisonOps = ["lt", "lte", "gt", "gte"];

    private static readonly string[] AllOps = ["eq", "ne", "in", "lt", "lte", "gt", "gte", "contains"];

    public static Result<RecordQuerySpec> Parse(
        JsonObject definition,
        string? where,
        string? sort,
        int? limit,
        string? cursor,
        int maxLimit = MaxLimit)
    {
        var fields = definition["fields"]!.AsArray().OfType<JsonObject>()
            .Where(field => field["archived"]?.GetValue<bool>() != true)
            .ToDictionary(field => field["name"]!.GetValue<string>(), StringComparer.Ordinal);

        var conditions = new List<RecordCondition>();
        if (!string.IsNullOrWhiteSpace(where))
        {
            var parsed = ParseWhere(fields, where);
            if (parsed.IsFailure)
            {
                return Result.Failure<RecordQuerySpec>(parsed.Error!);
            }

            conditions.AddRange(parsed.Value);
        }

        var (sortField, descending) = ParseSort(fields, sort, out var sortError);
        if (sortError is not null)
        {
            return Result.Failure<RecordQuerySpec>(sortError);
        }

        var page = limit is null or <= 0 ? DefaultLimit : Math.Min(limit.Value, maxLimit);

        RecordCursor? from = null;
        if (!string.IsNullOrWhiteSpace(cursor))
        {
            if (RecordCursorCodec.Decode(cursor) is not { } decoded)
            {
                return Result.Failure<RecordQuerySpec>(new Error(
                    "metadata.invalid_cursor",
                    "The cursor is not one this API produced; start again from the first page."));
            }

            // PostgreSQL text cannot hold a NUL character, so no key this API produced has one.
            if (decoded.Value is { } raw && raw.Contains('\0', StringComparison.Ordinal))
            {
                return Result.Failure<RecordQuerySpec>(new Error(
                    "metadata.invalid_cursor",
                    "The cursor is not one this API produced; start again from the first page."));
            }

            from = decoded;

            // The cursor's key must read as the sort field's type (a money sort's as currency|amount); one that does not was produced
            // for another sort.
            if (sortField is { } sorted
                && decoded.Value is { } key
                && !FitsSort(fields[sorted]["type"]!.GetValue<string>(), key))
            {
                return Result.Failure<RecordQuerySpec>(new Error(
                    "metadata.invalid_cursor",
                    "The cursor was made for another sort; start again from the first page."));
            }
        }

        return Result.Success(new RecordQuerySpec(conditions, sortField, descending, page, from));
    }

    /// <summary>Whether a cursor key reads as the value of a sort field of this type, the form the query compares it in.</summary>
    private static bool FitsSort(string type, string key) => type switch
    {
        "number" => IsNumber(key),
        "money" => key.Split('|', 2) is [_, var amount] && IsNumber(amount),
        "date" => DateOnly.TryParseExact(key, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _),
        _ => true,
    };

    private static bool IsNumber(string text) =>
        decimal.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out _);

    private static Result<List<RecordCondition>> ParseWhere(Dictionary<string, JsonObject> fields, string where)
    {
        if (where.Length > MaxWhereLength)
        {
            return Invalid<List<RecordCondition>>($"A where filter may be at most {MaxWhereLength} characters.");
        }

        JsonNode? document;
        try
        {
            document = JsonNode.Parse(where);
        }
        catch (JsonException)
        {
            return Invalid<List<RecordCondition>>("The where filter is not JSON.");
        }

        if (document is not JsonArray array)
        {
            return Invalid<List<RecordCondition>>("The where filter is a JSON array of conditions.");
        }

        // Every name and text is read once here: a repeated name or a lone surrogate escape fails on reading, and PostgreSQL text
        // cannot hold a NUL character, so no stored value has one and the query could not carry it.
        try
        {
            if (HoldsNul(document))
            {
                return Invalid<List<RecordCondition>>("A where filter may not contain a NUL character.");
            }
        }
        catch (Exception exception) when (exception is ArgumentException or InvalidOperationException)
        {
            return Invalid<List<RecordCondition>>("The where filter repeats a name or holds text that is not valid.");
        }

        if (array.Count > MaxConditions)
        {
            return Invalid<List<RecordCondition>>($"A where filter may hold at most {MaxConditions} conditions.");
        }

        var conditions = new List<RecordCondition>();
        foreach (var item in array)
        {
            if (item is not JsonObject condition
                || condition["field"] is not JsonValue fieldValue
                || condition["op"] is not JsonValue opValue
                || !fieldValue.TryGetValue<string>(out var field)
                || !opValue.TryGetValue<string>(out var op))
            {
                return Invalid<List<RecordCondition>>("Every condition needs a string 'field' and 'op'.");
            }

            // `id` is the row's own key, not a field of the definition: a picker asks for the records it already names. A declared
            // field called `id` wins over the implicit one.
            if (field == "id" && !fields.ContainsKey(field))
            {
                if (op is not ("eq" or "in"))
                {
                    return Invalid<List<RecordCondition>>("'id' filters with eq or in only.");
                }

                var ids = condition["value"];
                if (op == "in")
                {
                    if (ids is not JsonArray values || values.Count == 0 || values.Count > MaxInValues)
                    {
                        return Invalid<List<RecordCondition>>($"'in' on 'id' needs an array of 1 to {MaxInValues} ids.");
                    }

                    if (values.Any(id => !IsRecordId(id)))
                    {
                        return Invalid<List<RecordCondition>>("'id' needs record ids.");
                    }
                }
                else if (!IsRecordId(ids))
                {
                    return Invalid<List<RecordCondition>>("'id' needs record ids.");
                }

                conditions.Add(new RecordCondition(field, op, ids));
                continue;
            }

            if (!fields.TryGetValue(field, out var definition))
            {
                return Result.Failure<List<RecordCondition>>(NotFilterable(field, "is not a field of this entity"));
            }

            if (definition["filterable"]?.GetValue<bool>() != true)
            {
                return Result.Failure<List<RecordCondition>>(NotFilterable(field, "is not filterable"));
            }

            var type = definition["type"]!.GetValue<string>();
            if (!AllOps.Contains(op, StringComparer.Ordinal))
            {
                return Invalid<List<RecordCondition>>($"'{op}' is not a filter operator.");
            }

            if (ComparisonOps.Contains(op, StringComparer.Ordinal) && type is not ("number" or "money" or "date"))
            {
                return Invalid<List<RecordCondition>>($"'{op}' compares numbers, money and dates; '{field}' is {type}.");
            }

            if (op == "contains" && type is not ("string" or "text"))
            {
                return Invalid<List<RecordCondition>>($"'contains' searches text; '{field}' is {type}.");
            }

            var value = condition["value"];
            if (op == "in")
            {
                if (value is not JsonArray values || values.Count == 0 || values.Count > MaxInValues)
                {
                    return Invalid<List<RecordCondition>>($"'in' on '{field}' needs an array of 1 to {MaxInValues} values.");
                }

                foreach (var item2 in values)
                {
                    if (Problem(definition, item2) is { } itemProblem)
                    {
                        return Invalid<List<RecordCondition>>(itemProblem);
                    }
                }
            }
            else if (Problem(definition, value) is { } problem)
            {
                return Invalid<List<RecordCondition>>(problem);
            }

            conditions.Add(new RecordCondition(field, op, value));
        }

        return Result.Success(conditions);
    }

    private static (string? Field, bool Descending) ParseSort(
        Dictionary<string, JsonObject> fields,
        string? sort,
        out Error? error)
    {
        error = null;
        if (string.IsNullOrWhiteSpace(sort))
        {
            return (null, false);
        }

        var descending = sort.StartsWith('-');
        var name = descending ? sort[1..] : sort;
        if (!fields.TryGetValue(name, out var definition))
        {
            error = new Error("metadata.sort_not_allowed", $"'{name}' is not a field of this entity.");
            return (null, false);
        }

        if (definition["sortable"]?.GetValue<bool>() != true)
        {
            error = new Error("metadata.sort_not_allowed", $"'{name}' is not sortable.");
            return (null, false);
        }

        return (name, descending);
    }

    /// <summary>The value as the field's own schema fragment accepts it: a money filter always names its currency.</summary>
    private static string? Problem(JsonObject definition, JsonNode? value) =>
        RecordSchemaBuilder.ValueProblems(RecordSchemaBuilder.Fragment(definition), value);

    private static bool IsRecordId(JsonNode? node) =>
        node is JsonValue value && value.TryGetValue<string>(out var text) && Guid.TryParse(text, out _);

    private static bool HoldsNul(JsonNode? node) => node switch
    {
        JsonObject obj => obj.Any(pair => pair.Key.Contains('\0', StringComparison.Ordinal) || HoldsNul(pair.Value)),
        JsonArray array => array.Any(HoldsNul),
        JsonValue value => value.TryGetValue<string>(out var text) && text.Contains('\0', StringComparison.Ordinal),
        _ => false,
    };

    private static Result<T> Invalid<T>(string message) =>
        Result.Failure<T>(new Error("metadata.filter_invalid", message));

    private static Error NotFilterable(string field, string reason) =>
        new("metadata.filter_not_allowed", $"'{field}' {reason}.");
}

/// <summary>
/// The page cursor as an opaque token: base64url JSON of the sort key's text and the row id, which together are unique and stable, so
/// a page boundary never duplicates or skips a row even when rows are inserted before it.
/// </summary>
internal static class RecordCursorCodec
{
    public static string Encode(string? value, Guid id) =>
        Base64Url.EncodeToString(JsonSerializer.SerializeToUtf8Bytes(new CursorDocument(value, id)));

    public static RecordCursor? Decode(string text)
    {
        try
        {
            var document = JsonSerializer.Deserialize<CursorDocument>(Base64Url.DecodeFromChars(text));
            return document is null ? null : new RecordCursor(document.V, document.Id);
        }
        catch (Exception exception) when (exception is FormatException or JsonException)
        {
            return null;
        }
    }

    private sealed record CursorDocument([property: JsonPropertyName("v")] string? V, [property: JsonPropertyName("id")] Guid Id);
}
