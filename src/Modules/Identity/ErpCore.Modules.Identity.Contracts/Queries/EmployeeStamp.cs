using ErpCore.SharedKernel;

namespace ErpCore.Modules.Identity.Contracts;

/// <summary>
/// Decides which employee a document is stamped with (plan employee-on-document rev 3, server rules 1, 1a and 2). A posting module
/// calls it once, before its command transaction, and copies the answer's id and name onto the document.
/// </summary>
public static class EmployeeStamp
{
    /// <summary>The employee is not in this company.</summary>
    public const string UnknownCode = "identity.employee_unknown";

    /// <summary>The employee exists and is not active; the web asks the user to choose another.</summary>
    public const string InactiveCode = "identity.employee_inactive";

    /// <summary>
    /// A request without an employee gets the signed-in user's own one (made on first use). A chosen employee must belong to the
    /// current company and be active; the directory only answers for the current company, so another company's id is "unknown".
    /// </summary>
    public static async Task<Result<EmployeeSummary>> ResolveAsync(
        IEmployeeDirectory directory,
        Guid? requested,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(directory);

        if (requested is not { } id)
        {
            return await directory.GetOrCreateOwnAsync(cancellationToken);
        }

        var found = await directory.FindAsync(id, cancellationToken);
        if (found is null)
        {
            return Result.Failure<EmployeeSummary>(new Error(UnknownCode, "The company has no such employee."));
        }

        return found.IsActive
            ? Result.Success(found)
            : Result.Failure<EmployeeSummary>(new Error(InactiveCode, $"The employee {found.Name} is not active. Choose another one."));
    }
}
