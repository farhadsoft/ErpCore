using System.Text.Json.Nodes;
using ErpCore.Modules.Metadata.Application;

namespace ErpCore.Modules.Metadata.Tests;

public sealed class MetadataValidatorTests
{
    private readonly MetadataValidator _validator = new();

    [Fact]
    public void The_embedded_customer_definition_is_valid()
    {
        var customer = JsonNode.Parse(MetadataValidator.ReadEmbedded("definitions/customer.json"))!;

        var result = _validator.Validate(customer);

        Assert.True(result.IsSuccess, result.Error?.Message);
    }

    [Fact]
    public void A_definition_without_a_name_is_invalid()
    {
        var definition = JsonNode.Parse(MetadataValidator.ReadEmbedded("definitions/customer.json"))!;
        definition.AsObject().Remove("name");

        var result = _validator.Validate(definition);

        Assert.Equal("metadata.invalid_definition", result.Error?.Code);
        Assert.Contains("name", result.Error!.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("double")]
    [InlineData("float")]
    public void Floating_point_field_types_are_invalid(string type)
    {
        var definition = JsonNode.Parse(MetadataValidator.ReadEmbedded("definitions/customer.json"))!;
        definition["fields"]![0]!["type"] = type;

        var result = _validator.Validate(definition);

        Assert.Equal("metadata.invalid_definition", result.Error?.Code);
    }

    [Fact]
    public void An_enum_field_needs_options()
    {
        var definition = JsonNode.Parse(MetadataValidator.ReadEmbedded("definitions/customer.json"))!;
        definition["fields"]![0]!["type"] = "enum";

        Assert.True(_validator.Validate(definition).IsFailure);
    }

    [Fact]
    public void A_reference_field_needs_a_reference()
    {
        var definition = JsonNode.Parse(MetadataValidator.ReadEmbedded("definitions/customer.json"))!;
        definition["fields"]![0]!["type"] = "reference";

        Assert.True(_validator.Validate(definition).IsFailure);
    }

    [Fact]
    public void An_empty_definition_is_invalid()
    {
        Assert.True(_validator.Validate(new JsonObject()).IsFailure);
    }
}
