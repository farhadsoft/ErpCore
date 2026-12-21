using ErpCore.SharedKernel;

namespace ErpCore.Modules.Identity.Application;

/// <summary>Memberships as the token server needs them: which company a login belongs to, and whether a token may be issued for one.</summary>
internal interface IMembershipDirectory
{
    /// <summary>
    /// The company a login uses: <paramref name="requested"/> when it is an active membership of <paramref name="userId"/>, else
    /// the user's oldest active membership. <c>null</c> when there is none.
    /// </summary>
    Task<TenantId?> PickLoginTenantAsync(Guid userId, Guid? requested, CancellationToken cancellationToken);

    /// <summary>Reads straight from the database, without the access cache: a disabled member must lose access at once.</summary>
    Task<bool> IsActiveAsync(Guid userId, TenantId tenantId, CancellationToken cancellationToken);

    /// <summary>The companies the user is an active member of, by name: what the tenant switcher lists.</summary>
    Task<IReadOnlyList<TenantSummary>> ListTenantsAsync(Guid userId, CancellationToken cancellationToken);

    /// <summary>
    /// How long a sign-in lasts in the company, in hours, from the moment the password was entered (GH #6, T78-08): the default when
    /// the company is not found.
    /// </summary>
    Task<int> SessionLifetimeHoursAsync(TenantId tenantId, CancellationToken cancellationToken);
}

/// <summary>A company the user may switch to.</summary>
internal sealed record TenantSummary(TenantId Id, string Name);
