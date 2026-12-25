namespace ErpCore.Modules.Inventory.Contracts;

/// <summary>
/// The inventory permissions: reading warehouses, balances and movements; posting movements and editing warehouses; and changing the
/// company's inventory settings (for example whether stock may go negative). Seeing what goods cost is its own permission, which
/// writing stock does not include; ask for it through <see cref="ICostAccess"/>.
/// </summary>
public static class InventoryPermissions
{
    public const string Read = "inventory.read";

    public const string Write = "inventory.write";

    public const string SettingsManage = "inventory.settings.manage";

    public const string CostRead = "inventory.cost.read";

    /// <summary>Entering opening stock. Admin only: no starter role but Admin, which holds <c>*</c>, has it.</summary>
    public const string Opening = "inventory.opening";

    /// <summary>Recording what arrived of a transfer that is on the way. Sending one stays <see cref="Write"/>.</summary>
    public const string TransferReceive = "inventory.transfer.receive";

    public static IReadOnlyList<string> All { get; } = [Read, Write, SettingsManage, CostRead, Opening, TransferReceive];
}
