using System.Globalization;
using System.Security.Cryptography;
using ErpCore.Infrastructure.Authorization;
using ErpCore.Infrastructure.Tenancy;
using ErpCore.Modules.Identity.Application;
using ErpCore.Modules.Identity.Contracts;
using ErpCore.Modules.Identity.Domain;
using ErpCore.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace ErpCore.Modules.Identity.Infrastructure;

/// <summary>
/// Workers without an email address (ERPCO-782): their accounts are made, and their first passwords given, by the company's
/// administrator. Whoever gives a password could sign in with it, so the rules are narrow: a new first password only for an account
/// this company made, which belongs nowhere else, has no address of its own and holds nothing the administrator does not; and no
/// worker may hold a role that administers the company or its members.
/// </summary>
internal sealed partial class MemberAdmin
{
    /// <summary>Workers of one company at one time; disabled ones do not count.</summary>
    internal const int MaxWorkers = 200;

    /// <summary>Workers one company may create in one day of its own time zone.</summary>
    internal const int MaxWorkersPerDay = 30;

    /// <summary>A role with any of these is held only by a person who signs in with an email address.</summary>
    private static readonly string[] EmailOnlyPermissions =
        [TenantAccess.AllPermissions, IdentityPermissions.MembersManage, IdentityPermissions.CompanyManage];

