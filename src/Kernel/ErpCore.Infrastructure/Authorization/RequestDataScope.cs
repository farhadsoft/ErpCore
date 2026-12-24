using ErpCore.Infrastructure.Tenancy;
using Microsoft.AspNetCore.Http;

namespace ErpCore.Infrastructure.Authorization;

/// <summary>Reads the caller's scope where the permissions come from: the cached access of the member in the current company.</summary>
internal sealed class RequestDataScope(ITenantAccessResolver access, TenantContext tenant, IHttpContextAccessor http) : IDataScope
{
    public async ValueTask<DataScope> GetAsync(CancellationToken cancellationToken)
    {
        // No request: a message handler or seeding, which works for the company and not for one member.
        if (http.HttpContext is null)
        {
            return DataScope.All;
        }

        if (tenant is not { Current: { } tenantId, UserId: { } userId })
        {
            return DataScope.None;
        }

        var granted = await access.GetAsync(userId, tenantId, cancellationToken);
        return granted.IsActive ? granted.Scope : DataScope.None;
    }
}
