using ErpCore.SharedKernel;

namespace ErpCore.Modules.Identity.Domain;

internal static class EmployeeErrors
{
    public const string NotFoundCode = "identity.employee_not_found";
    public const string ExistsCode = "identity.employee_exists";
    public const string UserTakenCode = "identity.employee_user_taken";
    public const string NoUserCode = "identity.employee_no_user";

    public static Error NameInvalid => new("identity.employee_name_invalid", $"Enter a visible name of at most {Employee.MaxNameLength} characters, with no hidden or control characters.");

    public static Error ActiveRequired => new("identity.employee_active_required", "Say whether the employee is active (isActive).");

    public static Error NotFound => new(NotFoundCode, "The company has no such employee.");

    public static Error Exists => new(ExistsCode, "You already have an employee record.");

    public static Error UserTaken => new(UserTakenCode, "Another employee already has this sign-in.");

    public static Error UserNotMember => new("identity.employee_user_not_member", "The sign-in is not a member of this company.");

    public static Error WarehouseUnknown => new("identity.employee_warehouse_unknown", "The company has no such shop or warehouse.");

    public static Error NoUser => new(NoUserCode, "The request names no signed-in user.");

    public static Error Inactive(string name) => new("identity.employee_inactive", $"The employee {name} is not active. Choose another one.");
}
