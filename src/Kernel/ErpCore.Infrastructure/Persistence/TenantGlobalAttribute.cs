namespace ErpCore.Infrastructure.Persistence;

/// <summary>
/// Exempts a DbContext (or entity) from architecture rules 6 and 9 (strongly typed keys, tenant ownership).
/// Allowed only for the Identity/OpenIddict context, whose tables are framework-defined and global.
/// The architecture tests pin the exact set of exempt types.
/// </summary>
[AttributeUsage(AttributeTargets.Class, AllowMultiple = false, Inherited = false)]
public sealed class TenantGlobalAttribute : Attribute;
