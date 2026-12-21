using ErpCore.SharedKernel;

namespace ErpCore.Infrastructure.Tenancy;

/// <summary>
/// The tenant and user the current unit of work runs for. A <c>null</c> tenant means no tenant: row-level security then returns no rows.
/// The user is published too, so a user can read their own memberships before any tenant is chosen.
/// </summary>
public interface ITenantContext
{
    TenantId? Current { get; }

    Guid? UserId { get; }
}
