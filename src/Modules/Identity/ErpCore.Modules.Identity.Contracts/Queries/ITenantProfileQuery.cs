using ErpCore.SharedKernel;

namespace ErpCore.Modules.Identity.Contracts;

/// <summary>The current company's profile: the country whose tax rules apply to it and the currency its documents use.</summary>
public interface ITenantProfileQuery
{
    /// <summary>The current company, or null when no company is selected (a job without a tenant, an anonymous request).</summary>
    Task<TenantProfile?> GetCurrentAsync(CancellationToken cancellationToken);
}

/// <summary>
/// One company's profile as the business modules read it: the country whose tax rules apply, the currency, and what a document
/// prints for the seller. The logo path and content type are what a renderer opens; a document snapshots the address instead.
/// The legal details: the IBAN, a second tax number and the legal form, null when the company set none, and whether it
/// issues an e-qaimə (true unless it switched it off). The time zone is the one in effect, never empty: what the company set, or its
/// country's default; <see cref="CompanyTime"/> gives a date in it. Closed until is the last day of the closed period, or null
/// (<see cref="ClosedPeriod"/>). The display format is the saved JSON of how the company writes numbers, money and dates (ADR-0012), or
/// null when it saved none and the reader's or the document's language decides. The default payment term is the days from the issue
/// date to the due date of an invoice that states none, or null when the company set none and Sales uses its own (GH #74).
/// </summary>
public sealed record TenantProfile(
    TenantId TenantId,
    string CountryCode,
    Currency BaseCurrency,
    string Name,
    string? TaxId,
    CompanyAddress? Address,
    string? Email,
    string? Phone,
    string? LogoPath,
    string? LogoContentType,
    string? Iban,
    string? SecondTaxId,
    string? LegalForm,
    bool IssueEQaime,
    string TimeZone,
    DateOnly? ClosedUntil = null,
    string? DisplayFormat = null,
    int? DefaultPaymentTermDays = null);

/// <summary>A company's registered address, as a document prints it. Line 1 and the city are the minimum a postal address needs.</summary>
public sealed record CompanyAddress(string Line1, string? Line2, string City, string? PostalCode);
