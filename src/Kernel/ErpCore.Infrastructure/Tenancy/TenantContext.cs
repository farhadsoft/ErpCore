using ErpCore.SharedKernel;

namespace ErpCore.Infrastructure.Tenancy;

/// <summary>Scoped holder of the current tenant and user; the tenant middleware fills it from the <c>tenant_id</c> and <c>sub</c> claims.</summary>
public sealed class TenantContext : ITenantContext
{
    public TenantId? Current { get; set; }

    public Guid? UserId { get; set; }
}
