using System.Globalization;
using System.Text;
using ErpCore.Infrastructure.Tenancy;
using ErpCore.Modules.Identity.Application;
using ErpCore.Modules.Identity.Contracts;
using ErpCore.Modules.Identity.Domain;
using ErpCore.Modules.Inventory.Contracts;
using ErpCore.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace ErpCore.Modules.Identity.Infrastructure;

/// <summary>
/// The company's employees. Row security keeps a query inside the company; the queries filter by it as well. The unique index on
/// company and user decides who wins when two requests give one user a record.
/// </summary>
internal sealed class EmployeeService(IdentityDbContext db, ITenantContext tenantContext, IWarehouseQuery warehouses)
    : IEmployeeAdmin, IEmployeeDirectory
{
    private TenantId Tenant => tenantContext.Current ?? throw new InvalidOperationException("Employees belong to a company; none is current.");

    public async Task<IReadOnlyList<EmployeeView>> ListAsync(CancellationToken cancellationToken)
    {
        var tenant = Tenant;
        var employees = await db.Employees.AsNoTracking()
            .Where(employee => employee.TenantId == tenant)
            .OrderBy(employee => employee.Name).ThenBy(employee => employee.Id)
            .ToListAsync(cancellationToken);
        return [.. employees.Select(View)];
    }

    public async Task<Result<EmployeeView>> CreateAsync(EmployeeInput input, CancellationToken cancellationToken)
    {
        if (StoredName(input.Name) is not { } name)
        {
            return Result.Failure<EmployeeView>(EmployeeErrors.NameInvalid);
        }

        if (await CheckLinksAsync(input.WarehouseId, input.UserId, cancellationToken) is { } refused)
        {
            return Result.Failure<EmployeeView>(refused);
        }

        return await SaveNewAsync(new Employee(Tenant, name, input.WarehouseId, input.UserId, input.IsActive ?? true), EmployeeErrors.UserTaken, cancellationToken);
    }

    public async Task<Result<EmployeeView>> UpdateAsync(Guid employeeId, EmployeeInput input, CancellationToken cancellationToken)
    {
        var tenant = Tenant;
        var id = new EmployeeId(employeeId);
        var employee = await db.Employees.SingleOrDefaultAsync(e => e.Id == id && e.TenantId == tenant, cancellationToken);
        if (employee is null)
        {
            return Result.Failure<EmployeeView>(EmployeeErrors.NotFound);
        }

        // A change replaces the record: a missing isActive must not bring a deactivated employee back.
        if (input.IsActive is not { } isActive)
        {
            return Result.Failure<EmployeeView>(EmployeeErrors.ActiveRequired);
        }

        if (StoredName(input.Name) is not { } name)
        {
            return Result.Failure<EmployeeView>(EmployeeErrors.NameInvalid);
        }

        // Only a changed link is checked: a member who has since left must not block a rename or the deactivation.
        var refused = await CheckLinksAsync(
            input.WarehouseId == employee.WarehouseId ? null : input.WarehouseId,
            input.UserId == employee.UserId ? null : input.UserId,
            cancellationToken);
        if (refused is not null)
        {
            return Result.Failure<EmployeeView>(refused);
        }

        employee.Change(name, input.WarehouseId, input.UserId, isActive);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (IsSecondRecordOfAUser(exception))
        {
            return Result.Failure<EmployeeView>(EmployeeErrors.UserTaken);
        }

        return Result.Success(View(employee));
    }

    public async Task<Result<EmployeeView>> CreateOwnAsync(string? name, CancellationToken cancellationToken)
    {
        if (tenantContext.UserId is not { } userId)
        {
            return Result.Failure<EmployeeView>(EmployeeErrors.NoUser);
        }

        if (StoredName(name) is not { } own)
        {
            return Result.Failure<EmployeeView>(EmployeeErrors.NameInvalid);
        }

        if (await OwnAsync(userId, cancellationToken) is not null)
        {
            return Result.Failure<EmployeeView>(EmployeeErrors.Exists);
        }

        return await SaveNewAsync(new Employee(Tenant, own, userId: userId), EmployeeErrors.Exists, cancellationToken);
    }

    public async Task<EmployeeSummary?> FindAsync(Guid employeeId, CancellationToken cancellationToken)
    {
        var tenant = Tenant;
        var id = new EmployeeId(employeeId);
        var employee = await db.Employees.AsNoTracking().SingleOrDefaultAsync(e => e.Id == id && e.TenantId == tenant, cancellationToken);
        return employee is null ? null : Summary(employee);
    }

    public async Task<Result<EmployeeSummary>> GetOrCreateOwnAsync(CancellationToken cancellationToken)
    {
        if (tenantContext.UserId is not { } userId)
        {
            return Result.Failure<EmployeeSummary>(EmployeeErrors.NoUser);
        }

        var own = await OwnAsync(userId, cancellationToken);
        if (own is null)
        {
            var email = await db.Users.Where(user => user.Id == userId).Select(user => user.Email ?? user.UserName).SingleOrDefaultAsync(cancellationToken);
            if (email is null)
            {
                return Result.Failure<EmployeeSummary>(EmployeeErrors.NoUser);
            }

            // Another first request of the same user may have saved between the read and here: its record is then the answer.
            var created = await SaveNewAsync(new Employee(Tenant, NameFrom(email), userId: userId), EmployeeErrors.Exists, cancellationToken);
            own = await OwnAsync(userId, cancellationToken)
                ?? throw new InvalidOperationException($"The own employee record was neither saved nor found: {created.Error?.Code}");
        }

        return own.IsActive
            ? Result.Success(Summary(own))
            : Result.Failure<EmployeeSummary>(EmployeeErrors.Inactive(own.Name));
    }

    private async Task<Employee?> OwnAsync(Guid userId, CancellationToken cancellationToken)
    {
        var tenant = Tenant;
        return await db.Employees.AsNoTracking().SingleOrDefaultAsync(e => e.TenantId == tenant && e.UserId == userId, cancellationToken);
    }

    /// <summary>Saved through the change tracker, so the audit trail has the row; a lost race on the unique index is an answer.</summary>
    private async Task<Result<EmployeeView>> SaveNewAsync(Employee employee, Error taken, CancellationToken cancellationToken)
    {
        var entry = db.Employees.Add(employee);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (IsSecondRecordOfAUser(exception))
        {
            entry.State = EntityState.Detached;
            return Result.Failure<EmployeeView>(taken);
        }

        return Result.Success(View(employee));
    }

    /// <summary>A null id is nothing to check. A revoked invitation never became a member.</summary>
    private async Task<Error?> CheckLinksAsync(Guid? warehouseId, Guid? userId, CancellationToken cancellationToken)
    {
        if (warehouseId is { } warehouse && !(await warehouses.GetNamesAsync([warehouse], cancellationToken)).ContainsKey(warehouse))
        {
            return EmployeeErrors.WarehouseUnknown;
        }

        if (userId is { } user)
        {
            var tenant = Tenant;
            var member = await db.Memberships.AnyAsync(
                m => m.TenantId == tenant && m.UserId == user && m.Status != MembershipStatus.Revoked, cancellationToken);
            if (!member)
            {
                return EmployeeErrors.UserNotMember;
            }
        }

        return null;
    }

    internal static bool IsSecondRecordOfAUser(DbUpdateException exception) =>
        exception.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation, ConstraintName: IdentityDbContext.EmployeeUserIndex };

    /// <summary>
    /// The name to store, or nothing: trimmed, not too long, with no control or format character (a NUL the database cannot hold, a
    /// direction override, a zero-width space) and with at least one letter, digit, punctuation mark or symbol to see.
    /// </summary>
    internal static string? StoredName(string? name)
    {
        var trimmed = name?.Trim();
        if (trimmed is not { Length: > 0 and <= Employee.MaxNameLength })
        {
            return null;
        }

        var visible = false;
        foreach (var rune in trimmed.EnumerateRunes())
        {
            var category = Rune.GetUnicodeCategory(rune);
            if (category == UnicodeCategory.Control)
            {
                return null;
            }

            if (category == UnicodeCategory.Format)
            {
                return null;
            }

            visible |= Rune.IsLetterOrDigit(rune) || Rune.IsPunctuation(rune) || Rune.IsSymbol(rune);
        }

        return visible ? trimmed : null;
    }

    private static string NameFrom(string email)
    {
        var name = email.Split('@')[0];
        return name.Length > Employee.MaxNameLength ? name[..Employee.MaxNameLength] : name;
    }

    private static EmployeeView View(Employee employee) =>
        new(employee.Id.Value, employee.Name, employee.WarehouseId, employee.UserId, employee.IsActive);

    private static EmployeeSummary Summary(Employee employee) => new(employee.Id.Value, employee.Name, employee.IsActive);
}
