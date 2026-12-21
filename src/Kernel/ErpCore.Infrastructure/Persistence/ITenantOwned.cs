using ErpCore.SharedKernel;

namespace ErpCore.Infrastructure.Persistence;

/// <summary>An entity stored in a tenant-owned table: it has a <c>tenant_id</c> column and a row-level security policy (architecture rule 9).</summary>
public interface ITenantOwned
{
    TenantId TenantId { get; }
}
