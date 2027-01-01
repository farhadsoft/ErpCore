using ErpCore.Infrastructure.Records;
using Npgsql;

namespace ErpCore.Modules.Metadata.Tests;

/// <summary>
/// The record list SQL over a module's own table: the source subquery keeps its own parameters, every filter stays a parameter, and
/// the statement the caller gets is still one statement over <c>data</c>, <c>id</c> and the timestamps the source yields.
/// </summary>
public sealed class RecordSqlTests
{
    private static readonly Dictionary<string, string> Types = new(StringComparer.Ordinal)
    {
        ["name"] = "string",
        ["x_amount"] = "number",
    };

    [Fact]
    public void A_bound_entity_source_is_wrapped_and_its_parameters_kept()
    {
        const string Source = "SELECT id, data, version, created_at, updated_at FROM parties.parties";
        var spec = new RecordQuerySpec([new RecordCondition("name", "eq", "Acme")], "name", false, 25, null);

        var (sql, parameters) = RecordSql.Build(Source, [new NpgsqlParameter("entity", "customer")], spec, Types, 26);

        Assert.StartsWith($"SELECT * FROM ({Source}) r WHERE true", sql, StringComparison.Ordinal);
        Assert.Contains("data @> @j1::jsonb", sql, StringComparison.Ordinal);
        Assert.Equal("entity", parameters[0].ParameterName);
        Assert.Equal("customer", parameters[0].Value);
        Assert.Equal("take", parameters[^1].ParameterName);
        Assert.Equal(26, parameters[^1].Value);
    }

    [Fact]
    public void A_table_that_holds_the_fields_is_filtered_searched_and_sorted_without_reading_data()
    {
        var types = new Dictionary<string, string>(StringComparer.Ordinal) { ["name"] = "string", ["x_color"] = "string" };
        var columns = new RecordColumns(new Dictionary<string, string>(StringComparer.Ordinal) { ["name"] = "f_name" }, "f_custom");
        var spec = new RecordQuerySpec(
            [
                new RecordCondition("name", "eq", "Acme"),
                new RecordCondition("name", "ne", "Globex"),
                new RecordCondition("x_color", "eq", "red"),
            ],
            "name",
            false,
            25,
            new RecordCursor("Acme", Guid.Empty),
            new RecordSearch("ac", ["name", "x_color"]));

        var (sql, _) = RecordSql.Build("SELECT 1 AS id", [], spec, types, 26, columns);

        // Reading `data` would build the object for every row of the table (ERPCO-734).
        Assert.DoesNotContain("data", sql, StringComparison.Ordinal);
        Assert.Contains("f_name = @j", sql, StringComparison.Ordinal);
        Assert.Contains("lower(translate(normalize(f_name), ", sql, StringComparison.Ordinal);
        Assert.Contains("f_custom @> @j", sql, StringComparison.Ordinal);
        Assert.Contains("lower(translate(normalize(f_custom->>@k", sql, StringComparison.Ordinal);
        Assert.Contains("ORDER BY f_name ASC NULLS LAST", sql, StringComparison.Ordinal);
    }

    [Fact]
    public void A_field_the_table_holds_folded_is_searched_as_stored()
    {
        var types = new Dictionary<string, string>(StringComparer.Ordinal) { ["name"] = "string", ["code"] = "string" };
        var columns = new RecordColumns(
            new Dictionary<string, string>(StringComparer.Ordinal) { ["name"] = "f_name", ["code"] = "f_code" },
            "f_custom",
            new Dictionary<string, string>(StringComparer.Ordinal) { ["name"] = "s_name" });
        var spec = new RecordQuerySpec(
            [new RecordCondition("name", "contains", "Ac")],
            null,
            false,
            25,
            null,
            new RecordSearch("ac", ["name", "code"]));

        var (sql, _) = RecordSql.Build("SELECT 1 AS id", [], spec, types, 26, columns);

        // Every typed word, so the patterns are asked for all at once (ERPCO-1020).
        Assert.Contains("s_name LIKE ALL (@", sql, StringComparison.Ordinal);
        Assert.DoesNotContain("normalize(f_name)", sql, StringComparison.Ordinal);
        Assert.Contains("lower(translate(normalize(f_code), ", sql, StringComparison.Ordinal);
    }

    [Fact]
    public void The_field_type_dictionary_decides_the_cast_of_a_range_condition()
    {
        var spec = new RecordQuerySpec([new RecordCondition("x_amount", "gte", "10")], null, false, 10, null);

        var (sql, _) = RecordSql.Build("SELECT 1 AS id", [], spec, Types, 11);

        Assert.Contains("(data->>@k0)::numeric >= (@v1::text)::numeric", sql, StringComparison.Ordinal);
    }
}
