using System.Text.Json.Nodes;

namespace ErpCore.Infrastructure.Records;

/// <summary>One condition of a list query: a field, a comparison and its value, already checked against the definition.</summary>
public sealed record RecordCondition(string Field, string Op, JsonNode? Value);

/// <summary>A parsed list query: what to filter on, how to order, how many rows and where to continue.</summary>
public sealed record RecordQuerySpec(
    IReadOnlyList<RecordCondition> Conditions,
    string? SortField,
    bool Descending,
    int Limit,
    RecordCursor? Cursor,
    RecordSearch? Search = null);

/// <summary>
/// A free-text search: a row matches when any of <see cref="Fields"/> contains <see cref="Text"/>, case-insensitively. The fields are
/// the definition's filterable text fields, chosen by the caller, never by the request.
/// </summary>
public sealed record RecordSearch(string Text, IReadOnlyList<string> Fields);

/// <summary>The last row of a page, enough to continue after it: the sort key's text and the row id as the tiebreak.</summary>
public readonly record struct RecordCursor(string? Value, Guid Id);
