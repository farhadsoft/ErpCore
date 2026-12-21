namespace ErpCore.Modules.Metadata.Application;

/// <summary>
/// Per-company limits on the metadata a company may add, from the <c>Metadata:Limits</c> configuration section. They bound what an
/// admin (or the AI assistant) can grow: an entity's custom fields, the number of a company's own entities, and one overlay's size.
/// </summary>
internal sealed class MetadataLimits
{
    public const string SectionName = "Metadata:Limits";

    public int MaxCustomFieldsPerEntity { get; set; } = 200;

    public int MaxCustomEntitiesPerTenant { get; set; } = 50;

    public int MaxOverlayBytes { get; set; } = 262_144;
}
