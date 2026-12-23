using ErpCore.Infrastructure.Authorization;
using ErpCore.Infrastructure.Tenancy;
using ErpCore.Modules.Inventory.Contracts;

namespace ErpCore.Modules.Inventory.Application;

internal sealed class CostAccess(ITenantAccessResolver access, TenantContext tenant) : ICostAccess
{
    private Task<bool>? _canRead;

    public Task<bool> CanReadAsync(CancellationToken cancellationToken) =>
        _canRead ??= AuthorizationSetup.HasPermissionAsync(access, tenant, InventoryPermissions.CostRead, cancellationToken);
}
