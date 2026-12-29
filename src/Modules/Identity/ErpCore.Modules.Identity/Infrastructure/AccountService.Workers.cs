using System.Globalization;
using System.Security.Cryptography;
using ErpCore.Modules.Identity.Contracts;
using ErpCore.Modules.Identity.Domain;
using ErpCore.SharedKernel;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;

namespace ErpCore.Modules.Identity.Infrastructure;

/// <summary>
/// Signing in without an email address (ERPCO-782): finding a worker by user name, and the step from the first password to their own.
/// <para>
/// Between the two pages nobody is signed in. The first page hands the second a ticket, protected with the server's keys, good for
/// ten minutes and bound to the account's security stamp: a new first password, or the password once set, makes it useless.
/// </para>
/// </summary>
internal sealed partial class AccountService
{
    private const string TicketPurpose = "ErpCore.Identity.OwnPassword";

    private static readonly TimeSpan TicketLifetime = TimeSpan.FromMinutes(10);

    private static readonly Error FirstPasswordExpired = new(
        "identity.first_password_expired",
        "The first password has expired. Ask your administrator for a new first password.");

    private static readonly Error AccountDisabled = new(
        "identity.worker_disabled",
        "Your password was not saved: your account is disabled. Ask your administrator.");

    private static readonly Error TicketNotGood = new(
        "identity.first_password_step_expired",
        "This step is not valid any more. Sign in again with the first password.");

    public async Task<string?> RememberedCodeToShowAsync(string? rememberedCode, CancellationToken cancellationToken) =>
        SignInNames.IsCompanyCode(rememberedCode) && (await CompanyCodesAsync(cancellationToken)).Count > 1 ? rememberedCode : null;

    public async Task<string?> OwnPasswordNameAsync(string? ticket, CancellationToken cancellationToken) =>
        (await ReadTicketAsync(ticket))?.UserName;

