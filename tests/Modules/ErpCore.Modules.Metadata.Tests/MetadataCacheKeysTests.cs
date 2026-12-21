using ErpCore.Modules.Metadata.Application;

namespace ErpCore.Modules.Metadata.Tests;

/// <summary>
/// A cache key must name a definition that never changes: the same tenant, entity and version over a different base definition is
/// a different definition, and a release that changes <c>definitions/*.json</c> must not serve the previous merge.
/// </summary>
public sealed class MetadataCacheKeysTests
{
    private static readonly Guid Tenant = Guid.CreateVersion7();

    [Fact]
    public void Two_base_definitions_never_share_a_key()
    {
        var first = MetadataCacheKeys.Effective(Tenant, "customer", 3, "0123456789abcdef");
        var second = MetadataCacheKeys.Effective(Tenant, "customer", 3, "fedcba9876543210");

        Assert.NotEqual(first, second);
        Assert.NotEqual(
            MetadataCacheKeys.Schema(Tenant, "customer", 3, "0123456789abcdef"),
            MetadataCacheKeys.Schema(Tenant, "customer", 3, "fedcba9876543210"));
    }

    [Fact]
    public void The_effective_definition_and_the_record_schema_live_under_different_keys()
    {
        Assert.NotEqual(
            MetadataCacheKeys.Effective(Tenant, "customer", 0, "hash"),
            MetadataCacheKeys.Schema(Tenant, "customer", 0, "hash"));
    }

    [Fact]
    public void Tenants_versions_and_entities_are_all_part_of_the_key()
    {
        var baseline = MetadataCacheKeys.Effective(Tenant, "customer", 1, "hash");

        Assert.NotEqual(baseline, MetadataCacheKeys.Effective(Guid.CreateVersion7(), "customer", 1, "hash"));
        Assert.NotEqual(baseline, MetadataCacheKeys.Effective(Tenant, "supplier", 1, "hash"));
        Assert.NotEqual(baseline, MetadataCacheKeys.Effective(Tenant, "customer", 2, "hash"));
    }
}
