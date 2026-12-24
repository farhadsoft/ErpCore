using ErpCore.SharedKernel;

namespace ErpCore.Modules.Identity.Contracts;

/// <summary>
/// The current company's employees, for a module that stamps a name on a document. Identity owns the table: other modules never write
/// it, they call <see cref="GetOrCreateOwnAsync"/> before their own command transaction.
/// </summary>
public interface IEmployeeDirectory
{
    /// <summary>The employee with this id in the current company, active or not; null when the company has none.</summary>
    Task<EmployeeSummary?> FindAsync(Guid employeeId, CancellationToken cancellationToken);

    /// <summary>
    /// The signed-in user's own employee. A user with no record gets one, named by the part of the e-mail address before "@". Two
    /// first calls at once leave one record and both answer it. An inactive own record is refused
    /// (<c>identity.employee_inactive</c>): it is never answered and no second record is made. The record is saved on Identity's own
    /// connection, so it stays when the caller's command fails later.
    /// </summary>
    Task<Result<EmployeeSummary>> GetOrCreateOwnAsync(CancellationToken cancellationToken);
}

/// <summary>One employee as another module sees it.</summary>
public sealed record EmployeeSummary(Guid Id, string Name, bool IsActive);
