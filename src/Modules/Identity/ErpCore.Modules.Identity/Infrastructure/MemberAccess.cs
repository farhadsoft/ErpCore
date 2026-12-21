using ErpCore.Infrastructure.Authorization;

namespace ErpCore.Modules.Identity.Infrastructure;

/// <summary>
/// The one comparison of two sets of permissions that every write-side access guard uses (GH #690): what a caller may hand out, and
/// whose access a caller may change. Later access-control work extends these functions (an <c>implies</c> table in <see cref="Expand"/>,
/// scope and limits in <see cref="Dominates"/>) and never copies them.
/// </summary>
internal static class MemberAccess
{
    /// <summary>The permissions plus what they imply. Today only <c>*</c> implies anything: it implies every permission.</summary>
    public static IReadOnlySet<string> Expand(IEnumerable<string> permissions) =>
        new HashSet<string>(permissions, StringComparer.Ordinal);

    /// <summary>The wanted permissions the caller does not hold, in order. A holder of <c>*</c> holds everything.</summary>
    public static IReadOnlyList<string> Ungranted(IEnumerable<string> wanted, IEnumerable<string> held)
    {
        var callers = Expand(held);
        return callers.Contains(TenantAccess.AllPermissions)
            ? []
            : [.. Expand(wanted).Where(permission => !callers.Contains(permission)).Order(StringComparer.Ordinal)];
    }

    /// <summary>
    /// Whether the target's access lies within the caller's: the caller may then change it. A target holding <c>*</c> lies within the
    /// access of a caller who holds <c>*</c> only.
    /// </summary>
    public static bool Dominates(IEnumerable<string> caller, IEnumerable<string> target) => Ungranted(target, caller).Count == 0;
}
