namespace ErpCore.Modules.Identity.Contracts;

/// <summary>
/// A new company and its first administrator. The country and currency are upper-case ISO codes (<c>PL</c>, <c>PLN</c>).
/// <see cref="IsVatPayer"/> is the answer of the sign-up page (decision 181); null when nothing asked, and then nothing about VAT is set up.
/// <see cref="PersonName"/> is the first administrator's name, which becomes their employee record; blank when not asked, and then
/// the app asks at the first document.
/// </summary>
public sealed record SignUpRequest(
    string CompanyName, string CountryCode, string BaseCurrency, string? TaxId, string Email, string Password, bool? IsVatPayer = null,
    string? PersonName = null)
{
    // The generated ToString would print the password.
    public override string ToString() => nameof(SignUpRequest);
}
