namespace ErpCore.Modules.Inventory.Contracts;

/// <summary>
/// The inventory permissions: reading warehouses, balances and movements; posting movements and editing warehouses; and changing the
/// company's inventory settings (for example whether stock may go negative).
/// </summary>
public static class InventoryPermissions
{
    public const string Read = "inventory.read";

    public const string Write = "inventory.write";

    public const string SettingsManage = "inventory.settings.manage";

    public static IReadOnlyList<string> All { get; } = [Read, Write, SettingsManage];
}
