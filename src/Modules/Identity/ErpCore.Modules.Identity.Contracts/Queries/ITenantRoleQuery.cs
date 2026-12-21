namespace ErpCore.Modules.Identity.Contracts;

/// <summary>The roles of the current company with their permissions: for administrators, and for tools that describe the company.</summary>
public interface ITenantRoleQuery
{
    Task<IReadOnlyList<TenantRole>> ListAsync(CancellationToken cancellationToken);
}

/// <summary>One role of the current company.</summary>
public sealed record TenantRole(Guid Id, string Name, IReadOnlyList<string> Permissions);
