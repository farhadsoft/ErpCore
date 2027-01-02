using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using Npgsql;
using NpgsqlTypes;

namespace ErpCore.Infrastructure.Records;

/// <summary>
/// The columns of a module's own table that hold what a filter, the search or a sort reads, so that <c>data</c> is built only for the
/// rows that pass. <paramref name="Fields"/> maps each field the table holds to the column of the source that carries its text, as
/// <c>data -&gt;&gt; field</c> would read it; <paramref name="Rest"/> is the source's jsonb column holding every other field.
/// <paramref name="Folded"/> maps a field to the source column that already holds its text folded as
/// <see cref="LikePattern.SearchSql"/> folds it: the search and <c>contains</c> read it instead of folding every row.
/// </summary>
public sealed record RecordColumns(
    IReadOnlyDictionary<string, string> Fields,
    string Rest,
    IReadOnlyDictionary<string, string>? Folded = null);

/// <summary>
/// The SQL of a record list over a source subquery that yields <c>id</c>, <c>data</c> (jsonb), <c>version</c>, <c>created_at</c> and
/// <c>updated_at</c>: <c>metadata.records</c> for an entity the company keeps in metadata, a module's own table for an entity it
/// stores. Every fragment is fixed: a field name is always a parameter (<c>data -&gt;&gt; @k0</c>) and a value is always a parameter
/// bound to its own type, so no caller text reaches the statement. Money is never compared across currencies: a range filter names
/// its currency and the predicate requires the stored one to match, and a sort on a money field orders by <c>(currency, amount)</c>
/// so the two are comparable at all.
/// </summary>
public static class RecordSql
{
    private static readonly string[] ComparisonOps = ["lt", "lte", "gt", "gte"];

    private static readonly string[] ContainmentTypes = ["string", "text", "enum", "reference", "boolean", "money"];

