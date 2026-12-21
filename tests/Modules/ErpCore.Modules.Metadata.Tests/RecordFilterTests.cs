using System.Buffers.Text;
using System.Text;
using System.Text.Json.Nodes;
using ErpCore.Infrastructure.Records;
using ErpCore.Modules.Metadata.Application;
using ErpCore.SharedKernel;

namespace ErpCore.Modules.Metadata.Tests;

/// <summary>
/// What a list query may ask for. Every refusal here happens before a statement is built: a field that is not in force or not
/// filterable, an operator that does not suit the type, a value that does not fit the field's schema, a cursor this API never
/// produced. The limit is clamped, not refused.
/// </summary>
public sealed class RecordFilterTests
{
    [Fact]
    public void The_page_defaults_to_25_and_is_capped_at_100()
    {
        Assert.Equal(RecordFilter.DefaultLimit, Parse(null, null, null, null).Value.Limit);
        Assert.Equal(RecordFilter.MaxLimit, Parse(null, null, 500, null).Value.Limit);
        Assert.Equal(RecordFilter.DefaultLimit, Parse(null, null, 0, null).Value.Limit);
        Assert.Equal(7, Parse(null, null, 7, null).Value.Limit);
    }

    [Fact]
    public void A_field_that_is_not_filterable_is_refused()
    {
        var result = Parse(null, null, null, null, """
            [{ "field": "email", "op": "eq", "value": "a@b.c" }]
            """);

        Assert.Equal("metadata.filter_not_allowed", result.Error?.Code);
    }

    [Theory]
    [InlineData("""[{ "field": "name", "op": "eq", "value": "a\u0000b" }]""")]
    [InlineData("""[{ "field": "name", "op": "contains", "value": "a\u0000b" }]""")]
    [InlineData("""[{ "field": "name", "op": "in", "value": ["a", "a\u0000b"] }]""")]
    public void A_where_filter_with_a_nul_character_is_refused(string where)
    {
        Assert.Equal("metadata.filter_invalid", Parse(null, null, null, null, where).Error?.Code);
    }

    [Theory]
    [InlineData("""[{ "field": "name", "op": "eq", "value": "a", "value": "b" }]""")]
    [InlineData("""[{ "field": "name", "op": "eq", "value": "a", "note": "\uD800" }]""")]
    [InlineData("""[{ "field": "name", "op": "eq", "value": "\uDC00" }]""")]
    [InlineData("""[{ "field": "name", "op": "eq", "value": "a", "\uD800": 1 }]""")]
    public void A_where_filter_that_is_not_well_formed_is_refused(string where)
    {
        Assert.Equal("metadata.filter_invalid", Parse(null, null, null, null, where).Error?.Code);
    }

    [Fact]
    public void A_where_filter_with_a_surrogate_pair_is_read()
    {
        Assert.True(Parse(null, null, null, null, """[{ "field": "name", "op": "eq", "value": "\uD83D\uDE00" }]""").IsSuccess);
    }

    [Fact]
    public void A_sort_on_a_field_that_is_not_sortable_is_refused()
    {
        Assert.Equal("metadata.sort_not_allowed", Parse(null, "email", null, null).Error?.Code);
        Assert.Equal("metadata.sort_not_allowed", Parse(null, "notAField", null, null).Error?.Code);
    }

    [Fact]
    public void A_comparison_on_text_is_refused()
    {
        var result = Parse(null, null, null, null, """
            [{ "field": "name", "op": "gt", "value": "A" }]
            """);

        Assert.Equal("metadata.filter_invalid", result.Error?.Code);
    }

    [Fact]
    public void A_contains_search_on_a_number_is_refused()
    {
        var result = Parse(null, null, null, null, """
            [{ "field": "x_amount", "op": "contains", "value": "1" }]
            """);

        Assert.Equal("metadata.filter_invalid", result.Error?.Code);
    }

    [Fact]
    public void An_in_condition_is_bounded()
    {
        var many = new JsonArray([.. Enumerable.Range(0, RecordFilter.MaxInValues + 1).Select(index => (JsonNode)$"v{index}")]);
        var where = new JsonArray(new JsonObject { ["field"] = "name", ["op"] = "in", ["value"] = many });

        Assert.Equal("metadata.filter_invalid", Parse(null, null, null, null, where.ToJsonString()).Error?.Code);
    }

    [Fact]
    public void A_value_that_does_not_fit_the_field_is_refused()
    {
        var notText = Parse(null, null, null, null, """
            [{ "field": "name", "op": "eq", "value": 123 }]
            """);
        var tooPrecise = Parse(null, null, null, null, """
            [{ "field": "x_amount", "op": "gte", "value": "1.001" }]
            """);

        Assert.Equal("metadata.filter_invalid", notText.Error?.Code);
        Assert.Equal("metadata.filter_invalid", tooPrecise.Error?.Code);
    }

    [Fact]
    public void An_unknown_operator_is_refused()
    {
        var result = Parse(null, null, null, null, """
            [{ "field": "name", "op": "like", "value": "A" }]
            """);

        Assert.Equal("metadata.filter_invalid", result.Error?.Code);
    }

    [Fact]
    public void A_cursor_this_api_never_produced_is_refused()
    {
        Assert.Equal("metadata.invalid_cursor", Parse(null, null, null, "not-a-cursor").Error?.Code);
    }

