using ErpCore.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace ErpCore.ArchitectureTests;

/// <summary>
/// Rule 9: every tenant-owned table has tenant_id and an RLS policy. This test covers the model (ITenantOwned);
/// the integration tests prove the policies against a real PostgreSQL.
/// </summary>
public sealed class TenantOwnershipTests
{
    [Fact]
    public void Every_entity_is_tenant_owned()
    {
        var violations = new List<string>();

        foreach (var (module, context, model) in ModelFactory.TenantOwnedModels())
        {
            violations.AddRange(model.GetEntityTypes()
                .Where(entity => !entity.IsOwned() && !Attribute.IsDefined(entity.ClrType, typeof(TenantGlobalAttribute)))
                .Where(entity => !typeof(ITenantOwned).IsAssignableFrom(entity.ClrType))
                .Select(entity => $"{module.Name}.{context.Name}: {entity.ClrType.Name} does not implement ITenantOwned"));
        }

        Assert.Empty(violations);
    }

    [Fact]
    public void TenantGlobal_exemptions_are_exactly_the_reviewed_set()
    {
        var exempt = Solution.ModuleImplementations
            .SelectMany(assembly => assembly.GetTypes())
            .Where(type => Attribute.IsDefined(type, typeof(TenantGlobalAttribute)))
            .Select(type => type.FullName)
            .Order(StringComparer.Ordinal);

        // A new exemption must be a deliberate edit of this test (and of docs/architecture.md).
        Assert.Equal(
            [
                "ErpCore.Modules.Audit.Domain.GlobalAuditEntry",
                "ErpCore.Modules.Identity.Domain.Tenant",
                "ErpCore.Modules.Identity.Infrastructure.IdentityDbContext",
            ],
            exempt);
    }
}
