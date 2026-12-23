using ErpCore.Infrastructure.Import;

namespace ErpCore.Modules.Metadata.Application.Import;

/// <summary>
/// What a file may carry for one entity. <see cref="Unsupported"/> fields exist but are not loaded from a file yet;
/// <see cref="Defaulted"/> ones are required of a record but not of a row, because the module fills them in; a
/// <see cref="TextOnly"/> value loses its leading zeros in a number cell, so it is refused there. <see cref="Key"/> is the field a
/// person finds the record by.
/// </summary>
internal sealed record ImportProfile(
    string Entity,
    string Key,
    IReadOnlySet<string> Unsupported,
    IReadOnlySet<string> Defaulted,
    IReadOnlySet<string> TextOnly)
{
    /// <summary>The largest upload; <see cref="Limits"/> bounds what it unpacks to.</summary>
    public const int MaxBytes = 2 * 1024 * 1024;

    public static readonly ImportLimits Limits = new(
        Rows: 2_000,
        Columns: 30,
        CellLength: 1_000,
        ZipEntries: 200,
        UnpackedBytes: 5 * 1024 * 1024);

    private static readonly ImportProfile Product = new(
        "product",
        "code",
        new HashSet<string>(StringComparer.Ordinal) { "group", "isActive" },
        new HashSet<string>(StringComparer.Ordinal) { "unit", "kind", "vatRate" },
        new HashSet<string>(StringComparer.Ordinal) { "code" });

    private static readonly ImportProfile Customer = new(
        "customer",
        "taxId",
        new HashSet<string>(StringComparer.Ordinal) { "group", "isActive", "creditLimit" },
        new HashSet<string>(StringComparer.Ordinal) { "country", "kind" },
        new HashSet<string>(StringComparer.Ordinal) { "taxId" });

    /// <summary>The profile of an entity that can be loaded from a file; null for every other name.</summary>
    public static ImportProfile? Find(string entity) => entity switch
    {
        "product" => Product,
        "customer" => Customer,
        _ => null,
    };
}
