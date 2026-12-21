namespace ErpCore.Contracts.V1;

/// <summary>
/// The plugin contracts version this host implements. A plugin loads only when its required major equals this
/// major and its required version is not newer than this one.
/// </summary>
public static class ContractsVersion
{
    public static Version Current { get; } = new(1, 0);
}