    public async Task<Result<OwnPasswordOutcome>> ChooseOwnPasswordAsync(string? ticket, string newPassword, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(newPassword);

        var user = await ReadTicketAsync(ticket);
        if (user is not { WorkerOfTenantId: { } company, UserName: { } signInName } || await FirstPasswordExpiredAsync(user, cancellationToken))
        {
            return Result.Failure<OwnPasswordOutcome>(TicketNotGood);
        }

        var faults = WorkerPassword.Faults(newPassword, SignInNames.NamePart(signInName)).ToList();
        if (newPassword.Length <= WorkerPassword.MaxLength && await userManager.CheckPasswordAsync(user, WorkerPassword.Canonical(newPassword)))
        {
            faults.Add(PasswordFault.SameAsFirst);
        }

        var code = CompanyCodeOf(user);
        if (faults.Count > 0)
        {
            return Result.Success(new OwnPasswordOutcome(signInName, code, faults));
        }

        // The connection publishes the company when it opens: the membership is read and the trail row written under it.
        var previousTenant = tenantContext.Current;
        tenantContext.Current = company;
        try
        {
            await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

            // The same lock as a new first password or a disabling takes, so neither slips in between the check and the save.
            await db.LockCompanyRowAsync(company, cancellationToken);
            if (!await db.Memberships.AnyAsync(
                membership => membership.UserId == user.Id && membership.TenantId == company && membership.Status == MembershipStatus.Active,
                cancellationToken))
            {
                // Signing in again would only lead here again, so the answer says who can help. The ticket proves the first password.
                return Result.Failure<OwnPasswordOutcome>(AccountDisabled);
            }

            user.PasswordHash = userManager.PasswordHasher.HashPassword(user, newPassword);
            user.OwnPasswordChosen();

            // Saves the hash too; a second submit of the same ticket loses on the concurrency stamp.
            if (!(await userManager.UpdateSecurityStampAsync(user)).Succeeded)
            {
                return Result.Failure<OwnPasswordOutcome>(TicketNotGood);
            }

            await sink.WriteAsync(
                [IdentityAuditEvents.Worker("password_chosen", user.Id, company, user.Id, http.HttpContext, clock.UtcNow)],
                db,
                cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }
        finally
        {
            tenantContext.Current = previousTenant;
        }

        await signInManager.SignInAsync(user, isPersistent: true);
        return Result.Success(new OwnPasswordOutcome(signInName, code, []));
    }

    /// <summary>
    /// The account the typed text names, and what its failures are counted under when there is none. An address is looked up as
    /// before; a worker's name is completed with the company code and looked up as a user name.
    /// </summary>
    private async Task<(AppUser? User, string Counted)> FindForSignInAsync(string typed, string? rememberedCode, CancellationToken cancellationToken)
    {
        if (SignInNames.IsEmail(typed) || !SignInNames.TryParseWorker(typed, out var name, out var code))
        {
            return (await userManager.FindByEmailAsync(typed), typed);
        }

        if (code is null)
        {
            var codes = await CompanyCodesAsync(cancellationToken);
            code = codes.Count == 1 ? codes[0]
                : SignInNames.IsCompanyCode(rememberedCode) ? rememberedCode
                : null;
        }

        if (code is null)
        {
            return (null, name);
        }

        var full = SignInNames.Full(name, code);
        var user = await userManager.FindByNameAsync(full);
        if (user is { IsWorker: true })
        {
            return (user, full);
        }

        // An address made before one needed a dot after "@" still signs in.
        return (typed.Contains('@', StringComparison.Ordinal) ? await userManager.FindByEmailAsync(typed) : null, full);
    }

    /// <summary>The codes of at most two companies: enough to tell an installation with one company from the others.</summary>
    private Task<List<string?>> CompanyCodesAsync(CancellationToken cancellationToken) =>
        db.Tenants.AsNoTracking().Select(tenant => tenant.SignInCode).Take(2).ToListAsync(cancellationToken);

    private static string? CompanyCodeOf(AppUser user) =>
        user.IsWorker && user.UserName is { } signInName && SignInNames.TryParseWorker(signInName, out _, out var code) ? code : null;

    private async Task<bool> FirstPasswordExpiredAsync(AppUser user, CancellationToken cancellationToken)
    {
        if (user is not { MustChangePassword: true, WorkerOfTenantId: { } company, PasswordGivenAt: { } given })
        {
            return false;
        }

        var tenant = await db.Tenants.AsNoTracking().SingleAsync(candidate => candidate.Id == company, cancellationToken);
        var zone = CompanyTime.Effective(tenant.CountryCode, tenant.TimeZone);
        return CompanyTime.Today(clock.UtcNow, zone) > CompanyTime.Today(given, zone).AddDays(WorkerPassword.FirstPasswordDays);
    }

    private async Task<string> OwnPasswordTicketAsync(AppUser user) =>
        dataProtection.CreateProtector(TicketPurpose).ToTimeLimitedDataProtector()
            .Protect($"{user.Id.ToString("N", CultureInfo.InvariantCulture)}|{await userManager.GetSecurityStampAsync(user)}", TicketLifetime);

    /// <summary>The worker a ticket is for, while it still may be used.</summary>
    private async Task<AppUser?> ReadTicketAsync(string? ticket)
    {
        if (string.IsNullOrEmpty(ticket))
        {
            return null;
        }

        string[] parts;
        try
        {
            parts = dataProtection.CreateProtector(TicketPurpose).ToTimeLimitedDataProtector().Unprotect(ticket).Split('|', 2);
        }
        catch (CryptographicException)
        {
            return null;
        }

        var user = parts.Length == 2 ? await userManager.FindByIdAsync(parts[0]) : null;
        return user is { IsWorker: true, MustChangePassword: true }
            && !await userManager.IsLockedOutAsync(user)
            && string.Equals(parts[1], await userManager.GetSecurityStampAsync(user), StringComparison.Ordinal)
                ? user
                : null;
    }
}
