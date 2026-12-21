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
    public void The_field_type_dictionary_decides_the_cast_of_a_range_condition()
    {
        var spec = new RecordQuerySpec([new RecordCondition("x_amount", "gte", "10")], null, false, 10, null);

        var (sql, _) = RecordSql.Build("SELECT 1 AS id", [], spec, Types, 11);

        Assert.Contains("(data->>@k0)::numeric >= (@v1::text)::numeric", sql, StringComparison.Ordinal);
    }
}
