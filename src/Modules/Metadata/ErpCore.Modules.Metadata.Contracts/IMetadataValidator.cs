using System.Text.Json.Nodes;
using ErpCore.SharedKernel;

namespace ErpCore.Modules.Metadata.Contracts;

/// <summary>Validates an entity definition against <c>schemas/entity-definition.schema.json</c>.</summary>
public interface IMetadataValidator
{
    Result Validate(JsonNode definition);
}
