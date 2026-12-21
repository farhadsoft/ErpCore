namespace ErpCore.Modules.Catalog.Contracts;

/// <summary>
/// The catalog permissions: reading the VAT rates, units, products and prices; changing products, their barcodes and the price
/// lists; and choosing which legal VAT rates the company offers and which is its default (ADR-0009). The generic record routes over
/// <c>product</c> authorize these, not <c>metadata.records.*</c>.
/// </summary>
public static class CatalogPermissions
{
    public const string Read = "catalog.read";

    public const string Write = "catalog.write";

    /// <summary>Switches a legal VAT rate on or off for the company and makes one the default. Admin only: no other starter role holds it.</summary>
    public const string VatManage = "catalog.vat.manage";

    public static IReadOnlyList<string> All { get; } = [Read, Write, VatManage];
}
