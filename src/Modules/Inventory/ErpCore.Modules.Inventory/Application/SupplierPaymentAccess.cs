using ErpCore.Infrastructure.Authorization;
using ErpCore.Infrastructure.Tenancy;
using ErpCore.Modules.Payments.Contracts;

namespace ErpCore.Modules.Inventory.Application;

/// <summary>
/// Whether the caller may open the list of payments to suppliers. That list also refuses a member limited to some warehouses, and so does
/// the cancel of a receipt, the one place that asks.
/// </summary>
internal sealed class SupplierPaymentAccess(ITenantAccessResolver access, TenantContext tenant)
{
    public Task<bool> CanReadAsync(CancellationToken cancellationToken) =>
        AuthorizationSetup.HasPermissionAsync(access, tenant, PaymentsPermissions.Out, cancellationToken);
}
