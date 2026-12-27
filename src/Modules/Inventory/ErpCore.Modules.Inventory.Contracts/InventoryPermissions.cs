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

    /// <summary>
    /// Recording what arrived of a transfer that is on the way, and confirming goods sent back. Sending one, and taking back what never
    /// arrived, stay <see cref="Write"/>.
    /// </summary>
    public const string TransferReceive = "inventory.transfer.receive";

    /// <summary>
    /// Giving up goods on the way as lost, at their cost. Admin only: no starter role but Admin, which holds <c>*</c>, has it, and the
    /// Admin hands it out (decision 143).
    /// </summary>
    public const string TransferWriteOff = "inventory.transfer.writeoff";

    /// <summary>Cancelling a posted goods receipt. Admin only: no starter role but Admin, which holds <c>*</c>, has it.</summary>
    public const string ReceiptCancel = "inventory.receipt.cancel";

    public static IReadOnlyList<string> All { get; } = [Read, Write, SettingsManage, CostRead, Opening, TransferReceive, TransferWriteOff, ReceiptCancel];
}