    /// <summary>
    /// Builds the list statement over <paramref name="source"/>, a subquery whose parameters are <paramref name="sourceParameters"/>.
    /// <paramref name="fieldTypes"/> maps every active field name to its definition type. With <paramref name="columns"/> the
    /// statement reads them instead of <c>data</c>; their names are the module's own fixed text.
    /// </summary>
    public static (string Sql, NpgsqlParameter[] Parameters) Build(
        string source,
        IReadOnlyList<NpgsqlParameter> sourceParameters,
        RecordQuerySpec spec,
        IReadOnlyDictionary<string, string> fieldTypes,
        int take,
        RecordColumns? columns = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(source);
        ArgumentNullException.ThrowIfNull(sourceParameters);
        ArgumentNullException.ThrowIfNull(spec);
        ArgumentNullException.ThrowIfNull(fieldTypes);

        var parameters = new List<NpgsqlParameter>(sourceParameters);
        var index = 0;
        var json = columns?.Rest ?? "data";
        var sql = new StringBuilder("SELECT * FROM (").Append(source).Append(") r WHERE true");

        // The column side of a field: the stored text, or the cast that makes a number or date comparable.
        string Expression(string field)
        {
            if (columns is not null && columns.Fields.TryGetValue(field, out var column))
            {
                return column;
            }

            var name = $"@k{index}";
            parameters.Add(new NpgsqlParameter($"k{index}", field));
            index++;
            return fieldTypes[field] switch
            {
                "number" => $"({json}->>{name})::numeric",
                "money" => $"({json}->{name}->>'amount')::numeric",
                "date" => $"({json}->>{name})::date",
                _ => $"{json}->>{name}",
            };
        }

        string Cast(string field) => fieldTypes[field] switch
        {
            "number" or "money" => "numeric",
            "date" => "date",
            _ => "text",
        };

        // A match against a LikePattern.ContainsWords parameter: the value is folded as the typed text was, so a name is
        // also found when it is typed without the letters of Azerbaijani (decision 179), and it must hold every typed word
        // (decision 221). LIKE ALL folds a row's value once, however many words there are.
        string Matches(string field, string patterns)
        {
            var folded = columns?.Folded is { } stored && stored.TryGetValue(field, out var column)
                ? column
                : $"({LikePattern.FoldSql(Expression(field))})";
            return $"{folded} LIKE ALL (@{patterns})";
        }

        foreach (var condition in spec.Conditions)
        {
            // `id` is the row's own key, not a field of the definition; the parser only lets eq and in reach this point.
            if (condition.Field == "id" && !fieldTypes.ContainsKey("id"))
            {
                var ids = condition.Op == "in"
                    ? condition.Value!.AsArray().Select(value => Guid.Parse(value!.GetValue<string>())).ToList()
                    : [Guid.Parse(condition.Value!.GetValue<string>())];
                var boundIds = ids
                    .Select(id =>
                    {
                        var name = $"r{index++}";
                        parameters.Add(new NpgsqlParameter(name, id));
                        return $"@{name}";
                    })
                    .ToList();
                sql.Append(condition.Op == "in"
                    ? $" AND id IN ({string.Join(", ", boundIds)})"
                    : $" AND id = {boundIds[0]}");
                continue;
            }

            var type = fieldTypes[condition.Field];
            var isMoneyRange = type == "money" && ComparisonOps.Contains(condition.Op, StringComparer.Ordinal);
            var expression = isMoneyRange ? string.Empty : Expression(condition.Field);

            switch (condition.Op)
            {
                case "contains":
                    var pattern = $"p{index++}";
                    parameters.Add(new NpgsqlParameter(pattern, LikePattern.ContainsWords(condition.Value!.GetValue<string>())));
                    sql.Append(CultureInfo.InvariantCulture, $" AND {Matches(condition.Field, pattern)}");
                    break;

                case "eq" or "ne" when ContainmentTypes.Contains(type, StringComparer.Ordinal):
                    var contained = Containment(condition.Field, condition.Value, columns, parameters, ref index);
                    // A column can be null where `data` leaves the field out: "not equal" keeps such a row.
                    sql.Append(condition.Op == "eq" ? $" AND {contained}" : $" AND ({contained}) IS NOT TRUE");
                    break;

                case "in" when ContainmentTypes.Contains(type, StringComparer.Ordinal):
                    var alternatives = condition.Value!.AsArray()
                        .Select(value => Containment(condition.Field, value, columns, parameters, ref index))
                        .ToList();
                    sql.Append(CultureInfo.InvariantCulture, $" AND ({string.Join(" OR ", alternatives)})");
                    break;

                case "in":
                    var cast = Cast(condition.Field);
                    var values = condition.Value!.AsArray()
                        .Select(value => Bind($"v{index++}", value!.GetValue<string>(), cast, parameters))
                        .ToList();
                    sql.Append(CultureInfo.InvariantCulture, $" AND {expression} IN ({string.Join(", ", values)})");
                    break;

                case "lt" or "lte" or "gt" or "gte" when isMoneyRange:
                    // One currency, one amount: a range says which currency it means, and a row in another currency never matches.
                    var key = $"@k{index}";
                    parameters.Add(new NpgsqlParameter($"k{index}", condition.Field));
                    index++;
                    var money = condition.Value!.AsObject();
                    var amount = Bind($"v{index++}", money["amount"]!.GetValue<string>(), "numeric", parameters);
                    var currency = $"c{index++}";
                    parameters.Add(new NpgsqlParameter(currency, money["currency"]!.GetValue<string>()));
                    sql.Append(CultureInfo.InvariantCulture,
                        $" AND ({json}->{key}->>'amount')::numeric {Operator(condition.Op)} {amount} AND {json}->{key}->>'currency' = @{currency}");
                    break;

                case "lt" or "lte" or "gt" or "gte":
                    var bound = Bind($"v{index++}", condition.Value!.GetValue<string>(), Cast(condition.Field), parameters);
                    sql.Append(CultureInfo.InvariantCulture, $" AND {expression} {Operator(condition.Op)} {bound}");
                    break;

                default:
                    // The parser already refused every operator this switch does not name.
                    throw new InvalidOperationException($"'{condition.Op}' is not a filter operator this query builds.");
            }
        }

        // The search: every word in one field, OR-ed over the searchable fields, AND-ed with the conditions above.
        if (spec.Search is { Fields.Count: > 0 } search)
        {
            var pattern = $"p{index++}";
            parameters.Add(new NpgsqlParameter(pattern, LikePattern.ContainsWords(search.Text)));
            var alternatives = search.Fields.Select(field => Matches(field, pattern)).ToList();
            sql.Append(CultureInfo.InvariantCulture, $" AND ({string.Join(" OR ", alternatives)})");
        }

        // The sort key as one or more comparable expressions: money needs its currency first, so amounts of different currencies are
        // never ordered against each other.
        var sortExpressions = new List<string>();
        var sortCasts = new List<string>();
        if (spec.SortField is { } sortField)
        {
            if (fieldTypes[sortField] == "money")
            {
                var key = $"@k{index}";
                parameters.Add(new NpgsqlParameter($"k{index}", sortField));
                index++;
                sortExpressions.Add($"{json}->{key}->>'currency'");
                sortExpressions.Add($"({json}->{key}->>'amount')::numeric");
                sortCasts.Add("text");
                sortCasts.Add("numeric");
            }
            else
            {
                sortExpressions.Add(Expression(sortField));
                sortCasts.Add(Cast(sortField));
            }
        }

        if (spec.Cursor is { } cursor)
        {
            var comparison = spec.Descending ? "<" : ">";
            if (sortExpressions.Count == 0)
            {
                sql.Append(CultureInfo.InvariantCulture, $" AND id {comparison} @cursorId");
            }
            else
            {
                // Keyset paging: past the last row's sort key, and inside the null block by id once the keys run out.
                var tuple = $"({string.Join(", ", sortExpressions)})";
                if (cursor.Value is null)
                {
                    sql.Append(CultureInfo.InvariantCulture, $" AND ({tuple} IS NULL AND id {comparison} @cursorId)");
                }
                else
                {
                    var values = $"({string.Join(", ", CursorValues(cursor.Value, sortCasts, parameters, ref index))})";
                    sql.Append(CultureInfo.InvariantCulture,
                        $" AND ({tuple} {comparison} {values} OR ({tuple} = {values} AND id {comparison} @cursorId) OR ({tuple} IS NULL))");
                }
            }

            parameters.Add(new NpgsqlParameter("cursorId", cursor.Id));
        }

        var direction = spec.Descending ? "DESC" : "ASC";
        var order = sortExpressions.Count == 0
            ? $" ORDER BY id {direction}"
            : $" ORDER BY {string.Join(", ", sortExpressions.Select(expression => $"{expression} {direction} NULLS LAST"))}, id {direction}";
        sql.Append(order);

        sql.Append(" LIMIT @take");
        parameters.Add(new NpgsqlParameter("take", take));
        return (sql.ToString(), [.. parameters]);
    }

