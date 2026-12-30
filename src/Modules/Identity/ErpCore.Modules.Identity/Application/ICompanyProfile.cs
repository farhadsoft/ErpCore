using ErpCore.SharedKernel;

namespace ErpCore.Modules.Identity.Application;

/// <summary>What a company may change about itself: the block its documents print and the logo they carry.</summary>
internal interface ICompanyProfile
{
    /// <summary>
    /// The address fields as stored, complete or not. Documents take theirs from <c>ITenantProfileQuery</c>, which
    /// answers a whole block or none.
    /// </summary>
    Task<StoredCompanyAddress?> GetAddressAsync(CancellationToken cancellationToken);

    Task<Result> UpdateAsync(CompanyProfileInput input, CancellationToken cancellationToken);

    /// <summary>Saves the legal details: their own request, so the profile form never blanks them.</summary>
    Task<Result> UpdateLegalDetailsAsync(CompanyLegalDetailsInput input, CancellationToken cancellationToken);

    /// <summary>Stores the sanitized logo of the current company; the stream is read once and capped.</summary>
    Task<Result> SetLogoAsync(Stream content, CancellationToken cancellationToken);

    /// <summary>The current company's absolute session lifetime in hours (GH #6, T78-08).</summary>
    Task<Result<int>> GetSessionLifetimeAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Sets the absolute session lifetime, whole hours from one hour to 30 days, and recomputes the end of the company's open
    /// sessions in the same transaction as the change and its audit row: a shorter lifetime ends sessions already past it.
    /// </summary>
    Task<Result> SetSessionLifetimeAsync(int hours, CancellationToken cancellationToken);

    /// <summary>
    /// Sets the company's time zone (GH #53), one of <see cref="CompanyTime.Zones"/>, in the same transaction as its audit row, which
    /// holds the zone in effect before and after. It decides later dates only: no stored date changes.
    /// </summary>
    Task<Result> SetTimeZoneAsync(string? zone, CancellationToken cancellationToken);

    /// <summary>
    /// Sets the last closed day (GH #786), before the company's today, or reopens everything with null, in the same transaction as its
    /// audit row, which holds the old and the new value. Moving it back reopens the days after it.
    /// </summary>
    Task<Result> SetClosedUntilAsync(DateOnly? closedUntil, CancellationToken cancellationToken);

    /// <summary>
    /// Sets the payment term of invoices that state no due date (GH #74), 0 to 365 days, or puts the 14 days back with null, in the same
    /// transaction as its audit row, which holds the old and the new value. No stored due date changes.
    /// </summary>
    Task<Result> SetPaymentTermAsync(int? days, CancellationToken cancellationToken);
}

internal sealed record StoredCompanyAddress(string? Line1, string? Line2, string? City, string? PostalCode);

/// <summary>The request as the caller typed it: empty means "clear this field", not "keep the old one".</summary>
internal sealed record CompanyProfileInput(
    string Name,
    string? TaxId,
    string? AddressLine1,
    string? AddressLine2,
    string? City,
    string? PostalCode,
    string? Email,
    string? Phone);

/// <summary>The legal details as the caller typed them: an empty text means "clear this field".</summary>
internal sealed record CompanyLegalDetailsInput(string? Iban, string? SecondTaxId, string? LegalForm, bool IssueEQaime);
