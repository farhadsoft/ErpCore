namespace ErpCore.Modules.Catalog.Domain;

/// <summary>
/// A standard price type: the code stored in <c>price_lists.standard_kind</c> and the name its list is created with, in Azerbaijani and
/// in English.
/// </summary>
internal sealed record StandardPriceKind(string Code, string AzerbaijaniName, string EnglishName)
{
    /// <summary>The name a new list gets in a company of this country.</summary>
    public string NameFor(string countryCode) => StandardPriceKinds.IsAzerbaijani(countryCode) ? AzerbaijaniName : EnglishName;

    /// <summary>
    /// Whether a list the company already has carries this kind's name. The Azerbaijani name counts in every country, because every
    /// company got it before GH #1121; the English one counts only where it is the name a new list gets.
    /// </summary>
    public bool IsNamed(string name, string countryCode) =>
        string.Equals(name, AzerbaijaniName, StringComparison.Ordinal)
        || string.Equals(name, NameFor(countryCode), StringComparison.Ordinal);
}

/// <summary>
/// The three price types every company has (GH #775). The names are stored data, the same in every UI language: they are written once,
/// in the language of the company's book, and a stored name is never rewritten (GH #1121).
/// </summary>
internal static class StandardPriceKinds
{
    /// <summary>What the goods cost. Shown only with the cost permission, never the default, never given to sales.</summary>
    public const string Cost = "cost";

    public const string Sale = "sale";

    public const string Wholesale = "wholesale";

    public static IReadOnlyList<StandardPriceKind> All { get; } =
    [
        new(Cost, "Maya", "Cost"),
        new(Sale, "Satış", "Sales"),
        new(Wholesale, "Topdan", "Wholesale"),
    ];

    /// <summary>By the company's country, as the ledger names its accounts (<c>ChartProvisioner.Language</c>): Azerbaijani in AZ, else English.</summary>
    internal static bool IsAzerbaijani(string countryCode) => string.Equals(countryCode, "AZ", StringComparison.Ordinal);
}
