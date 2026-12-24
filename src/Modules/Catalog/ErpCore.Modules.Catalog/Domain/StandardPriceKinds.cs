namespace ErpCore.Modules.Catalog.Domain;

/// <summary>A standard price type: the code stored in <c>price_lists.standard_kind</c> and the name its list is created with.</summary>
internal sealed record StandardPriceKind(string Code, string Name);

/// <summary>
/// The three price types every company has (GH #775). The names are stored data, the same in every UI language.
/// </summary>
internal static class StandardPriceKinds
{
    /// <summary>What the goods cost. Shown only with the cost permission, never the default, never given to sales.</summary>
    public const string Cost = "cost";

    public const string Sale = "sale";

    public const string Wholesale = "wholesale";

    public static IReadOnlyList<StandardPriceKind> All { get; } =
    [
        new(Cost, "Maya"),
        new(Sale, "Satış"),
        new(Wholesale, "Topdan"),
    ];
}
