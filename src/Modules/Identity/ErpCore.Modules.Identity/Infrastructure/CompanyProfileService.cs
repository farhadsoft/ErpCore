using System.Globalization;
using System.Net.Mail;
using ErpCore.Infrastructure.Auditing;
using ErpCore.Infrastructure.Storage;
using ErpCore.Infrastructure.Tenancy;
using ErpCore.Modules.Identity.Application;
using ErpCore.SharedKernel;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;

namespace ErpCore.Modules.Identity.Infrastructure;

/// <summary>
/// Writes the current company's profile. The column lengths live here, not only in the migration, so an oversized value is a
/// <c>identity.company_invalid</c> answer and never a database exception.
/// The change and its security event share one transaction, so a failed event rolls the change back too.
/// </summary>
internal sealed class CompanyProfileService(
    IdentityDbContext db,
    ITenantContext tenant,
    IFileStorage storage,
    IAuditSink audit,
    IClock clock,
    IHttpContextAccessor http,
    HostSessionRevoker sessions) : ICompanyProfile
{
    /// <summary>The largest logo a document can print without turning the PDF into an image dump.</summary>
    public const int MaxLogoBytes = 512 * 1024;

    public Task<StoredCompanyAddress?> GetAddressAsync(CancellationToken cancellationToken) =>
        tenant.Current is { } tenantId
            ? db.Tenants
                .Where(entity => entity.Id == tenantId)
                .Select(entity => new StoredCompanyAddress(entity.AddressLine1, entity.AddressLine2, entity.City, entity.PostalCode))
                .SingleOrDefaultAsync(cancellationToken)
            : Task.FromResult<StoredCompanyAddress?>(null);

    public async Task<Result> UpdateAsync(CompanyProfileInput input, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(input);

        if (Validate(input) is { } error)
        {
            return Result.Failure(error);
        }

        var company = await CurrentAsync(cancellationToken);
        if (company is null)
        {
            return Result.Failure(NoCompany());
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await db.LockCompanyRowAsync(company.Id, cancellationToken);
        await db.Entry(company).ReloadAsync(cancellationToken);
        company.UpdateProfile(
            input.Name.Trim(),
            Blank(input.TaxId),
            Blank(input.AddressLine1),
            Blank(input.AddressLine2),
            Blank(input.City),
            Blank(input.PostalCode),
            Blank(input.Email),
            Blank(input.Phone));
        await db.SaveChangesAsync(cancellationToken);
        await audit.WriteAsync([IdentityAuditEvents.Company("profile_updated", company, tenant.UserId, http.HttpContext, clock.UtcNow)], db, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return Result.Success();
    }

    public async Task<Result> UpdateLegalDetailsAsync(CompanyLegalDetailsInput input, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(input);

        var iban = Iban.Normalize(input.Iban);
        if (iban is not null && !Iban.IsValid(iban))
        {
            return Result.Failure(Invalid("The IBAN is not valid: check the country code, the length and the check digits."));
        }

        // 20, as for the tax id: a document column that snapshots it later is varchar(20).
        if (TooLong(input.SecondTaxId, 20) || TooLong(input.LegalForm, 50))
        {
            return Result.Failure(Invalid("A field is longer than its limit: second tax number 20, legal form 50."));
        }

        var company = await CurrentAsync(cancellationToken);
        if (company is null)
        {
            return Result.Failure(NoCompany());
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await db.LockCompanyRowAsync(company.Id, cancellationToken);
        await db.Entry(company).ReloadAsync(cancellationToken);
        var oldIban = company.Iban;
        company.UpdateLegalDetails(iban, Blank(input.SecondTaxId), Blank(input.LegalForm), input.IssueEQaime);
        await db.SaveChangesAsync(cancellationToken);

        // A changed IBAN redirects customer payments, so the trail says it changed, but with the last four characters only.
        var record = IdentityAuditEvents.Company("legal_updated", company, tenant.UserId, http.HttpContext, clock.UtcNow);
        if (!string.Equals(oldIban, iban, StringComparison.Ordinal))
        {
            record = record with { Changes = [.. record.Changes, new AuditFieldChange("ibanLastFour", LastFour(oldIban), LastFour(iban))] };
        }

        await audit.WriteAsync([record], db, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return Result.Success();
    }

    public async Task<Result<int>> GetSessionLifetimeAsync(CancellationToken cancellationToken) =>
        await CurrentAsync(cancellationToken) is { } company
            ? Result.Success(company.SessionLifetimeHours)
            : Result.Failure<int>(NoCompany());

    public async Task<Result> SetTimeZoneAsync(string? zone, CancellationToken cancellationToken)
    {
        if (!CompanyTime.IsSupported(zone))
        {
            return Result.Failure(new Error(
                "identity.time_zone_invalid",
                $"The time zone (timeZone) is one of: {string.Join(", ", CompanyTime.Zones)}."));
        }

        if (tenant.Current is not { } tenantId)
        {
            return Result.Failure(NoCompany());
        }

        // The row is locked before it is read, so the audit row's old value is the one this change replaced.
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await db.LockCompanyRowAsync(tenantId, cancellationToken);
        var company = await CurrentAsync(cancellationToken);
        if (company is null)
        {
            return Result.Failure(NoCompany());
        }

        var old = CompanyTime.Effective(company.CountryCode, company.TimeZone);
        company.SetTimeZone(zone!);
        await db.SaveChangesAsync(cancellationToken);
        var record = IdentityAuditEvents.Company("timezone_updated", company, tenant.UserId, http.HttpContext, clock.UtcNow);
        record = record with { Changes = [.. record.Changes, new AuditFieldChange("timeZone", old, zone)] };
        await audit.WriteAsync([record], db, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return Result.Success();
    }

    private static readonly DateOnly EarliestClosedUntil = new(2000, 1, 1);

    public async Task<Result> SetClosedUntilAsync(DateOnly? closedUntil, CancellationToken cancellationToken)
    {
        if (tenant.Current is not { } tenantId)
        {
            return Result.Failure(NoCompany());
        }

        // The row is locked before it is read, so the audit row's old value is the one this change replaced, and the time zone that
        // says what today is cannot change under the check.
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await db.LockCompanyRowAsync(tenantId, cancellationToken);
        var company = await CurrentAsync(cancellationToken);
        if (company is null)
        {
            return Result.Failure(NoCompany());
        }

        var today = CompanyTime.Today(clock.UtcNow, CompanyTime.Effective(company.CountryCode, company.TimeZone));
        if (closedUntil >= today)
        {
            return Result.Failure(new Error(
                "identity.closed_until_invalid",
                string.Create(CultureInfo.InvariantCulture, $"Only days that are over can be closed: choose a date before {today:yyyy-MM-dd}.")));
        }

        // The floor a goods receipt's date already has: a mistyped year (0202) must not reopen the closed books.
        if (closedUntil < EarliestClosedUntil)
        {
            return Result.Failure(new Error(
                "identity.closed_until_invalid",
                "The closing date cannot be before 2000-01-01."));
        }

        var old = company.ClosedUntil;
        company.SetClosedUntil(closedUntil);
        await db.SaveChangesAsync(cancellationToken);
        var record = IdentityAuditEvents.Company("closed_updated", company, tenant.UserId, http.HttpContext, clock.UtcNow);
        record = record with { Changes = [.. record.Changes, new AuditFieldChange("closedUntil", Day(old), Day(closedUntil))] };
        await audit.WriteAsync([record], db, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return Result.Success();
    }

    public async Task<Result> SetPaymentTermAsync(int? days, CancellationToken cancellationToken)
    {
        if (days is < 0 or > Domain.Tenant.MaxDefaultPaymentTermDays)
        {
            return Result.Failure(new Error(
                "identity.payment_term_invalid",
                $"The payment term (days) is whole days from 0 to {Domain.Tenant.MaxDefaultPaymentTermDays}, or null for 14 days."));
        }

        if (tenant.Current is not { } tenantId)
        {
            return Result.Failure(NoCompany());
        }

        // The row is locked before it is read, so the audit row's old value is the one this change replaced.
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await db.LockCompanyRowAsync(tenantId, cancellationToken);
        var company = await CurrentAsync(cancellationToken);
        if (company is null)
        {
            return Result.Failure(NoCompany());
        }

        var old = company.DefaultPaymentTermDays;
        company.SetDefaultPaymentTerm(days);
        await db.SaveChangesAsync(cancellationToken);
        var record = IdentityAuditEvents.Company("term_updated", company, tenant.UserId, http.HttpContext, clock.UtcNow);
        record = record with
        {
            Changes =
            [
                .. record.Changes,
                new AuditFieldChange(
                    "defaultPaymentTermDays",
                    old?.ToString(CultureInfo.InvariantCulture),
                    days?.ToString(CultureInfo.InvariantCulture)),
            ],
        };
        await audit.WriteAsync([record], db, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return Result.Success();
    }

    public async Task<Result> SetSessionLifetimeAsync(int hours, CancellationToken cancellationToken)
    {
        if (hours is < Domain.Tenant.MinSessionLifetimeHours or > Domain.Tenant.MaxSessionLifetimeHours)
        {
            return Result.Failure(new Error(
                "identity.session_lifetime_invalid",
                $"The session lifetime is whole hours from {Domain.Tenant.MinSessionLifetimeHours} to {Domain.Tenant.MaxSessionLifetimeHours} (30 days)."));
        }

        if (tenant.Current is not { } tenantId)
        {
            return Result.Failure(NoCompany());
        }

        // The company row is locked before it is read, so two changes queue and the audit row's old value is the one replaced, and a
        // sign-in reading the lifetime FOR SHARE waits for this change (lock order: company, user, rows; see HostSessionRevoker).
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await db.LockCompanyRowAsync(tenantId, cancellationToken);
        var company = await CurrentAsync(cancellationToken);
        if (company is null)
        {
            return Result.Failure(NoCompany());
        }

        var old = company.SessionLifetimeHours;
        company.SetSessionLifetime(hours);
        await db.SaveChangesAsync(cancellationToken);
        await sessions.ApplyLifetimeAsync(company.Id, TimeSpan.FromHours(hours), cancellationToken);
        var record = IdentityAuditEvents.Company("lifetime_updated", company, tenant.UserId, http.HttpContext, clock.UtcNow);
        record = record with
        {
            Changes =
            [
                .. record.Changes,
                new AuditFieldChange(
                    "sessionLifetimeHours",
                    old.ToString(CultureInfo.InvariantCulture),
                    hours.ToString(CultureInfo.InvariantCulture)),
            ],
        };
        await audit.WriteAsync([record], db, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return Result.Success();
    }

    public async Task<Result> SetLogoAsync(Stream content, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(content);

        if (content.CanSeek && content.Length > MaxLogoBytes)
        {
            return Result.Failure(TooLarge());
        }

        using var buffer = new MemoryStream();
        var chunk = new byte[81920];
        int read;
        while ((read = await content.ReadAsync(chunk, cancellationToken)) > 0)
        {
            if (buffer.Length + read > MaxLogoBytes)
            {
                return Result.Failure(TooLarge());
            }

            await buffer.WriteAsync(chunk.AsMemory(0, read), cancellationToken);
        }

        var sanitized = LogoSanitizer.Sanitize(buffer.GetBuffer().AsSpan(0, (int) buffer.Length));
        if (sanitized.IsFailure)
        {
            return Result.Failure(sanitized.Error!);
        }

        var company = await CurrentAsync(cancellationToken);
        if (company is null)
        {
            return Result.Failure(NoCompany());
        }

        var (bytes, contentType, extension) = sanitized.Value;
        var path = $"tenants/{company.Id.Value:N}/logo.{extension}";

        // ponytail: a company that switches its logo from PNG to JPEG leaves the other file behind; it is one file, and the
        // retention sweep (#3) can remove it. Deleting it here would need IFileStorage to say whether a key exists.
        await using var stream = new MemoryStream(bytes, writable: false);
        await storage.SaveAsync(path, stream, cancellationToken);

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await db.LockCompanyRowAsync(company.Id, cancellationToken);
        await db.Entry(company).ReloadAsync(cancellationToken);
        company.SetLogo(path, contentType);
        await db.SaveChangesAsync(cancellationToken);
        await audit.WriteAsync([IdentityAuditEvents.Company("logo_updated", company, tenant.UserId, http.HttpContext, clock.UtcNow)], db, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return Result.Success();
    }

    private Task<Domain.Tenant?> CurrentAsync(CancellationToken cancellationToken) =>
        tenant.Current is { } tenantId
            ? db.Tenants.SingleOrDefaultAsync(entity => entity.Id == tenantId, cancellationToken)
            : Task.FromResult<Domain.Tenant?>(null);

    /// <summary>The request against the column lengths and the email format. Null when it fits.</summary>
    private static Error? Validate(CompanyProfileInput input)
    {
        if (string.IsNullOrWhiteSpace(input.Name))
        {
            return Invalid("A company name is required.");
        }

        if (input.Name.Trim().Length > 200)
        {
            return Invalid("The company name is longer than 200 characters.");
        }

        // The sign-up rule: the name goes into the subject of the invitation mail, which takes no line break.
        if (input.Name.Trim().Any(char.IsControl))
        {
            return Invalid("The company name has a line break or another control character. Remove it.");
        }

        // 20, not the column's 50: sales.invoices.seller_tax_id and parties.tax_id are varchar(20), so a longer id would be
        // accepted here and then fail every later posting with a database error.
        if (TooLong(input.TaxId, 20)
            || TooLong(input.AddressLine1, 200)
            || TooLong(input.AddressLine2, 200)
            || TooLong(input.City, 100)
            || TooLong(input.PostalCode, 20)
            || TooLong(input.Phone, 40))
        {
            return Invalid("A field is longer than its limit: tax id 20, address lines 200, city 100, postal code 20, phone 40.");
        }

        var email = Blank(input.Email);
        if (email is not null && (email.Length > 254 || !MailAddress.TryCreate(email, out _)))
        {
            return Invalid("The email address is not valid.");
        }

        return null;
    }

    /// <summary>Counts trimmed text: a field of only spaces clears the value, so it never overflows its column.</summary>
    private static bool TooLong(string? value, int limit) => value is not null && value.Trim().Length > limit;

    private static string? Day(DateOnly? day) => day?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static string? LastFour(string? iban) => iban is null ? null : iban[^4..];

    private static string? Blank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static Error Invalid(string message) => new("identity.company_invalid", message);

    private static Error TooLarge() =>
        new("identity.logo_too_large", "The logo is larger than 512 KB.");

    private static Error NoCompany() =>
        new("identity.company_not_found", "The current token names no company.");
}