    [Theory]
    [InlineData("x_amount", "abc")]
    [InlineData("x_amount", "")]
    [InlineData("x_total", "PLN|abc")]
    [InlineData("x_total", "PLN|")]
    [InlineData("x_total", "abc")]
    [InlineData("x_due", "abc")]
    [InlineData("x_due", "2026-13-01")]
    [InlineData("name", "a\0b")]
    [InlineData(null, "a\0b")]
    public void A_cursor_whose_key_does_not_read_as_the_sort_field_is_refused(string? sort, string key)
    {
        Assert.Equal("metadata.invalid_cursor", Parse(null, sort, null, Cursor(key)).Error?.Code);
    }

    [Theory]
    [InlineData("x_amount", "-12.50")]
    [InlineData("x_total", "PLN|900.00")]
    [InlineData("x_due", "2026-12-14")]
    [InlineData("name", "abc")]
    public void A_cursor_whose_key_reads_as_the_sort_field_is_kept(string sort, string key)
    {
        var result = Parse(null, sort, null, Cursor(key));

        Assert.True(result.IsSuccess, result.Error?.Message);
        Assert.Equal(key, result.Value.Cursor?.Value);
    }

    [Fact]
    public void A_valid_query_becomes_a_spec()
    {
        var result = Parse(null, "-name", 10, null, """
            [
              { "field": "country", "op": "in", "value": ["PL", "DE"] },
              { "field": "x_amount", "op": "gte", "value": "10.5" }
            ]
            """);

        Assert.True(result.IsSuccess, result.Error?.Message);
        Assert.Equal("name", result.Value.SortField);
        Assert.True(result.Value.Descending);
        Assert.Equal(10, result.Value.Limit);
        Assert.Equal(2, result.Value.Conditions.Count);
        Assert.Null(result.Value.Cursor);
    }

    [Fact]
    public void An_id_filter_takes_eq_and_in_of_record_ids()
    {
        var first = Guid.CreateVersion7();
        var second = Guid.CreateVersion7();
        var page = Parse(null, null, null, null, $$"""
            [{ "field": "id", "op": "in", "value": ["{{first}}", "{{second}}"] }]
            """);
        var one = Parse(null, null, null, null, $$"""
            [{ "field": "id", "op": "eq", "value": "{{first}}" }]
            """);

        Assert.True(page.IsSuccess, page.Error?.Message);
        Assert.Equal("id", page.Value.Conditions[0].Field);
        Assert.True(one.IsSuccess, one.Error?.Message);
    }

    [Fact]
    public void An_id_filter_with_another_operator_or_a_value_that_is_not_an_id_is_refused()
    {
        // A valid id under `contains`: only the operator restriction can refuse this one.
        var id = Guid.CreateVersion7();
        var contains = Parse(null, null, null, null, $$"""
            [{ "field": "id", "op": "contains", "value": "{{id}}" }]
            """);
        var text = Parse(null, null, null, null, """
            [{ "field": "id", "op": "eq", "value": "not-an-id" }]
            """);

        Assert.Equal("metadata.filter_invalid", contains.Error?.Code);
        Assert.Contains("eq or in", contains.Error?.Message, StringComparison.Ordinal);
        Assert.Equal("metadata.filter_invalid", text.Error?.Code);
        Assert.Contains("record ids", text.Error?.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void An_id_in_condition_is_bounded_like_every_other_in()
    {
        var many = new JsonArray(
            [.. Enumerable.Range(0, RecordFilter.MaxInValues + 1).Select(_ => (JsonNode)Guid.CreateVersion7().ToString())]);
        var where = new JsonArray(new JsonObject { ["field"] = "id", ["op"] = "in", ["value"] = many });

        Assert.Equal("metadata.filter_invalid", Parse(null, null, null, null, where.ToJsonString()).Error?.Code);
    }

    private static Result<RecordQuerySpec> Parse(string? where, string? sort, int? limit, string? cursor, string? extraWhere = null) =>
        RecordFilter.Parse(Definition(), extraWhere ?? where, sort, limit, cursor);

    private static JsonObject Definition()
    {
        var definition = (JsonObject)JsonNode.Parse(MetadataValidator.ReadEmbedded("definitions/customer.json"))!;
        definition["fields"]!.AsArray().Add(new JsonObject
        {
            ["name"] = "x_amount",
            ["type"] = "number",
            ["precision"] = 2,
            ["filterable"] = true,
            ["sortable"] = true,
            ["label"] = new JsonObject { ["en"] = "Amount" },
        });
        definition["fields"]!.AsArray().Add(new JsonObject
        {
            ["name"] = "x_total",
            ["type"] = "money",
            ["precision"] = 2,
            ["sortable"] = true,
            ["label"] = new JsonObject { ["en"] = "Total" },
        });
        definition["fields"]!.AsArray().Add(new JsonObject
        {
            ["name"] = "x_due",
            ["type"] = "date",
            ["sortable"] = true,
            ["label"] = new JsonObject { ["en"] = "Due" },
        });
        return definition;
    }

    private static string Cursor(string key) =>
        Base64Url.EncodeToString(Encoding.UTF8.GetBytes(
            new JsonObject { ["v"] = key, ["id"] = Guid.CreateVersion7().ToString() }.ToJsonString()));
}
