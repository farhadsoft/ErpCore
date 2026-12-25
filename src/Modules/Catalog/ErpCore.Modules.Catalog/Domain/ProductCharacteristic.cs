using System.Buffers;
using System.Globalization;
using System.Text;
using ErpCore.Infrastructure.Persistence;
using ErpCore.SharedKernel;

namespace ErpCore.Modules.Catalog.Domain;

/// <summary>
/// One value of a product's characteristic, for example a series, a shade or a size (plan 58 part B). It is a text of that product
/// alone. It is deactivated, never deleted, so a later line or movement keeps a valid value.
/// </summary>
internal sealed class ProductCharacteristic : ITenantOwned
{
    public const int MaxValueLength = 100;

    private ProductCharacteristic()
    {
        Value = string.Empty;
        NormalizedValue = string.Empty;
    }

    public ProductCharacteristicId Id { get; private set; }

    public TenantId TenantId { get; private set; }

    public ProductId ProductId { get; private set; }

    public string Value { get; private set; }

    /// <summary>The value in upper case: two values of one product cannot differ by case alone.</summary>
    public string NormalizedValue { get; private set; }

    public bool IsActive { get; private set; }

    public int Version { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset UpdatedAt { get; private set; }

    /// <summary>
    /// The typed text as it is stored: trimmed and in normal form C. It prints on documents, so it holds no control, line-breaking or
    /// invisible formatting character.
    /// </summary>
    public static Result<string> Clean(string? text)
    {
        var value = text?.Trim() ?? string.Empty;
        if (!Printable(value))
        {
            return Refused("A value cannot hold control or invisible characters.");
        }

        value = value.Normalize(NormalizationForm.FormC);
        return value.Length is 0 or > MaxValueLength
            ? Refused($"A value is 1 to {MaxValueLength} characters.")
            : Result.Success(value);
    }

    /// <summary>
    /// The Azerbaijani İ and ı count as I: <c>ToUpperInvariant</c> would keep "İpək" apart from "ipək", and "Qırmızı" from
    /// "QIRMIZI".
    /// </summary>
    public static string Key(string value) => value.Replace('İ', 'I').Replace('ı', 'I').ToUpperInvariant();

    /// <summary><paramref name="value"/> is already cleaned (<see cref="Clean"/>).</summary>
    public static ProductCharacteristic Create(TenantId tenantId, ProductId productId, string value, DateTimeOffset now) =>
        new()
        {
            Id = ProductCharacteristicId.New(),
            TenantId = tenantId,
            ProductId = productId,
            Value = value,
            NormalizedValue = Key(value),
            IsActive = true,
            Version = 1,
            CreatedAt = now,
            UpdatedAt = now,
        };

    /// <summary>A request that changes nothing leaves the row, its version and the audit log alone.</summary>
    public void Update(string value, bool isActive, DateTimeOffset now)
    {
        if (value == Value && isActive == IsActive)
        {
            return;
        }

        Value = value;
        NormalizedValue = Key(value);
        IsActive = isActive;
        Version++;
        UpdatedAt = now;
    }

    /// <summary>
    /// False for a hidden character, and for half of a surrogate pair: <c>Normalize</c> throws on that, and a rune enumeration
    /// would read it as an ordinary U+FFFD.
    /// </summary>
    private static bool Printable(string text)
    {
        for (var rest = text.AsSpan(); !rest.IsEmpty;)
        {
            if (Rune.DecodeFromUtf16(rest, out var rune, out var used) != OperationStatus.Done || Hidden(rune))
            {
                return false;
            }

            rest = rest[used..];
        }

        return true;
    }

    private static bool Hidden(Rune rune) => Rune.GetUnicodeCategory(rune) is UnicodeCategory.Control
        or UnicodeCategory.Format or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator

        // A noncharacter such as U+FFFE would make Normalize throw.
        or UnicodeCategory.OtherNotAssigned;

    private static Result<string> Refused(string message) =>
        Result.Failure<string>(new Error(
            "catalog.characteristic_invalid",
            message,
            new Dictionary<string, IReadOnlyList<string>> { ["/value"] = [message] }));
}
