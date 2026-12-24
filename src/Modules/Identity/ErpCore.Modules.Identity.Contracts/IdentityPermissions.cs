namespace ErpCore.Modules.Identity.Contracts;

/// <summary>What a member of a company may do: see and manage members, see the roles. Admin holds <c>*</c>, every permission.</summary>
public static class IdentityPermissions
{
    public const string MembersRead = "identity.members.read";

    public const string MembersManage = "identity.members.manage";

    public const string RolesRead = "identity.roles.read";

    /// <summary>The company's own profile and logo: what every document prints for the seller.</summary>
    public const string CompanyManage = "identity.company.manage";

    /// <summary>The company's display format: how its screens print numbers, money and dates.</summary>
    public const string FormatsManage = "identity.formats.manage";

    /// <summary>See the company's employees: every role that posts needs it to choose one.</summary>
    public const string EmployeesRead = "identity.employees.read";

    /// <summary>Add, rename, link and deactivate employees. A user with the read right may create their own record once.</summary>
    public const string EmployeesManage = "identity.employees.manage";

    /// <summary>Every permission of the module, for <c>AddPermissions</c>.</summary>
    public static IReadOnlyList<string> All { get; } = [MembersRead, MembersManage, RolesRead, CompanyManage, FormatsManage, EmployeesRead, EmployeesManage];
}

/// <summary>
/// Policy names of the token server's own session. The scheme name is a <c>static readonly</c> field, not a constant, so an
/// <c>[Authorize]</c> attribute names the policy instead.
/// </summary>
public static class IdentityPolicies
{
    /// <summary>Signed in through the account pages (the identity cookie), not through the SPA's session.</summary>
    public const string ApplicationSession = "identity-application-session";
}
