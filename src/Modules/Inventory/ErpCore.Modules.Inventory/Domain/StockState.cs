using ErpCore.Infrastructure.Persistence;
using ErpCore.SharedKernel;

namespace ErpCore.Modules.Inventory.Domain;

/// <summary>
/// A state the company added to its list, for example "Defective" (plan 58). It is deactivated, never deleted, so a later line or
/// movement keeps a valid state.
/// </summary>
internal sealed class StockState : ITenantOwned
{
    /// <summary>The name of the built-in state.</summary>
    public const string BuiltInNewName = "New";

    /// <summary>
    /// The built-in state's name in the other languages the screens word it in. No state may take one of them either, or a company
    /// working in that language would see the same name twice.
    /// </summary>
    private static readonly string[] TranslatedNewNames = ["Yeni", "Новий", "Nowy", "Neu"];

    public const int MaxNameLength = 100;

    private StockState()
    {
        Name = string.Empty;
        NormalizedName = string.Empty;
    }

    public StockStateId Id { get; private set; }

    public TenantId TenantId { get; private set; }

    public string Name { get; private set; }

    /// <summary>The name in upper case: two states of one company cannot differ by case alone.</summary>
    public string NormalizedName { get; private set; }

    public bool CanBeSold { get; private set; }

    public bool IsActive { get; private set; }

    public int Version { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset UpdatedAt { get; private set; }

    /// <summary><paramref name="name"/> is already cleaned: trimmed, in normal form C and checked.</summary>
    public static StockState Create(TenantId tenantId, string name, bool canBeSold, bool isActive, DateTimeOffset now) =>
        new()
        {
            Id = StockStateId.New(),
            TenantId = tenantId,
            Name = name,
            NormalizedName = Key(name),
            CanBeSold = canBeSold,
            IsActive = isActive,
            Version = 1,
            CreatedAt = now,
            UpdatedAt = now,
        };

    /// <summary>The Azerbaijani capital İ counts as I: <c>ToUpperInvariant</c> would keep "İstifadə" apart from "istifadə".</summary>
    public static string Key(string name) => name.Replace('İ', 'I').ToUpperInvariant();

    /// <summary>Whether <paramref name="name"/> is the built-in state's name in any language, whatever its case.</summary>
    public static bool IsBuiltInName(string name) =>
        TranslatedNewNames.Append(BuiltInNewName).Any(taken => Key(taken) == Key(name));

    /// <summary>A request that changes nothing leaves the row, its version and the audit log alone.</summary>
    public void Update(string name, bool canBeSold, bool isActive, DateTimeOffset now)
    {
        if (name == Name && canBeSold == CanBeSold && isActive == IsActive)
        {
            return;
        }

        Name = name;
        NormalizedName = Key(name);
        CanBeSold = canBeSold;
        IsActive = isActive;
        Version++;
        UpdatedAt = now;
    }
}
