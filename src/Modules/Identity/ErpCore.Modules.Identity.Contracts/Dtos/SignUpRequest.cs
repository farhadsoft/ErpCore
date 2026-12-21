namespace ErpCore.Modules.Identity.Contracts;

/// <summary>A new company and its first administrator. The country and currency are upper-case ISO codes (<c>PL</c>, <c>PLN</c>).</summary>
public sealed record SignUpRequest(string CompanyName, string CountryCode, string BaseCurrency, string? TaxId, string Email, string Password)
{
    // The generated ToString would print the password.
    public override string ToString() => nameof(SignUpRequest);
}
