using ErpCore.Modules.Audit.Contracts;
using ErpCore.Modules.Catalog.Contracts;
using ErpCore.Modules.Identity.Contracts;
using ErpCore.Modules.Inventory.Contracts;
using ErpCore.Modules.Metadata.Contracts;
using ErpCore.Modules.Parties.Contracts;
using ErpCore.Modules.Payments.Contracts;
using ErpCore.Modules.Reporting.Contracts;
using ErpCore.Modules.Ledger.Contracts;
using ErpCore.Modules.Sales.Contracts;

namespace ErpCore.Modules.Identity.Domain;

/// <summary>
/// The roles every new company starts with. The first user becomes its <see cref="Admin"/>, which holds every permission; the others
/// are filled in as the modules declare theirs. Changing a starter role here does not touch companies that already exist.
/// </summary>
internal static class StarterRoles
{
    public const string Admin = "Admin";

    /// <summary>Sells like <c>Sales</c>, and also records what the own shop spent today (decision 133).</summary>
    public const string ShopManager = "Shop manager";

    /// <summary>
    /// A cashier's day at the counter (decision 183): sells, takes money, adds a customer and takes goods back with the money. It adds
    /// a customer and changes none (ERPCO-787). No report, no sending, no receiving of goods, no undoing of a payment and no expense:
    /// whoever writes what the till paid also holds <see cref="ShopExpenses"/> (decision 193). Returns and refunds are dated today and
    /// stay in the own shop for a member limited to it; that is the member's limit, not this role.
    /// </summary>
    public const string Cashier = "Cashier";

    /// <summary>
    /// Only the right to write what the own shop's till paid (decision 193). The administrator ticks it beside <see cref="Cashier"/>
    /// for whom they want.
    /// </summary>
    public const string ShopExpenses = "Shop expenses";

    /// <summary>
    /// Only the right to change prices and discounts on sales documents (decision 36). The administrator ticks it beside a selling role
    /// for whom they want; no other role but <see cref="Admin"/> has the right.
    /// </summary>
    public const string PriceEditor = "Price editor";

    private const string AllPermissions = "*";

    /// <summary>What a seller may do. The shop manager's list is built from it, so a right added here reaches both.</summary>
    private static readonly string[] SellerPermissions =
    [
        MetadataPermissions.DefinitionsRead,
        MetadataPermissions.RecordsRead,
        MetadataPermissions.RecordsWrite,
        PartiesPermissions.Read,
        PartiesPermissions.Write,
        CatalogPermissions.Read,
        InventoryPermissions.Read,
        InventoryPermissions.TransferReceive,
        SalesPermissions.Read,
        SalesPermissions.Write,
        SalesPermissions.Post,
        SalesPermissions.Send,
        SalesPermissions.Credit,
        PaymentsPermissions.Read,
        PaymentsPermissions.Write,
        PaymentsPermissions.Refund,
        ReportingPermissions.SalesReport,
        ReportingPermissions.Dashboard,
        IdentityPermissions.EmployeesRead,
    ];

    /// <summary>Role name and the permissions it grants.</summary>
    public static IReadOnlyList<(string Name, string[] Permissions)> All { get; } =
    [
        (Admin, [AllPermissions]),
        ("Accountant",
            [
                MetadataPermissions.DefinitionsRead,
                MetadataPermissions.RecordsRead,
                MetadataPermissions.RecordsWrite,
                PartiesPermissions.Read,
                PartiesPermissions.Write,
                CatalogPermissions.Read,
                CatalogPermissions.Write,
                InventoryPermissions.Read,
                InventoryPermissions.SettingsManage,
                InventoryPermissions.CostRead,
                SalesPermissions.Read,
                SalesPermissions.Write,
                SalesPermissions.Post,
                SalesPermissions.Send,
                SalesPermissions.Credit,
                SalesPermissions.CreditPrice,
                LedgerPermissions.Read,
                LedgerPermissions.Manage,
                PaymentsPermissions.Read,
                PaymentsPermissions.Write,
                PaymentsPermissions.Refund,
                PaymentsPermissions.Reverse,
                PaymentsPermissions.Out,
                ReportingPermissions.SalesReport,
                ReportingPermissions.StockReport,
                ReportingPermissions.ReceivablesReport,
                ReportingPermissions.Dashboard,
                ReportingPermissions.Export,
                AuditPermissions.EntriesRead,
                IdentityPermissions.EmployeesRead,
            ]),
        (Cashier,
            [
                MetadataPermissions.DefinitionsRead,
                PartiesPermissions.Read,
                PartiesPermissions.AddCustomer,
                CatalogPermissions.Read,
                InventoryPermissions.Read,
                SalesPermissions.Read,
                SalesPermissions.Write,
                SalesPermissions.Post,
                SalesPermissions.Credit,
                PaymentsPermissions.Read,
                PaymentsPermissions.Write,
                PaymentsPermissions.Refund,
                IdentityPermissions.EmployeesRead,
            ]),
        (ShopExpenses, [PaymentsPermissions.ShopExpense]),
        (PriceEditor, [SalesPermissions.PriceEdit]),
        ("Sales", SellerPermissions),
        (ShopManager, [.. SellerPermissions, PaymentsPermissions.ShopExpense]),
        ("Warehouse",
            [
                MetadataPermissions.DefinitionsRead,
                MetadataPermissions.RecordsRead,
                PartiesPermissions.Read,
                CatalogPermissions.Read,
                CatalogPermissions.Write,
                InventoryPermissions.Read,
                InventoryPermissions.Write,
                InventoryPermissions.CostRead,
                InventoryPermissions.TransferReceive,
                IdentityPermissions.EmployeesRead,
                SalesPermissions.OrderTransfer,
            ]),
    ];
}
