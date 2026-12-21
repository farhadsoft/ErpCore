using System.Text.Json.Nodes;
using ErpCore.Modules.Metadata.Application;

namespace ErpCore.Modules.Metadata.Tests;

/// <summary>
/// The schema generated from a definition is what stops a bad record: an unknown key, a number written as a JSON number (which a double
/// would round), a decimal over the field's precision, a currency that is not three letters, a date that does not exist, a field that
/// was archived.
/// </summary>
public sealed class RecordSchemaBuilderTests
{
    [Fact]
    public void A_record_that_matches_the_definition_is_valid()
    {
        Assert.Null(Problems(
            """
            {
              "name": "Acme",
              "country": "PL",
              "creditLimit": { "amount": "100.50", "currency": "PLN" },
              "x_discount": "12.5",
              "x_due": "2026-03-01"
            }
            """));
    }

    [Fact]
    public void An_unknown_key_is_refused()
    {
        Assert.Contains("additionalProperties", Problems("""{ "nope": "x" }"""), StringComparison.Ordinal);
    }

    [Fact]
    public void An_archived_field_is_refused()
    {
        Assert.Contains("additionalProperties", Problems("""{ "x_gone": "x" }"""), StringComparison.Ordinal);
    }

    [Fact]
    public void A_money_amount_written_as_a_json_number_is_refused()
    {
        // 0.1 as a JSON number is a double on the way in, and the last digits of an amount must survive.
        Assert.Contains(
            "/creditLimit/amount",
            Problems("""{ "creditLimit": { "amount": 0.1, "currency": "PLN" } }"""),
            StringComparison.Ordinal);
    }

    [Fact]
    public void A_money_value_needs_a_currency_of_three_letters()
    {
        Assert.NotNull(Problems("""{ "creditLimit": { "amount": "10", "currency": "PLN1" } }"""));
        Assert.NotNull(Problems("""{ "creditLimit": { "amount": "10" } }"""));
    }

    [Fact]
    public void A_decimal_over_the_field_precision_is_refused()
    {
        // x_discount has precision 2.
        Assert.NotNull(Problems("""{ "name": "Acme", "country": "PL", "x_discount": "1.001" }"""));
        Assert.Null(Problems("""{ "name": "Acme", "country": "PL", "x_discount": "1.01" }"""));
    }

    [Fact]
    public void A_decimal_with_an_exponent_or_separator_is_refused()
    {
        Assert.NotNull(Problems("""{ "name": "Acme", "country": "PL", "x_discount": "1e3" }"""));
        Assert.NotNull(Problems("""{ "name": "Acme", "country": "PL", "x_discount": "1,000" }"""));
    }

    [Fact]
    public void A_date_must_be_a_real_date()
    {
        Assert.NotNull(Problems("""{ "name": "Acme", "country": "PL", "x_due": "2026-02-30" }"""));
        Assert.NotNull(Problems("""{ "name": "Acme", "country": "PL", "x_due": "01.03.2026" }"""));
        Assert.Null(Problems("""{ "name": "Acme", "country": "PL", "x_due": "2026-02-28" }"""));
    }

    [Fact]
    public void A_required_base_field_is_required()
    {
        Assert.Contains("required", Problems("""{ "country": "PL" }"""), StringComparison.Ordinal);
    }

    [Fact]
    public void The_generated_schema_names_only_the_fields_in_force()
    {
        var document = RecordSchemaBuilder.Document(Definition());
        var properties = document["properties"]!.AsObject();

        Assert.True(properties.ContainsKey("x_discount"));
        Assert.False(properties.ContainsKey("x_gone"));
        Assert.False(document["additionalProperties"]!.GetValue<bool>());
    }

    [Fact]
    public void Field_problems_name_each_field_by_its_pointer()
    {
        var problems = FieldProblems("""{ "country": "PL", "creditLimit": { "amount": "1.001", "currency": "PLN" } }""");

        Assert.Contains("/name", problems.Keys);
        Assert.Contains("/creditLimit/amount", problems.Keys);
        Assert.All(problems.Values, messages => Assert.NotEmpty(messages));
    }

    [Fact]
    public void A_missing_required_field_is_keyed_by_its_own_name()
    {
        Assert.Contains("/country", FieldProblems("""{ "name": "Acme" }""").Keys);
    }

    private static IReadOnlyDictionary<string, IReadOnlyList<string>> FieldProblems(string data) =>
        RecordSchemaBuilder.Problems(RecordSchemaBuilder.Build(Definition()), Definition(), JsonNode.Parse(data)!.AsObject())!.Fields;

    private static string? Problems(string data) =>
        RecordSchemaBuilder.Problems(RecordSchemaBuilder.Build(Definition()), Definition(), JsonNode.Parse(data)!.AsObject())?.Description;

    private static JsonObject Definition()
    {
        var definition = (JsonObject)JsonNode.Parse(MetadataValidator.ReadEmbedded("definitions/customer.json"))!;
        var fields = definition["fields"]!.AsArray();
        fields.Add(new JsonObject
        {
            ["name"] = "x_discount",
            ["type"] = "number",
            ["precision"] = 2,
            ["label"] = new JsonObject { ["en"] = "Discount" },
        });
        fields.Add(new JsonObject
        {
            ["name"] = "x_due",
            ["type"] = "date",
            ["label"] = new JsonObject { ["en"] = "Due" },
        });
        fields.Add(new JsonObject
        {
            ["name"] = "x_gone",
            ["type"] = "string",
            ["archived"] = true,
            ["label"] = new JsonObject { ["en"] = "Gone" },
        });
        return definition;
    }
}