    private static string Operator(string op) => op switch
    {
        "eq" => "=",
        "ne" => "<>",
        "lt" => "<",
        "lte" => "<=",
        "gt" => ">",
        "gte" => ">=",
        _ => throw new ArgumentOutOfRangeException(nameof(op), op, "Unknown comparison."),
    };

    /// <summary>
    /// The cursor's value as the sort key's parts: <c>currency|amount</c> for a money sort, the stored text otherwise. A value whose
    /// shape does not fit the sort was refused by the parser, so a split failure here means none was stored.
    /// </summary>
    private static List<string> CursorValues(
        string value,
        List<string> casts,
        List<NpgsqlParameter> parameters,
        ref int index)
    {
        List<string> parts = casts.Count == 1
            ? [value]
            : [.. value.Split('|', 2)];

        var bound = new List<string>();
        for (var part = 0; part < casts.Count; part++)
        {
            bound.Add(part < parts.Count
                ? Bind($"cv{index++}", parts[part], casts[part], parameters)
                : "NULL");
        }

        return bound;
    }

    /// <summary>A parameter compared as its own type: text is text, a number or amount is numeric, a date is a date.</summary>
    private static string Bind(string name, string value, string cast, List<NpgsqlParameter> parameters)
    {
        if (cast == "text")
        {
            parameters.Add(new NpgsqlParameter(name, value));
            return $"@{name}";
        }

        parameters.Add(new NpgsqlParameter(name, value) { NpgsqlDbType = NpgsqlDbType.Text });
        return $"(@{name}::text)::{cast}";
    }

    /// <summary>
    /// <c>data @&gt; '{"field": value}'</c>, the form the jsonb_path_ops GIN index answers; a field the table holds is compared as its
    /// column's text, and any other field of such a table in its <see cref="RecordColumns.Rest"/>.
    /// </summary>
    private static string Containment(
        string field,
        JsonNode? value,
        RecordColumns? columns,
        List<NpgsqlParameter> parameters,
        ref int index)
    {
        var name = $"j{index++}";
        var target = columns?.Rest ?? "data";
        if (columns is not null && columns.Fields.TryGetValue(field, out var column))
        {
            var text = value is JsonValue scalar && scalar.TryGetValue<string>(out var given) ? given
                : value is JsonValue flag && flag.TryGetValue<bool>(out var on) ? (on ? "true" : "false")
                : null;
            if (text is not null)
            {
                parameters.Add(new NpgsqlParameter(name, text));
                return $"{column} = @{name}";
            }

            // Neither a text nor a yes/no: only the whole object answers as before.
            target = "data";
        }

        var document = new JsonObject { [field] = value?.DeepClone() };
        parameters.Add(new NpgsqlParameter(name, NpgsqlDbType.Jsonb) { Value = document.ToJsonString() });
        return $"{target} @> @{name}::jsonb";
    }
}
