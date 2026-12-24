namespace ErpCore.Modules.Audit.Contracts;

/// <summary>
/// Fields of one entity type whose values in the audit trail are shown only with <paramref name="Permission"/>. A module registers one as
/// a singleton; the list and the export of the trail apply it when they answer. The stored trail always keeps the values.
/// </summary>
/// <param name="EntityType">The entity type as the trail stores it: the class name.</param>
/// <param name="Fields">The field names as the trail stores them.</param>
/// <param name="Permission">Who holds it sees the values; everyone else sees <see cref="Hidden"/> in place of each.</param>
public sealed record AuditFieldMask(string EntityType, IReadOnlyList<string> Fields, string Permission)
{
    /// <summary>What stands in place of a hidden value; a field that had no value stays empty.</summary>
    public const string Hidden = "***";
}
