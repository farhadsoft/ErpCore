using ErpCore.SharedKernel;

namespace ErpCore.Infrastructure.Authorization;

/// <summary>
/// What a user may do in one company: whether they are an active member at all, and the permissions their roles grant.
/// <see cref="AllPermissions"/> stands for every permission, so a new permission needs no data migration for admins.
/// </summary>
public sealed record TenantAccess(bool IsActive, IReadOnlyCollection<string> Permissions)
{
    public const string AllPermissions = "*";

    /// <summary>No membership, or a disabled one.</summary>
    public static TenantAccess None { get; } = new(false, []) { Scope = DataScope.None };

    /// <summary>The locations the member is limited to; <c>*</c> is never limited.</summary>
    public DataScope Scope { get; init; } = DataScope.All;

    public bool Has(string permission) =>
        IsActive && (Permissions.Contains(AllPermissions, StringComparer.Ordinal) || Permissions.Contains(permission, StringComparer.Ordinal));
}

/// <summary>
/// The permissions of one user in one company, read from the database (never from a token). The question may be about anyone: the
/// identity of the request (<see cref="Tenancy.TenantContext"/>) is the same before and after the call.
/// </summary>
public interface ITenantAccessResolver
{
    ValueTask<TenantAccess> GetAsync(Guid userId, TenantId tenantId, CancellationToken cancellationToken);
}
