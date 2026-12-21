namespace ErpCore.Modules.Metadata.Contracts;

/// <summary>
/// The metadata permissions: reading the definitions the generic UI and API are built from, changing them (the Studio), and reading
/// and writing the records stored under them.
/// </summary>
public static class MetadataPermissions
{
    /// <summary>Read the effective definition of an entity and its generated record schema.</summary>
    public const string DefinitionsRead = "metadata.definitions.read";

    /// <summary>Change a definition (overlay preview, apply, rollback) and read the version history.</summary>
    public const string DefinitionsManage = "metadata.definitions.manage";

    /// <summary>Read records of an entity, list them and filter them.</summary>
    public const string RecordsRead = "metadata.records.read";

    /// <summary>Create and update records of an entity.</summary>
    public const string RecordsWrite = "metadata.records.write";

    public static IReadOnlyList<string> All { get; } =
        [DefinitionsRead, DefinitionsManage, RecordsRead, RecordsWrite];
}
