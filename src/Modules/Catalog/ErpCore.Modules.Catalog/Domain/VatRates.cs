using ErpCore.Modules.Catalog.Contracts;

namespace ErpCore.Modules.Catalog.Domain;

/// <summary>
/// One VAT rate of one country: its code (as a document writes it), its percent, what it means for the form
/// (<see cref="VatCategory"/>) and the wording the country's form prints for it, when it has one.
/// </summary>
internal sealed record VatRate(
    string Country,
    string Code,
    decimal Percent,
    VatCategory Category,
    string? Label,
    DateOnly ValidFrom,
    DateOnly? ValidTo);

/// <summary>
/// The VAT rates of the countries the product supports, as a static table: a rate is law, so it is code and not a tenant table.
/// Whether a company offers a rate, and which one is its default, is the company's setting (<see cref="VatRateSetting"/>, ADR-0009);
/// it never changes a rate's percent, category, label or dates. A document asks for the rates valid on its own date, which is why
/// every row carries its validity window. The table is internal; Sales reads the rates through <c>IVatPolicyQuery</c>.
///
/// The AZ rows carry the portal form's own column wording (2024 guide p. 7): the zero-rate column, the exempt column and the
/// not-subject column. The 18 % column reads "ƏDV 18%" instead of the form's wording, which uses "faiz": the owner's no-riba rule
/// (decision of 2026-12-10) refuses that word in the UI in every sense, the percent sense included. The two zero-percent ones are separate rows, never one flag: the form prints them in
/// different columns. PL gets a not-subject row because it already has an exempt one; UA and DE have neither, so neither is
/// invented here.
/// </summary>
internal static class VatRates
{
    private static readonly VatRate[] Table =
    [
        new("PL", "23", 23m, VatCategory.Taxable, null, new DateOnly(2011, 1, 1), null),
        new("PL", "8", 8m, VatCategory.Taxable, null, new DateOnly(2011, 1, 1), null),
        new("PL", "5", 5m, VatCategory.Taxable, null, new DateOnly(2011, 1, 1), null),
        new("PL", "0", 0m, VatCategory.Taxable, null, new DateOnly(2011, 1, 1), null),
        new("PL", "zw", 0m, VatCategory.Exempt, null, new DateOnly(2011, 1, 1), null),
        new("PL", "np", 0m, VatCategory.NotSubject, null, new DateOnly(2011, 1, 1), null),
        new("UA", "20", 20m, VatCategory.Taxable, null, new DateOnly(2017, 1, 1), null),
        new("UA", "7", 7m, VatCategory.Taxable, null, new DateOnly(2017, 1, 1), null),
        new("UA", "0", 0m, VatCategory.Taxable, null, new DateOnly(2017, 1, 1), null),
        new("AZ", "18", 18m, VatCategory.Taxable, "ƏDV 18%", new DateOnly(2001, 1, 1), null),
        new("AZ", "0", 0m, VatCategory.Taxable, "ƏDV-yə «0» (sıfır) dərəcə ilə cəlb olunan", new DateOnly(2001, 1, 1), null),
        new("AZ", "zw", 0m, VatCategory.Exempt, "ƏDV-dən azad olunan", new DateOnly(2001, 1, 1), null),
        new("AZ", "np", 0m, VatCategory.NotSubject, "ƏDV-yə cəlb olunmayan", new DateOnly(2001, 1, 1), null),
        new("DE", "19", 19m, VatCategory.Taxable, null, new DateOnly(2021, 1, 1), null),
        new("DE", "7", 7m, VatCategory.Taxable, null, new DateOnly(2021, 1, 1), null),
        new("DE", "0", 0m, VatCategory.Taxable, null, new DateOnly(2021, 1, 1), null),
    ];

    /// <summary>Every rate of one country that is valid on <paramref name="on"/>; empty for an unknown country.</summary>
    public static IReadOnlyList<VatRate> For(string country, DateOnly on) =>
        [.. Table.Where(rate => rate.Country == country && Valid(rate, on))];

    /// <summary>The rate of a country under a code on a date, or null when the country has no such code then.</summary>
    public static VatRate? Find(string country, string code, DateOnly on) =>
        Table.FirstOrDefault(rate =>
            rate.Country == country && string.Equals(rate.Code, code, StringComparison.Ordinal) && Valid(rate, on));

    private static bool Valid(VatRate rate, DateOnly on) =>
        rate.ValidFrom <= on && (rate.ValidTo is null || on <= rate.ValidTo);
}
