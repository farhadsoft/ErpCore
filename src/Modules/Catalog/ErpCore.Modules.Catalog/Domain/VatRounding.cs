using ErpCore.Modules.Catalog.Contracts;

namespace ErpCore.Modules.Catalog.Domain;

/// <summary>
/// The VAT rounding rule of each country, defined once. Poland rounds the totals of each rate; every other country rounds each line.
/// The VAT is always two decimals and the midpoint is always away from zero. Sales applies the rule through <c>IVatPolicyQuery</c>.
/// </summary>
internal static class VatRounding
{
    public const int Decimals = 2;

    public const MidpointRounding Midpoint = MidpointRounding.AwayFromZero;

    public static VatRoundingMode For(string country) =>
        string.Equals(country, "PL", StringComparison.Ordinal) ? VatRoundingMode.PerRateTotals : VatRoundingMode.PerLine;
}
