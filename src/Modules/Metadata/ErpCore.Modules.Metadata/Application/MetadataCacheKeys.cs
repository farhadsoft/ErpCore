namespace ErpCore.Modules.Metadata.Application;

/// <summary>
/// Keys of the cached metadata reads. Everything a key names is immutable: a definition version never changes, and a base
/// definition is named by its content hash, so an upgrade that changes <c>definitions/*.json</c> produces a new key instead of
/// serving a stale merge. Nothing needs invalidating; the head lookup that finds the active version is always live.
/// </summary>
internal static class MetadataCacheKeys
{
    public static string Effective(Guid tenant, string entity, int version, string baseHash) =>
        $"metadata:effective:{tenant}:{entity}:{version}:{baseHash}";

    public static string Schema(Guid tenant, string entity, int version, string baseHash) =>
        $"metadata:schema:{tenant}:{entity}:{version}:{baseHash}";
}
