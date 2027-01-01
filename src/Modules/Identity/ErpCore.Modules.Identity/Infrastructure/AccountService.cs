using System.Text;
using System.Text.RegularExpressions;
using ErpCore.Infrastructure.Auditing;
using ErpCore.Infrastructure.RateLimiting;
using ErpCore.Infrastructure.Tenancy;
using ErpCore.Modules.Audit.Contracts;
using ErpCore.Modules.Identity.Application;
using ErpCore.Modules.Identity.Contracts;
using ErpCore.Modules.Identity.Domain;
using ErpCore.SharedKernel;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Caching.Hybrid;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace ErpCore.Modules.Identity.Infrastructure;

/// <summary>
/// The account use cases. They live in <c>Infrastructure</c> because they work on the DbContext and on ASP.NET Core Identity,
/// which <c>Application</c> may not reference; the public port is <see cref="IAccountService"/>.
/// </summary>
internal sealed partial class AccountService(
    IdentityDbContext db,
    UserManager<AppUser> userManager,
    SignInManager<AppUser> signInManager,
    TenantContext tenantContext,
    IClock clock,
    IErpEmailSender emailSender,
    HybridCache cache,
    IOptions<InvitationOptions> invitationOptions,
    IAuditTrail audit,
    IAuditSink sink,
    IHttpContextAccessor http,
    IOptions<SessionAuditOptions> sessionAudit,
    IServiceScopeFactory scopes,
    HostSessionRevoker sessions,
    AuthRateLimits limits,
    IDataProtectionProvider dataProtection,
    IEnumerable<ICompanyCreating> companyCreating,
    IEnumerable<ICompanyCreatedHandler> companyCreated,
    ILogger<AccountService> logger) : IAccountService
{
    private const int MaxCompanyNameLength = 200;
    // Not the column's 50: a posted invoice stores the seller's tax id in 20 characters (CompanyProfileService).
    private const int MaxTaxIdLength = 20;
    private const int MaxEmailLength = 254;
    private const int MaxPasswordLength = 128;

    public async Task<Result<TenantId>> SignUpAsync(SignUpRequest request, SignUpLinks links, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(links);

        var companyName = request.CompanyName.Trim();
        var country = request.CountryCode.Trim().ToUpperInvariant();
        var currency = request.BaseCurrency.Trim().ToUpperInvariant();
        var taxId = string.IsNullOrWhiteSpace(request.TaxId) ? null : request.TaxId.Trim();
        var emailAddress = request.Email.Trim();

        // Everything that enters is capped here, so a database limit is never the first thing to notice it.
        if (companyName.Length is 0 or > MaxCompanyNameLength || companyName.Any(char.IsControl))
        {
            return Failure("identity.invalid_company_name", $"The company name must have 1 to {MaxCompanyNameLength} characters and no control characters.");
        }

        if (!CountryCode().IsMatch(country))
        {
            return Failure("identity.invalid_country", "The country must be a two-letter ISO 3166 code such as PL.");
        }

        if (!CurrencyCode().IsMatch(currency))
        {
            return Failure("identity.invalid_currency", "The currency must be a three-letter ISO 4217 code such as PLN.");
        }

        if (taxId?.Length > MaxTaxIdLength)
        {
            return Failure("identity.invalid_tax_id", $"The tax ID must have at most {MaxTaxIdLength} characters.");
        }

        if (request.IsVatPayer == true && taxId is null)
        {
            return Failure("identity.tax_id_required", "A company that pays VAT needs its tax ID: write it, or answer that the company does not pay VAT.");
        }

        if (emailAddress.Length is 0 or > MaxEmailLength)
        {
            return Failure("identity.invalid_email", $"The email address must have 1 to {MaxEmailLength} characters.");
        }

        // An address has a dot after "@": a name without one is a worker's (SignInNames).
        if (!SignInNames.IsEmail(emailAddress))
        {
            return Failure("identity.invalid_email", "Enter a valid email address.");
        }

        if (request.Password.Length > MaxPasswordLength)
        {
            return Failure("identity.invalid_password", $"The password must have at most {MaxPasswordLength} characters.");
        }

        if (!ReadPersonName(request.PersonName, out var personName))
        {
            return Result.Failure<TenantId>(PersonNameInvalid);
        }

        var tenantId = TenantId.New();
        var company = new NewCompany(tenantId, country, request.IsVatPayer);
        var created = await CreateCompanyAsync(
            new Tenant(tenantId, companyName, country, currency, taxId, clock.UtcNow),
            company,
            emailAddress,
            request.Password,
            personName,
            cancellationToken);
        if (created.IsFailure)
        {
            if (created.Error!.Code == "identity.email_taken")
            {
                // The page answers exactly as it does for a new company; the account's owner gets the note instead.
                await emailSender.SendAccountExistsAsync(emailAddress, links.SignIn, links.ResetPassword, links.Language, cancellationToken);
            }

            return Result.Failure<TenantId>(created.Error!);
        }

        await NotifyCompanyCreatedAsync(company);

        var user = created.Value;
        var code = await userManager.GenerateEmailConfirmationTokenAsync(user);
        await emailSender.SendConfirmEmailAsync(emailAddress, Link(links.ConfirmEmail, user.Id, code), links.Language, cancellationToken);

        return Result.Success(tenantId);
    }

    public async Task<Result<SignedIn>> PasswordSignInAsync(string name, string password, string? rememberedCode, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(password);

        // Unknown address or name, locked account and wrong password all get the same answer after the same work (one password hash), so
        // neither the message nor the time tells a stranger which addresses have an account or which account is locked.
        // Failures are counted in memory per account and client address and per account (AuthRateLimits), not in the user row:
        // a client that used up its own allowance is refused for that account until the window ends, and only failures from
        // several clients together lock the account, so one client cannot keep someone else's account locked.
        // A found account is counted by its id, so no other spelling of its address gets counters of its own.
        // The attempt is reserved before the password is checked and counted as a failure only once it failed, so attempts sent
        // at the same moment share the allowance.
        var context = http.HttpContext;
        var (user, counted) = await FindForSignInAsync(name.Trim(), rememberedCode, cancellationToken);
        var accountKey = user is null ? AuthRateLimits.EmailKey(counted) : limits.FailureKey(user.Id.ToString());
        var clientKey = $"{accountKey}|{(context is null ? AuditNetwork.Unknown : AuthRateLimits.ClientIp(context))}";
        using var attempt = limits.TryReserveSignIn(clientKey, accountKey);
        if (attempt is null)
        {
            VerifyWithoutEffect(user, password);
            if (user is not null)
            {
                // An account whose allowance was used up is locked; the trail says so, as for any later attempt on a locked account.
                var reason = await userManager.IsLockedOutAsync(user) ? "identity.locked_out" : "identity.sign_in_throttled";
                await RecordSessionEventAsync("login_failed", user.Id, reason, cancellationToken);
            }

            return Result.Failure<SignedIn>(InvalidCredentials);
        }

        if (user is null)
        {
            VerifyWithoutEffect(null, password);
            attempt.Fail();
            await UnknownLoginEventAsync(cancellationToken);
            return Result.Failure<SignedIn>(InvalidCredentials);
        }

        // The sign-in manager's own check answers "not allowed" for an unconfirmed address *before* it looks at the password, which
        // would tell a stranger which addresses have an account. The password is therefore checked first, and the address only once
        // it matched.
        if (await userManager.IsLockedOutAsync(user))
        {
            VerifyWithoutEffect(user, password);
            await RecordSessionEventAsync("login_failed", user.Id, "identity.locked_out", cancellationToken);
            return Result.Failure<SignedIn>(InvalidCredentials);
        }

        // An account without a password (an invitation not yet accepted) fails the check without hashing; the same work is spent
        // here, so the answer's time does not tell that the address was invited.
        if (user.PasswordHash is null)
        {
            VerifyWithoutEffect(user, password);
        }

        // A first password is taken as written on the slip, with or without its hyphens and capitals.
        var offered = user.MustChangePassword ? WorkerPassword.Canonical(password) : password;
        if (!await userManager.CheckPasswordAsync(user, offered))
        {
            if (attempt.Fail())
            {
                await userManager.SetLockoutEndDateAsync(user, DateTimeOffset.UtcNow.Add(userManager.Options.Lockout.DefaultLockoutTimeSpan));
                await RecordSessionEventAsync("lockout", user.Id, "identity.locked_out", cancellationToken);
                return Result.Failure<SignedIn>(InvalidCredentials);
            }

            await RecordSessionEventAsync("login_failed", user.Id, "identity.invalid_credentials", cancellationToken);
            return Result.Failure<SignedIn>(InvalidCredentials);
        }

        await userManager.ResetAccessFailedCountAsync(user);
        if (!user.MaySignIn)
        {
            await RecordSessionEventAsync("login_failed", user.Id, "identity.email_not_confirmed", cancellationToken);
            return Result.Failure<SignedIn>(new Error("identity.email_not_confirmed", "Confirm your email address first: the link is in the message you received."));
        }

        var companyCode = CompanyCodeOf(user);
        if (user.MustChangePassword)
        {
            if (await FirstPasswordExpiredAsync(user, cancellationToken))
            {
                await RecordSessionEventAsync("login_failed", user.Id, FirstPasswordExpired.Code, cancellationToken);
                return Result.Failure<SignedIn>(FirstPasswordExpired);
            }

            return Result.Success(new SignedIn(user.Id, companyCode, await OwnPasswordTicketAsync(user)));
        }

        await signInManager.SignInAsync(user, isPersistent: true);
        return Result.Success(new SignedIn(user.Id, companyCode, OwnPasswordTicket: null));
    }

    public async Task<Result> ConfirmEmailAsync(Guid userId, string? code, string password, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(password);

        var user = await userManager.FindByIdAsync(userId.ToString());
        if (user is null)
        {
            return Result.Failure(InvalidToken);
        }

        if (user.EmailConfirmed)
        {
            return Result.Success();
        }

        if (await VerifiedConfirmationTokenAsync(user, code) is not { } token)
        {
            return Result.Failure(InvalidToken);
        }

        // The link proves the mailbox, not who chose the password: a sign-up made with somebody else's address must not turn into a
        // confirmed account because the owner of the address opened the link (GH #1719). Checked on the hash alone, because
        // CheckPasswordAsync may rehash, which changes the security stamp and spends the link. Only a holder of a good link gets here.
        if (user.PasswordHash is not { } hash
            || password.Length > MaxPasswordLength
            || userManager.PasswordHasher.VerifyHashedPassword(user, hash, password) == PasswordVerificationResult.Failed)
        {
            return Result.Failure(NotTheSignUpPassword);
        }

        // The confirmation and its event commit or roll back together: a failed audit write leaves the address unconfirmed.
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var result = await userManager.ConfirmEmailAsync(user, token);
        if (!result.Succeeded)
        {
            return Result.Failure(InvalidToken);
        }

        await sink.WriteAsync([IdentityAuditEvents.Account("email_confirmed", user.Id, http.HttpContext, clock.UtcNow)], db, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return Result.Success();
    }

    public async Task<string?> ConfirmationLinkAddressAsync(Guid userId, string? code, CancellationToken cancellationToken)
    {
        var user = await userManager.FindByIdAsync(userId.ToString());
        return user is not null && await VerifiedConfirmationTokenAsync(user, code) is not null ? user.Email : null;
    }

    /// <summary>The token inside <paramref name="code"/> when it is a confirmation link's token for this user; null otherwise.</summary>
    private async Task<string?> VerifiedConfirmationTokenAsync(AppUser user, string? code) =>
        DecodeCode(code) is { } token
        && await userManager.VerifyUserTokenAsync(
            user,
            userManager.Options.Tokens.EmailConfirmationTokenProvider,
            UserManager<AppUser>.ConfirmEmailTokenPurpose,
            token)
            ? token
            : null;

    public async Task<Result> RequestPasswordResetAsync(string emailAddress, Uri resetPage, string? language, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(resetPage);

        // Every address gets this answer, known or not, so the page cannot be used to find out which is which. An unconfirmed account
        // with a password gets the link too: it is how the owner of the address takes over a sign-up whose password they do not know.
        // An invited user without a password sets the first one through the invitation link instead.
        var user = await userManager.FindByEmailAsync(emailAddress.Trim());
        if (user is { Email: { } address } && (user.EmailConfirmed || user.PasswordHash is not null))
        {
            var code = await userManager.GeneratePasswordResetTokenAsync(user);
            await emailSender.SendResetPasswordAsync(address, Link(resetPage, user.Id, code), language, cancellationToken);
        }

        return Result.Success();
    }

    public async Task<Result> ResetPasswordAsync(Guid userId, string? code, string newPassword, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(newPassword);

        var user = await userManager.FindByIdAsync(userId.ToString());
        if (user is null || DecodeCode(code) is not { } token)
        {
            return Result.Failure(InvalidToken);
        }

        if (newPassword.Length > MaxPasswordLength)
        {
            return Result.Failure(new Error("identity.invalid_password", $"The password must have at most {MaxPasswordLength} characters."));
        }

        // A reset link reaches the mailbox, so using it proves the address as the confirmation link does, and the password is now the
        // mailbox owner's: an unconfirmed account is confirmed by it.
        // The new password, the end of every other session and the event commit or roll back together: a failed audit write keeps
        // the old password and the old sessions. A reset ends every session of the user: their host sessions in every company end
        // at once (GH #6), and their authorizations and tokens are revoked here, so no refresh token, authorization code or token
        // server login issued before the reset gets a new token (the exchange and the login cookie also check the security stamp the
        // reset changes). A bearer access token already issued to an API client stays valid until it expires, at most 15 minutes. Only
        // the reset ends sessions user-wide: a lockout never does, since anybody's failed attempts can cause one (Security T78-18). The sign-in follows the commit, so the person who
        // reset is the only one signed in afterwards, and no session starts for a reset that did not happen. A reset also ends a
        // lockout and starts the failure counts of the account afresh, so the owner can sign in with the new password at once.
        await using (var transaction = await db.Database.BeginTransactionAsync(cancellationToken))
        {
            var result = await userManager.ResetPasswordAsync(user, token, newPassword);
            if (!result.Succeeded)
            {
                return Result.Failure(ToError(result));
            }

            var confirmsAddress = !user.EmailConfirmed;
            if (confirmsAddress)
            {
                user.EmailConfirmed = true;
                var confirmed = await userManager.UpdateAsync(user);
                if (!confirmed.Succeeded)
                {
                    return Result.Failure(ToError(confirmed));
                }
            }

            if (user.LockoutEnd is not null)
            {
                var unlocked = await userManager.SetLockoutEndDateAsync(user, null);
                if (!unlocked.Succeeded)
                {
                    return Result.Failure(ToError(unlocked));
                }
            }

            var ended = await sessions.RevokeUserAsync(user.Id, cancellationToken);

            await sink.WriteAsync(
                [
                    IdentityAuditEvents.Account("password_reset", user.Id, http.HttpContext, clock.UtcNow),
                    .. confirmsAddress ? [IdentityAuditEvents.Account("email_confirmed", user.Id, http.HttpContext, clock.UtcNow)] : Array.Empty<AuditRecord>(),
                    IdentityAuditEvents.Session("revoked_all", "userId", user.Id, ended, user.Id, tenantId: null, http.HttpContext, clock.UtcNow),
                ],
                db,
                cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }

        limits.ClearFailures(user.Id.ToString());
        await signInManager.SignInAsync(user, isPersistent: true);
        return Result.Success();
    }

    public async Task<Result> ResendConfirmationAsync(string emailAddress, Uri confirmEmailPage, string? language, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(confirmEmailPage);

        // Only an account with a password: the page behind the link asks for it.
        var user = await userManager.FindByEmailAsync(emailAddress.Trim());
        if (user is { EmailConfirmed: false, PasswordHash: not null, Email: { } address })
        {
            var code = await userManager.GenerateEmailConfirmationTokenAsync(user);
            await emailSender.SendConfirmEmailAsync(address, Link(confirmEmailPage, user.Id, code), language, cancellationToken);
        }

        return Result.Success();
    }

    public async Task<IReadOnlyList<PendingInvitation>> ListInvitationsAsync(Guid userId, CancellationToken cancellationToken)
    {
        tenantContext.UserId = userId;
        var now = await InvitationLock.NowAsync(db, cancellationToken);
        var invitations = await (
                from membership in db.Memberships
                join tenant in db.Tenants on membership.TenantId equals tenant.Id
                join inviter in db.Users on membership.InvitedByUserId equals inviter.Id into inviters
                from inviter in inviters.DefaultIfEmpty()
                where membership.UserId == userId && membership.Status == MembershipStatus.Invited
                orderby tenant.Name
                select new { membership.Id, membership.TenantId, tenant.Name, inviter.Email, membership.ExpiresAt })
            .ToListAsync(cancellationToken);

        var roles = new Dictionary<TenantMembershipId, IReadOnlyList<string>>();
        foreach (var invitation in invitations)
        {
            roles[invitation.Id] = await RoleNamesAsync(invitation.TenantId, invitation.Id, cancellationToken);
        }

        // A pending invitation always has an expiry (ck_tenant_memberships_invitation); "expired" is the same test Accept applies. Nobody
        // has a language setting yet, so the date is written in the fallback culture.
        var zone = invitationOptions.Value.TimeZone;
        var culture = InvitationExpiryText.Culture(userCulture: null, companyCulture: null);
        return
        [
            .. invitations.Select(invitation => new PendingInvitation(
                invitation.Id.Value,
                invitation.Name,
                roles[invitation.Id],
                invitation.Email ?? "A colleague",
                InvitationExpiryText.Format(invitation.ExpiresAt.GetValueOrDefault(), zone, culture),
                !(invitation.ExpiresAt > now))),
        ];
    }

    public async Task<Result> AcceptInvitationAsync(Guid invitationId, Guid userId, string? personName, CancellationToken cancellationToken)
    {
        // Joining a company needs a proven mailbox. The page lets a signed-in user in, and an unconfirmed account cannot sign in; the
        // membership does not rest on that alone.
        if (await userManager.FindByIdAsync(userId.ToString()) is not { MaySignIn: true })
        {
            return Result.Failure(InvitationNotFound);
        }

        tenantContext.UserId = userId;
        var id = new TenantMembershipId(invitationId);
        var membership = await db.Memberships.SingleOrDefaultAsync(m => m.Id == id && m.UserId == userId, cancellationToken);
        if (membership is null)
        {
            return Result.Failure(InvitationNotFound);
        }

        if (!ReadPersonName(personName, out var name))
        {
            return Result.Failure(PersonNameInvalid);
        }

        // A first-time member's session names no company, and the save also writes the audit row into the tenant's table, whose
        // policy reads the company from the connection: it is published before the transaction opens, and restored afterwards so
        // the rest of the request runs in the company the session actually names.
        var previousTenant = tenantContext.Current;
        tenantContext.Current = membership.TenantId;
        try
        {
            // The row lock orders this accept against a resend or revoke of the same invitation; the row is read again under it, and
            // expiry is decided on the database's clock, read once the lock is held.
            await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
            if (!await InvitationLock.LockAsync(db, id, cancellationToken))
            {
                return Result.Failure(InvitationNotFound);
            }

            var now = await InvitationLock.NowAsync(db, cancellationToken);
            await db.Entry(membership).ReloadAsync(cancellationToken);
            var accepted = membership.Accept(now);
            if (accepted.IsFailure)
            {
                return accepted;
            }

            try
            {
                await db.SaveChangesAsync(cancellationToken);
            }
            catch (DbUpdateException exception) when (RefusedByGuard(exception))
            {
                return Result.Failure(InvitationErrors.Expired);
            }

            await NameEmployeeAsync(membership.TenantId, userId, name, cancellationToken);
            await sink.WriteAsync([IdentityAuditEvents.Invitation("accepted", membership, tenantContext.UserId, http.HttpContext, clock.UtcNow)], db, cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }
        finally
        {
            tenantContext.Current = previousTenant;
        }

        await AccessCache.InvalidateAsync(cache, userId, membership.TenantId, cancellationToken);
        return Result.Success();
    }

    public async Task<InvitationLinkDetails?> DescribeInvitationLinkAsync(
        Guid userId,
        Guid membershipId,
        string? code,
        CancellationToken cancellationToken)
    {
        if (await VerifiedLinkAsync(userId, membershipId, code, cancellationToken) is not var (user, membership, _))
        {
            return null;
        }

        // The same test Accept applies, on the database's clock.
        var now = await InvitationLock.NowAsync(db, cancellationToken);
        if (membership.Status != MembershipStatus.Invited || !(membership.ExpiresAt > now))
        {
            return null;
        }

        var company = await db.Tenants.Where(tenant => tenant.Id == membership.TenantId).Select(tenant => tenant.Name)
            .SingleAsync(cancellationToken);
        var roles = await RoleNamesAsync(membership.TenantId, membership.Id, cancellationToken);
        return new InvitationLinkDetails(company, user.Email!, roles);
    }

    /// <summary>
    /// The user and the membership an emailed link names, when its token verifies for them; null otherwise. A link is for a user
    /// without a password: one who has one signs in and accepts on the invitations page.
    /// </summary>
    private async Task<(AppUser User, TenantMembership Membership, string Purpose)?> VerifiedLinkAsync(
        Guid userId,
        Guid membershipId,
        string? code,
        CancellationToken cancellationToken)
    {
        var user = await userManager.FindByIdAsync(userId.ToString());
        if (user is null || await userManager.HasPasswordAsync(user) || DecodeCode(code) is not { } token)
        {
            return null;
        }

        tenantContext.UserId = userId;
        var id = new TenantMembershipId(membershipId);
        var membership = await db.Memberships.SingleOrDefaultAsync(m => m.Id == id && m.UserId == userId, cancellationToken);
        if (membership is null)
        {
            return null;
        }

        // The token first, without a lock: a link that does not verify waits for nobody and learns nothing about the invitation.
        var purpose = InvitationTokenProvider.Purpose(membership);
        return await userManager.VerifyUserTokenAsync(user, InvitationTokenProvider.ProviderName, purpose, token)
            ? (user, membership, purpose)
            : null;
    }

    /// <summary>The roles of one membership, read in its own company: the role tables show the current company's rows only.</summary>
    private async Task<IReadOnlyList<string>> RoleNamesAsync(
        TenantId tenant,
        TenantMembershipId membership,
        CancellationToken cancellationToken)
    {
        var previous = tenantContext.Current;
        tenantContext.Current = tenant;
        try
        {
            return await (
                    from link in db.MembershipRoles
                    join role in db.TenantRoles on link.RoleId equals role.Id
                    where link.MembershipId == membership
                    orderby role.Name
                    select role.Name)
                .ToListAsync(cancellationToken);
        }
        finally
        {
            tenantContext.Current = previous;
        }
    }

    public async Task<Result> AcceptInvitationWithPasswordAsync(
        Guid userId,
        Guid membershipId,
        string? code,
        string password,
        string? personName,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(password);

        if (await VerifiedLinkAsync(userId, membershipId, code, cancellationToken) is not var (user, membership, purpose))
        {
            return Result.Failure(InvitationErrors.LinkInvalid);
        }

        var id = membership.Id;
        if (password.Length > MaxPasswordLength)
        {
            return Result.Failure(new Error("identity.invalid_password", $"The password must have at most {MaxPasswordLength} characters."));
        }

        // After the token, so a dead link says nothing else.
        if (!ReadPersonName(personName, out var name))
        {
            return Result.Failure(PersonNameInvalid);
        }

        // The audit row of the membership belongs to the invited company, whose policy reads the company from the connection: it is
        // published before the transaction opens the connection, and restored afterwards.
        var previousTenant = tenantContext.Current;
        tenantContext.Current = membership.TenantId;
        var committed = false;
        try
        {
            await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
            if (!await InvitationLock.LockAsync(db, id, cancellationToken))
            {
                return Result.Failure(InvitationErrors.LinkInvalid);
            }

            // Under the lock, again: a resend or revoke that committed since the token was checked changed the nonce or the status.
            var now = await InvitationLock.NowAsync(db, cancellationToken);
            await db.Entry(membership).ReloadAsync(cancellationToken);
            if (InvitationTokenProvider.Purpose(membership) != purpose || membership.Accept(now).IsFailure)
            {
                return Result.Failure(InvitationErrors.LinkInvalid);
            }

            // Following the emailed link proves the address. The password, the confirmation and the membership commit together;
            // the user store saves the membership's change with the password, so either save may meet the guard trigger.
            user.EmailConfirmed = true;
            try
            {
                var added = await userManager.AddPasswordAsync(user, password);
                if (!added.Succeeded)
                {
                    return Result.Failure(ToError(added));
                }

                await db.SaveChangesAsync(cancellationToken);
            }
            catch (DbUpdateException exception) when (RefusedByGuard(exception))
            {
                return Result.Failure(InvitationErrors.LinkInvalid);
            }

            await NameEmployeeAsync(membership.TenantId, userId, name, cancellationToken);
            await sink.WriteAsync([IdentityAuditEvents.Invitation("accepted", membership, tenantContext.UserId, http.HttpContext, clock.UtcNow)], db, cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            committed = true;
        }
        finally
        {
            tenantContext.Current = previousTenant;

            // What was rolled back must not stay on the tracked rows: the page reads the invitation again after a refused password.
            if (!committed)
            {
                db.ChangeTracker.Clear();
            }
        }

        await AccessCache.InvalidateAsync(cache, userId, membership.TenantId, cancellationToken);
        await signInManager.SignInAsync(user, isPersistent: true);
        return Result.Success();
    }

    /// <summary>Blank is "not asked" (null); anything else must be a name an employee record can hold.</summary>
    private static bool ReadPersonName(string? typed, out string? name)
    {
        name = string.IsNullOrWhiteSpace(typed) ? null : EmployeeService.StoredName(typed);
        return name is not null || string.IsNullOrWhiteSpace(typed);
    }

    /// <summary>
    /// The name typed where an invitation is accepted becomes the employee record in that company, inside the accept's transaction.
    /// A record the company already made for this user stays as it is, also when it is saved at this very moment.
    /// </summary>
    private async Task NameEmployeeAsync(TenantId tenant, Guid userId, string? name, CancellationToken cancellationToken)
    {
        if (name is null || await db.Employees.AnyAsync(e => e.TenantId == tenant && e.UserId == userId, cancellationToken))
        {
            return;
        }

        var entry = db.Employees.Add(new Employee(tenant, name, userId: userId));
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (EmployeeService.IsSecondRecordOfAUser(exception))
        {
            entry.State = EntityState.Detached;
        }
    }

    /// <summary>A session event no company can be attributed to: the sign-in form knows no company yet.</summary>
    private Task RecordSessionEventAsync(string action, Guid? actorUserId, string reason, CancellationToken cancellationToken) =>
        audit.RecordAsync(
            "identity.session",
            action,
            AuditChanges.Serialize([new AuditFieldChange("reason", null, reason), .. AuditNetwork.Fields(http.HttpContext)]),
            actorUserId,
            tenant: null,
            cancellationToken);

    /// <summary>
    /// A failed sign-in for an address with no account writes at most one row per client address inside the dedupe window; the cache hit
    /// is the silence, as for a refresh. An unauthenticated stranger cannot grow the trail by trying addresses.
    /// </summary>
    private async Task UnknownLoginEventAsync(CancellationToken cancellationToken)
    {
        // The row is built here, inside the request: the cache may run its factory where the HTTP context does not flow.
        var context = http.HttpContext;
        var client = context is null ? AuditNetwork.Unknown : AuthRateLimits.ClientIp(context);
        var details = AuditChanges.Serialize([new AuditFieldChange("reason", null, "identity.invalid_credentials"), .. AuditNetwork.Fields(context)]);
        var window = TimeSpan.FromSeconds(sessionAudit.Value.UnknownLoginDedupeSeconds);
        await cache.GetOrCreateAsync(
            $"audit:login_failed:unknown:{client}",
            (scopes, details),
            static async (state, ct) =>
            {
                // The factory may outlive the request (another caller can join it, or it runs on after this one is cancelled), so it
                // writes through its own scope, never the request's DbContext.
                await using var scope = state.scopes.CreateAsyncScope();
                await scope.ServiceProvider.GetRequiredService<IAuditTrail>().RecordAsync("identity.session", "login_failed", state.details, actorUserId: null, tenant: null, ct);
                return true;
            },
            new HybridCacheEntryOptions { Expiration = window, LocalCacheExpiration = window },
            cancellationToken: cancellationToken);
    }

    /// <summary>The employees' own code, with a text that names the field: the sign-up page has a company name as well.</summary>
    private static readonly Error PersonNameInvalid = new(
        EmployeeErrors.NameInvalid.Code,
        "Enter a visible name of at most 100 characters in \"Your first and last name\", with no hidden or control characters.");

    private static readonly Error InvitationNotFound = new("identity.invitation_not_found", "This invitation is not valid any more.");

    /// <summary>
    /// The guard trigger refused the accept (SQLSTATE <c>23001</c>). Under the row lock the only rule an accept can still break is the
    /// expiry: the invitation expired between the read of the database's clock and the update.
    /// </summary>
    private static bool RefusedByGuard(DbUpdateException exception) =>
        exception.InnerException is Npgsql.PostgresException { SqlState: Npgsql.PostgresErrorCodes.RestrictViolation };

    private static readonly Error InvalidCredentials = new(
        "identity.invalid_credentials",
        "The email, user name or password is not correct, or there were too many attempts. Try again in a while. A worker asks the administrator for a new first password; with an email you can reset your password.");

    private static readonly AppUser DummyUser = AppUser.Create("nobody@invalid");

    /// <summary>A hash of a random password, checked when there is no account, so an unknown address costs as much as a known one.</summary>
    private static string? dummyHash;

    /// <summary>Spends the same hashing work as a real check and changes nothing: no counter, no rehash.</summary>
    private void VerifyWithoutEffect(AppUser? user, string password)
    {
        var hash = user?.PasswordHash
            ?? (dummyHash ??= userManager.PasswordHasher.HashPassword(DummyUser, Convert.ToBase64String(Guid.NewGuid().ToByteArray())));
        userManager.PasswordHasher.VerifyHashedPassword(user ?? DummyUser, hash, password);
    }

    private static readonly Error InvalidToken = new("identity.invalid_token", "The link is not valid any more. Ask for a new one.");

    private static readonly Error NotTheSignUpPassword = new(
        "identity.not_the_sign_up_password",
        "That is not the password chosen at sign-up. If you do not know it, reset the password.");

    /// <summary>The user, the company, its starter roles and the user's Admin membership: all of it or none of it.</summary>
    private async Task<Result<AppUser>> CreateCompanyAsync(
        Tenant tenant, NewCompany company, string emailAddress, string password, string? personName, CancellationToken cancellationToken)
    {
        var previousTenant = tenantContext.Current;

        // The connection publishes the tenant when it opens, so it is set before the transaction opens the connection: row-level
        // security checks the membership and role rows below against it.
        tenantContext.Current = tenant.Id;
        try
        {
            await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

            var user = AppUser.Create(emailAddress);
            var identityResult = await userManager.CreateAsync(user, password);
            if (!identityResult.Succeeded)
            {
                return Result.Failure<AppUser>(ToError(identityResult));
            }

            db.Tenants.Add(tenant);
            var membership = new TenantMembership(user.Id, tenant.Id, MembershipStatus.Active, invitedByUserId: null, clock.UtcNow);
            db.Memberships.Add(membership);
            foreach (var (name, permissions) in StarterRoles.All)
            {
                var role = new Role(tenant.Id, name);
                db.TenantRoles.Add(role);
                db.RolePermissions.AddRange(permissions.Select(permission => new RolePermission(tenant.Id, role.Id, permission)));
                if (name == StarterRoles.Admin)
                {
                    db.MembershipRoles.Add(new MembershipRole(tenant.Id, membership.Id, role.Id));
                }
            }

            if (personName is not null)
            {
                db.Employees.Add(new Employee(tenant.Id, personName, userId: user.Id));
            }

            await db.SaveChangesAsync(cancellationToken);
            foreach (var part in companyCreating)
            {
                await part.CreatingAsync(company, transaction.GetDbTransaction(), cancellationToken);
            }

            await transaction.CommitAsync(cancellationToken);
            return Result.Success(user);
        }
        finally
        {
            tenantContext.Current = previousTenant;
        }
    }

    /// <summary>
    /// Lets the other modules set up the committed company. A failure is logged and the sign-up goes on. The request's cancellation is
    /// not passed on: the company exists now, whether or not the browser waits.
    /// </summary>
    private async Task NotifyCompanyCreatedAsync(NewCompany company)
    {
        foreach (var handler in companyCreated)
        {
            try
            {
                await handler.HandleAsync(company, CancellationToken.None);
            }
            catch (Exception exception)
            {
                CompanyCreatedFailed(logger, exception, handler.GetType().Name, company.Id.Value);
            }
        }
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "{Handler} failed for the new company {Company}; the sign-up went on.")]
    private static partial void CompanyCreatedFailed(ILogger logger, Exception exception, string handler, Guid company);

    /// <summary>The link that carries a one-time token, base64url so it survives a query string untouched.</summary>
    private static Uri Link(Uri page, Guid userId, string code) =>
        new UriBuilder(page)
        {
            Query = $"userId={userId}&code={WebEncoders.Base64UrlEncode(Encoding.UTF8.GetBytes(code))}",
        }.Uri;

    private static string? DecodeCode(string? code)
    {
        if (string.IsNullOrEmpty(code))
        {
            return null;
        }

        try
        {
            return Encoding.UTF8.GetString(WebEncoders.Base64UrlDecode(code));
        }
        catch (FormatException)
        {
            return null;
        }
    }

    private static Error ToError(IdentityResult result)
    {
        var codes = result.Errors.Select(error => error.Code).ToList();
        var description = string.Join(" ", result.Errors.Select(error => error.Description));

        if (codes.Contains(nameof(IdentityErrorDescriber.DuplicateEmail), StringComparer.Ordinal)
            || codes.Contains(nameof(IdentityErrorDescriber.DuplicateUserName), StringComparer.Ordinal))
        {
            return new Error("identity.email_taken", "An account with this email address already exists.");
        }

        if (codes.Contains(nameof(IdentityErrorDescriber.InvalidEmail), StringComparer.Ordinal)
            || codes.Contains(nameof(IdentityErrorDescriber.InvalidUserName), StringComparer.Ordinal))
        {
            return new Error("identity.invalid_email", description);
        }

        if (codes.Contains(nameof(IdentityErrorDescriber.InvalidToken), StringComparer.Ordinal))
        {
            return InvalidToken;
        }

        return new Error("identity.invalid_password", description);
    }

    private static Result<TenantId> Failure(string code, string message) => Result.Failure<TenantId>(new Error(code, message));

    [GeneratedRegex("^[A-Z]{2}$")]
    private static partial Regex CountryCode();

    [GeneratedRegex("^[A-Z]{3}$")]
    private static partial Regex CurrencyCode();
}
