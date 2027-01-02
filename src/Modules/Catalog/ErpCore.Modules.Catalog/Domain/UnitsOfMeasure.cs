namespace ErpCore.Modules.Catalog.Domain;

/// <summary>
/// The units of measure a product may be sold in, as UN/ECE Recommendation 20 codes. A box, a pack and a roll are package types of
/// Recommendation 21 (BX, PK, RO), which a unit code writes with an X before them: XBX, XPK, XRO (EN 16931, rule BR-CL-23; listed in
/// Peppol's UNECERec20). A fixed list is enough for v0.1; a company's own units would be a tenant table, not an enum in every
/// definition.
/// </summary>
internal static class UnitsOfMeasure
{
    public const string Pieces = "C62";

    /// <summary>Every code the <c>unit</c> field offers, in the order the form shows them.</summary>
    public static IReadOnlyList<string> Codes { get; } = ["C62", "KGM", "GRM", "LTR", "MTR", "MTK", "HUR", "DAY", "SET", "KMT", "XBX", "XPK", "XRO"];

    public static bool Contains(string code) => Codes.Contains(code, StringComparer.Ordinal);
}