    public async Task<Result<GivenPassword>> CreateWorkerAsync(CreateWorkerRequest request, Guid actingUserId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        var tenant = Current;
        var personName = request.PersonName.Trim();
        var name = SignInNames.Fold(request.UserName);
        var roleNames = request.Roles.Distinct(StringComparer.Ordinal).ToList();
        var shops = (request.WarehouseIds ?? []).Distinct().ToList();
        var now = clock.UtcNow;

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        // Under the company lock the limits and "is the name free" stay true until the commit.
        await db.LockCompanyRowAsync(tenant, cancellationToken);
        var company = await db.Tenants.SingleAsync(candidate => candidate.Id == tenant, cancellationToken);
        var zone = CompanyTime.Effective(company.CountryCode, company.TimeZone);

        // Everything that is wrong, all at once, so one correction is enough.
        var faults = new List<WorkerFault>();
        if (personName.Length == 0)
        {
            faults.Add(new("personName", "identity.person_name_empty", "First and last name: empty. Type the worker's name."));
        }
        else if (personName.Length > Employee.MaxNameLength)
        {
            faults.Add(new("personName", "identity.person_name_length", $"First and last name: more than {Employee.MaxNameLength} characters. Shorten it."));
        }
        else if (EmployeeService.StoredName(personName) is null)
        {
            // The same rule as for every employee name: documents and lists show it.
            faults.Add(new(
                "personName",
                "identity.person_name_characters",
                "First and last name: it has hidden or control characters, or nothing to see. Delete it and type the name again."));
        }

        // Each character that cannot be used, once: by runes, so one written with two UTF-16 units is shown whole.
        var wrong = name.EnumerateRunes()
            .Where(rune => !(rune.IsAscii && (char.IsAsciiLetterOrDigit((char) rune.Value) || (char) rune.Value is '.' or '_' or '-')))
            .Distinct()
            .Select(rune => rune.ToString())
            .ToList();
        if (wrong.Count > 0)
        {
            faults.Add(new(
                "userName",
                "identity.user_name_character",
                $"User name: {string.Join(", ", wrong.Select(character => $"“{character}”"))} cannot be used. Type a–z, digits, dot, underscore, hyphen.",
                string.Join(", ", wrong)));
        }

        if (name.Length is < SignInNames.MinWorkerNameLength or > SignInNames.MaxWorkerNameLength)
        {
            faults.Add(new("userName", "identity.user_name_length", "User name: it must have 3–32 characters."));
        }
        else if (SignInNames.IsWorkerName(name)
            && company.SignInCode is { } existing
            && await users.FindByNameAsync(SignInNames.Full(name, existing)) is not null)
        {
            faults.Add(new("userName", "identity.user_name_taken", $"User name: “{name}” is already taken in your company. Type another.", name));
        }

        var roles = await db.TenantRoles.Where(role => role.TenantId == tenant && roleNames.Contains(role.Name)).ToListAsync(cancellationToken);
        var roleIds = roles.Select(role => role.Id).ToList();
        if (roleNames.Count == 0)
        {
            faults.Add(new("roles", "identity.roles_empty", "Roles: none is chosen. Tick at least one."));
        }
        else if (roles.Count != roleNames.Count)
        {
            faults.Add(new("roles", "identity.role_not_found", "Roles: one of the chosen roles does not exist in this company. Load the page again and tick the roles."));
        }

        foreach (var role in await EmailOnlyRolesAsync(roles, tenant, cancellationToken))
        {
            faults.Add(new(
                "roles",
                "identity.role_needs_email",
                $"Role {role}: only a person who signs in with an email address may have it. Untick it, or invite the person by email.",
                role));
        }

        if (await UngrantedAsync(roleIds, tenant, actingUserId, cancellationToken) is { Count: > 0 } unheld)
        {
            faults.Add(new(
                "roles",
                UnheldPermission,
                $"Roles: you do not hold {string.Join(", ", unheld)} yourself. Untick the role that gives it, or ask an administrator who holds it."));
        }

        if (await ScopeRefusalAsync(request.RestrictLocations, await GrantsAllAsync(roleIds, tenant, cancellationToken), shops, cancellationToken) is { } scope)
        {
            faults.Add(new("warehouseIds", scope.Code, scope.Message));
        }

        // The lowest price the worker may sell at, chosen on the same form (decision 193); the same rules as when it is set later.
        if (request.SellingLimit is { } asked)
        {
            if (!MembershipSellingLimit.IsValidPercent(asked.MaxDiscountPercent))
            {
                faults.Add(new("maxDiscountPercent", "identity.max_discount_invalid", "Largest discount: type 0 to 100 with at most 2 decimals."));
            }

            // The query leaves the cost list out, so naming it is the same answer as naming one that does not exist.
            if (asked.PriceListId is { } list && await priceLists.FindAsync(list, cancellationToken) is null)
            {
                faults.Add(new("priceListId", "identity.price_list_not_found", "Price list: it does not exist in this company. Choose another one."));
            }
        }

        var workers =
            from membership in db.Memberships
            join account in db.Users on membership.UserId equals account.Id
            where membership.TenantId == tenant && account.WorkerOfTenantId == tenant
            select membership;
        var dayStart = CompanyTime.StartOfDayUtc(CompanyTime.Today(now, zone), zone);
        if (await workers.CountAsync(membership => membership.CreatedAt >= dayStart, cancellationToken) >= MaxWorkersPerDay)
        {
            faults.Add(new(string.Empty, "identity.worker_daily_limit", $"{MaxWorkersPerDay} workers were created today. Continue tomorrow."));
        }

        if (await workers.CountAsync(membership => membership.Status != MembershipStatus.Disabled, cancellationToken) >= MaxWorkers)
        {
            faults.Add(new(
                string.Empty,
                "identity.worker_limit",
                $"The company already has {MaxWorkers} workers. Disable one who no longer works to add another."));
        }

        if (faults.Count > 0)
        {
            return Result.Failure<GivenPassword>(Refusal(faults));
        }

        var code = company.SignInCode ?? await NewSignInCodeAsync(cancellationToken);
        company.SetSignInCode(code);

        var user = AppUser.CreateWorker(tenant, SignInNames.Full(name, code));
        var first = SetFirstPassword(user, actingUserId, now);
        var created = await users.CreateAsync(user);
        if (!created.Succeeded)
        {
            return Result.Failure<GivenPassword>(new Error("identity.user_name_taken", string.Join(" ", created.Errors.Select(error => error.Description))));
        }

        var added = new TenantMembership(user.Id, tenant, MembershipStatus.Active, actingUserId, now);
        db.Memberships.Add(added);
        db.MembershipRoles.AddRange(roles.Select(role => new MembershipRole(tenant, added.Id, role.Id)));
        if (request.RestrictLocations)
        {
            await WriteScopeAsync(tenant, added.Id, restrictLocations: true, shops, cancellationToken);
        }

        if (request.SellingLimit is { } selling)
        {
            await WriteSellingLimitAsync(tenant, added.Id, selling, cancellationToken);
        }

        // Their employee record, in the same step: the person's name is what documents and lists show.
        db.Employees.Add(new Employee(tenant, personName, request.RestrictLocations && shops.Count == 1 ? shops[0] : null, user.Id));
        await db.SaveChangesAsync(cancellationToken);
        await audit.WriteAsync(
            [
                IdentityAuditEvents.Worker("worker_created", user.Id, tenant, actingUserId, http.HttpContext, now),
                IdentityAuditEvents.Worker("password_given", user.Id, tenant, actingUserId, http.HttpContext, now),
            ],
            db,
            cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        await AccessCache.InvalidateAsync(cache, user.Id, tenant, cancellationToken);

        return Result.Success(new GivenPassword(added.Id.Value, personName, user.SignInName, first, ValidUntil(now, zone)));
    }

    public async Task<Result<GivenPassword>> GiveFirstPasswordAsync(Guid membershipId, Guid actingUserId, CancellationToken cancellationToken)
    {
        var tenant = Current;
        var id = new TenantMembershipId(membershipId);
        var now = clock.UtcNow;

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await LockCompanyAsync(tenant, cancellationToken);

        var membership = await db.Memberships.SingleOrDefaultAsync(m => m.Id == id && m.TenantId == tenant, cancellationToken);
        if (membership is null)
        {
            return Result.Failure<GivenPassword>(MemberNotFound);
        }

        var user = await db.Users.SingleAsync(candidate => candidate.Id == membership.UserId, cancellationToken);
        if (membership.UserId == actingUserId)
        {
            return Result.Failure<GivenPassword>(new Error(
                "identity.cannot_reset_own_password",
                $"{user.SignInName}: no new password was given, because this is your own account. To change your password, use “Forgot your password?” on the sign-in page."));
        }

        if (user.WorkerOfTenantId != tenant || user.Email is not null || user.EmailConfirmed
            || await BelongsElsewhereAsync(user.Id, tenant, cancellationToken))
        {
            return Result.Failure<GivenPassword>(new Error(
                "identity.worker_password_not_allowed",
                $"{user.SignInName}: no new password was given. This account was not created by your company, or it has its own email; its owner resets it."));
        }

        if (membership.Status != MembershipStatus.Active)
        {
            return Result.Failure<GivenPassword>(new Error(
                "identity.member_disabled",
                $"{user.SignInName}: no new password was given. The member is disabled and cannot be enabled again. If they work here again, create a new worker with another user name."));
        }

        if (!await DominatesAsync(actingUserId, id, tenant, cancellationToken))
        {
            return Result.Failure<GivenPassword>(HigherMember);
        }

        var first = SetFirstPassword(user, actingUserId, now);

        // Every session and token ends with the old password, and a lockout from failed attempts is lifted.
        var ended = await sessions.RevokeUserAsync(user.Id, cancellationToken);
        user.LockoutEnd = null;
        user.AccessFailedCount = 0;
        // The one way this fails here is that the account changed since it was read, outside the company lock: a sign-in.
        if (!(await users.UpdateSecurityStampAsync(user)).Succeeded)
        {
            return Result.Failure<GivenPassword>(new Error(
                "identity.member_changed",
                $"{user.SignInName}: no new password was given, because the account changed at the same moment. Try again."));
        }

        var company = await db.Tenants.AsNoTracking().SingleAsync(candidate => candidate.Id == tenant, cancellationToken);
        var personName = await db.Employees
            .Where(employee => employee.TenantId == tenant && employee.UserId == user.Id)
            .Select(employee => employee.Name)
            .SingleOrDefaultAsync(cancellationToken);
        await audit.WriteAsync(
            [
                IdentityAuditEvents.Worker("password_given", user.Id, tenant, actingUserId, http.HttpContext, now),
                IdentityAuditEvents.Session("revoked_all", "userId", user.Id, ended, actingUserId, tenant.Value, http.HttpContext, now),
            ],
            db,
            cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        limits.ClearFailures(user.Id.ToString());

        var zone = CompanyTime.Effective(company.CountryCode, company.TimeZone);
        return Result.Success(new GivenPassword(membershipId, personName ?? string.Empty, user.SignInName, first, ValidUntil(now, zone)));
    }

    public async Task<string?> SignInCodeAsync(CancellationToken cancellationToken)
    {
        var tenant = Current;
        return await db.Tenants.Where(company => company.Id == tenant).Select(company => company.SignInCode).SingleAsync(cancellationToken);
    }

    private const string UnheldPermission = "identity.cannot_grant_unheld_permission";

    /// <summary>One refusal for all faults: the code of the gravest one, every message, and the faults one by one for the form.</summary>
    private static Error Refusal(List<WorkerFault> faults) => new(
        faults.Exists(fault => fault.Code == UnheldPermission) ? UnheldPermission : faults[0].Code,
        string.Join(" ", faults.Select(fault => fault.Message)),
        faults.GroupBy(fault => fault.Field, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => (IReadOnlyList<string>) [.. group.Select(fault => fault.Message)], StringComparer.Ordinal),
        new Dictionary<string, object?>(StringComparer.Ordinal) { ["faults"] = faults });

    /// <summary>Gives the account a new first password and returns it; it is stored only as a hash and cannot be read again.</summary>
    private string SetFirstPassword(AppUser user, Guid actingUserId, DateTimeOffset now)
    {
        var first = WorkerPassword.NewFirst();
        user.PasswordHash = users.PasswordHasher.HashPassword(user, WorkerPassword.Canonical(first));
        user.FirstPasswordGiven(actingUserId, now);
        return first;
    }

    private static DateOnly ValidUntil(DateTimeOffset given, string zone) =>
        CompanyTime.Today(given, zone).AddDays(WorkerPassword.FirstPasswordDays);

    /// <summary>A code no other company has; the unique index holds it so.</summary>
    private async Task<string> NewSignInCodeAsync(CancellationToken cancellationToken)
    {
        string code;
        do
        {
            code = RandomNumberGenerator.GetInt32(0, 1_000_000).ToString("D6", CultureInfo.InvariantCulture);
        }
        while (await db.Tenants.AnyAsync(company => company.SignInCode == code, cancellationToken));

        return code;
    }

    /// <summary>
    /// Whether the account is a member of another company too. Row-level security hides those rows from this company, so they are
    /// read in a scope of its own, as the user themselves.
    /// </summary>
    private async Task<bool> BelongsElsewhereAsync(Guid userId, TenantId tenant, CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<TenantContext>().UserId = userId;
        return await scope.ServiceProvider.GetRequiredService<IdentityDbContext>()
            .Memberships.AnyAsync(membership => membership.UserId == userId && membership.TenantId != tenant, cancellationToken);
    }

    /// <summary>Which of the roles only a person with an email address may hold, by name.</summary>
    private async Task<IReadOnlyList<string>> EmailOnlyRolesAsync(List<Role> roles, TenantId tenant, CancellationToken cancellationToken)
    {
        var ids = roles.Select(role => role.Id).ToList();
        var administering = await db.RolePermissions
            .Where(granted => granted.TenantId == tenant && ids.Contains(granted.RoleId) && EmailOnlyPermissions.Contains(granted.Permission))
            .Select(granted => granted.RoleId)
            .Distinct()
            .ToListAsync(cancellationToken);

        return [.. roles.Where(role => administering.Contains(role.Id)).Select(role => role.Name).Order(StringComparer.Ordinal)];
    }

    /// <summary>
    /// What the member list shows of each worker: their name, who gave the password and when, whether it is still unused, and whether
    /// the caller may give a new one. <see cref="GiveFirstPasswordAsync"/> checks all of it again.
    /// </summary>
    private async Task<Dictionary<Guid, MemberWorker>> WorkersAsync(CancellationToken cancellationToken)
    {
        var tenant = Current;
        var workers = await (
                from membership in db.Memberships
                join user in db.Users on membership.UserId equals user.Id
                where membership.TenantId == tenant && user.WorkerOfTenantId == tenant
                select new { membership.Id, membership.UserId, membership.Status, user.MustChangePassword, user.PasswordGivenAt, user.PasswordGivenBy })
            .ToListAsync(cancellationToken);
        if (workers.Count == 0)
        {
            return [];
        }

        var people = workers.Select(worker => worker.UserId)
            .Concat(workers.Where(worker => worker.PasswordGivenBy is not null).Select(worker => worker.PasswordGivenBy!.Value))
            .Distinct()
            .ToList();
        var employeeNames = await db.Employees
            .Where(employee => employee.TenantId == tenant && employee.UserId != null && people.Contains(employee.UserId.Value))
            .ToDictionaryAsync(employee => employee.UserId!.Value, employee => employee.Name, cancellationToken);
        var accounts = await db.Users
            .Where(user => people.Contains(user.Id))
            .Select(user => new { user.Id, user.Email, user.UserName })
            .ToDictionaryAsync(user => user.Id, user => user.Email ?? user.UserName, cancellationToken);
        var company = await db.Tenants.AsNoTracking().SingleAsync(candidate => candidate.Id == tenant, cancellationToken);
        var zone = CompanyTime.Effective(company.CountryCode, company.TimeZone);

        var caller = tenantContext.UserId;
        var held = caller is { } callerId ? await HeldAsync(callerId, tenant, cancellationToken) : [];
        var manages = MemberAccess.Ungranted([IdentityPermissions.MembersManage], held).Count == 0;
        var ids = workers.Select(worker => worker.Id).ToList();
        var permissions = (await (
                    from link in db.MembershipRoles
                    join granted in db.RolePermissions on link.RoleId equals granted.RoleId
                    where link.TenantId == tenant && ids.Contains(link.MembershipId)
                    select new { link.MembershipId, granted.Permission })
                .ToListAsync(cancellationToken))
            .ToLookup(row => row.MembershipId, row => row.Permission);

        return workers.ToDictionary(
            worker => worker.UserId,
            worker => new MemberWorker(
                employeeNames.GetValueOrDefault(worker.UserId),
                worker.PasswordGivenBy is { } by ? employeeNames.GetValueOrDefault(by) ?? accounts.GetValueOrDefault(by) : null,
                worker.PasswordGivenAt,
                worker.MustChangePassword,
                worker.MustChangePassword && worker.PasswordGivenAt is { } given ? ValidUntil(given, zone) : null,
                manages && worker.Status == MembershipStatus.Active && worker.UserId != caller
                    && MemberAccess.Dominates(held, permissions[worker.Id])));
    }
}
