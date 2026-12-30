using ErpCore.Infrastructure.Persistence;
using ErpCore.SharedKernel;
using Microsoft.AspNetCore.Identity;

namespace ErpCore.Modules.Identity.Domain;

/// <summary>
/// A company. It has no <c>tenant_id</c> and no row-level security policy: the table is global, like the user table, and is
/// read by id once a membership check has passed.
/// </summary>
[TenantGlobal]
internal sealed class Tenant
{
    // EF Core materializes the entity through this constructor and the private setters.
    private Tenant()
    {
        Name = string.Empty;
        CountryCode = string.Empty;
        BaseCurrency = string.Empty;
    }

    public Tenant(TenantId id, string name, string countryCode, string baseCurrency, string? taxId, DateTimeOffset createdAt)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentException.ThrowIfNullOrWhiteSpace(countryCode);
        ArgumentException.ThrowIfNullOrWhiteSpace(baseCurrency);

        Id = id;
        Name = name;
        CountryCode = countryCode;
        BaseCurrency = baseCurrency;
        TaxId = taxId;
        CreatedAt = createdAt;
    }

    public TenantId Id { get; private set; }

    public string Name { get; private set; }

    /// <summary>
    /// The six digits after "@" in the user names of workers without email (ERPCO-782), made with the first worker. Not a secret.
    /// </summary>
    public string? SignInCode { get; private set; }

    public void SetSignInCode(string code)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(code);
        SignInCode ??= code;
    }

    /// <summary>ISO 3166-1 alpha-2, upper case.</summary>
    public string CountryCode { get; private set; }

    /// <summary>ISO 4217, upper case.</summary>
    public string BaseCurrency { get; private set; }

    /// <summary>Personal data: the tax ID of a sole trader identifies a person.</summary>
    [PersonalData]
    public string? TaxId { get; private set; }

    /// <summary>Personal data: a sole trader's registered address is where they live.</summary>
    [PersonalData]
    public string? AddressLine1 { get; private set; }

    /// <summary>Personal data: see <see cref="AddressLine1"/>.</summary>
    [PersonalData]
    public string? AddressLine2 { get; private set; }

    [NotPersonalData("the city a company is registered in")]
    public string? City { get; private set; }

    [NotPersonalData("the postal code of a company's registered office")]
    public string? PostalCode { get; private set; }

    /// <summary>Personal data: a company mailbox is often one person's.</summary>
    [PersonalData]
    public string? Email { get; private set; }

    /// <summary>Personal data: a company phone number is often one person's.</summary>
    [PersonalData]
    public string? Phone { get; private set; }

    /// <summary>The storage key of the logo, relative to the file storage root, or null when the company has none.</summary>
    public string? LogoPath { get; private set; }

    /// <summary>The content type the signature of the stored logo proved: <c>image/png</c> or <c>image/jpeg</c>.</summary>
    public string? LogoContentType { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    /// <summary>
    /// How the company's screens print numbers, money and dates (ADR-0012): the canonical JSON of a full display-format
    /// snapshot, or null to follow each user's language. Only <c>DisplayFormatService</c> writes it, after its closed-choice check.
    /// </summary>
    [NotPersonalData("a company's choice of separators, currency layout and date pattern")]
    public string? DisplayFormat { get; private set; }

    /// <summary>
    /// The company's time zone (GH #53), one of <see cref="CompanyTime.Zones"/>, or null for its country's default. Only
    /// <c>CompanyProfileService</c> writes it, after the closed-list check; the database holds the same list.
    /// </summary>
    [NotPersonalData("a company's time zone, one of a closed list")]
    public string? TimeZone { get; private set; }

    /// <summary>
    /// The last day of the closed period (GH #786), or null when nothing is closed. Only <c>CompanyProfileService</c> writes it, after
    /// checking that it is before the company's today.
    /// </summary>
    [NotPersonalData("the last closed day of a company's books")]
    public DateOnly? ClosedUntil { get; private set; }

    /// <summary>The longest payment term a company may set, in days; the shortest is 0, due on the issue date.</summary>
    public const int MaxDefaultPaymentTermDays = 365;

    /// <summary>
    /// The days from the issue date to the due date of an invoice that states none (GH #74), 0 to
    /// <see cref="MaxDefaultPaymentTermDays"/>, or null for the 14 days Sales starts with.
    /// </summary>
    [NotPersonalData("a company-wide payment term in days")]
    public int? DefaultPaymentTermDays { get; private set; }

    /// <summary>
    /// The company's bank account as an IBAN, normalised (no spaces, upper case) and checksum-checked by the caller.
    /// Personal data: a sole trader's account identifies a person.
    /// </summary>
    [PersonalData]
    public string? Iban { get; private set; }

    /// <summary>An optional second tax number the company prints besides <see cref="TaxId"/>. Personal data, like the tax id.</summary>
    [PersonalData]
    public string? SecondTaxId { get; private set; }

    /// <summary>The company's legal form as it prints it, for example "MMC" or "Sp. z o.o.".</summary>
    [NotPersonalData("the legal form of a company, such as MMC or Sp. z o.o.")]
    public string? LegalForm { get; private set; }

    /// <summary>
    /// Whether the company issues an e-qaimə through the tax portal. True by default and for every company that existed
    /// before the column, so nothing changes until the company or its accountant switches it off.
    /// </summary>
    [NotPersonalData("a company-level duty switch")]
    public bool IssueEQaime { get; private set; } = true;

    /// <summary>The shortest absolute session lifetime a company may set: one hour (GH #6, T78-08).</summary>
    public const int MinSessionLifetimeHours = 1;

    /// <summary>The longest absolute session lifetime a company may set: 30 days.</summary>
    public const int MaxSessionLifetimeHours = 30 * 24;

    /// <summary>The absolute session lifetime of a company that set none, and of a session that is in no company yet: one day.</summary>
    public const int DefaultSessionLifetimeHours = 24;

    /// <summary>
    /// How long a host session of this company lives from its sign-in, however active it is (GH #6, T78-08): then the user signs
    /// in again. A company switch keeps the sign-in time, so switching never restarts it. Only an administrator changes it, within
    /// <see cref="MinSessionLifetimeHours"/> to <see cref="MaxSessionLifetimeHours"/>.
    /// </summary>
    [NotPersonalData("a company-wide session lifetime in hours")]
    public int SessionLifetimeHours { get; private set; } = DefaultSessionLifetimeHours;

    /// <summary>
    /// What a document prints for the seller. An empty field clears it, so a company can remove a line it no longer wants.
    /// Lengths and the email format are checked by the caller that knows the request.
    /// </summary>
    public void UpdateProfile(
        string name,
        string? taxId,
        string? addressLine1,
        string? addressLine2,
        string? city,
        string? postalCode,
        string? email,
        string? phone)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);

        Name = name;
        TaxId = taxId;
        AddressLine1 = addressLine1;
        AddressLine2 = addressLine2;
        City = city;
        PostalCode = postalCode;
        Email = email;
        Phone = phone;
    }

    /// <summary>
    /// The legal details, kept apart from <see cref="UpdateProfile"/> so an old form that saves only the profile never blanks
    /// them. An empty field clears it. The IBAN format and checksum and the lengths are checked by the caller.
    /// </summary>
    public void UpdateLegalDetails(string? iban, string? secondTaxId, string? legalForm, bool issueEQaime)
    {
        Iban = iban;
        SecondTaxId = secondTaxId;
        LegalForm = legalForm;
        IssueEQaime = issueEQaime;
    }

    public void SetLogo(string path, string contentType)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentException.ThrowIfNullOrWhiteSpace(contentType);

        LogoPath = path;
        LogoContentType = contentType;
    }

    /// <summary>Sets the absolute session lifetime; the caller checks the bounds and answers a value outside them.</summary>
    public void SetSessionLifetime(int hours)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(hours, MinSessionLifetimeHours);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(hours, MaxSessionLifetimeHours);
        SessionLifetimeHours = hours;
    }

    /// <summary>Saves a time zone; the caller answers one outside the list.</summary>
    public void SetTimeZone(string zone)
    {
        if (!CompanyTime.IsSupported(zone))
        {
            throw new ArgumentException("Not one of the company time zones.", nameof(zone));
        }

        TimeZone = zone;
    }

    /// <summary>Closes the books up to a day, or reopens them with null; the caller checks that the day is over.</summary>
    public void SetClosedUntil(DateOnly? closedUntil) => ClosedUntil = closedUntil;

    /// <summary>Sets the payment term of new invoices, or clears it with null; the caller answers a value outside the bounds.</summary>
    public void SetDefaultPaymentTerm(int? days)
    {
        if (days is < 0 or > MaxDefaultPaymentTermDays)
        {
            throw new ArgumentOutOfRangeException(nameof(days));
        }

        DefaultPaymentTermDays = days;
    }

    /// <summary>Saves a validated display-format snapshot, or clears it with null.</summary>
    public void SetDisplayFormat(string? canonicalJson) => DisplayFormat = canonicalJson;
}
