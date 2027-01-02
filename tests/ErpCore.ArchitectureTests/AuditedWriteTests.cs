using System.Text.RegularExpressions;

namespace ErpCore.ArchitectureTests;

/// <summary>
/// The audit trail is built from the change tracker, so a write that bypasses it (a bulk update or delete, or raw SQL that inserts a
/// row) would be a change nobody can see afterwards. Those calls are allowed only in the listed places, each with its reason.
/// </summary>
public sealed partial class AuditedWriteTests
{
    /// <summary>File, and why the call is safe: a read, or a statement whose rows must not be audited.</summary>
    private static readonly Dictionary<string, string> Allowed = new(StringComparer.Ordinal)
    {
        ["src/Modules/Audit/ErpCore.Modules.Audit/Infrastructure/AuditTrail.cs"] =
            "ExecuteSql: set_config('app.tenant_id', …, true) for the security event's own transaction, a session setting, not a row write",
        ["src/Modules/Identity/ErpCore.Modules.Identity/Infrastructure/MemberAdmin.cs"] =
            "ExecuteSql: the advisory lock on an invited address, a lock, not a write",
        ["src/Modules/Identity/ErpCore.Modules.Identity/Infrastructure/CompanyRowLock.cs"] =
            "ExecuteSql: the advisory lock on the company and SELECT … FOR UPDATE on its row, locks, not writes",
        ["src/Modules/Identity/ErpCore.Modules.Identity/Infrastructure/HostSessionStore.cs"] =
            "ExecuteDelete/ExecuteUpdate on identity.bff_sessions (sign-out, expiry, per-user cap, monotonic renew) and ExecuteSql: the per-user "
            + "advisory lock (GH #6); SqlQuery: the company's session lifetime read FOR SHARE, a lock; the row is a credential "
            + "AuditCapture.Skip never audits",
        ["src/Modules/Identity/ErpCore.Modules.Identity/Infrastructure/HostSessionRevoker.cs"] =
            "ExecuteDelete on identity.bff_sessions (a member disabled or revoked in one company, a password reset) and ExecuteUpdate of one "
            + "company's rows to its new session lifetime, inside the caller's transaction, whose own change is audited (GH #6); the row is a "
            + "credential AuditCapture.Skip never audits",
        ["src/Modules/Metadata/ErpCore.Modules.Metadata/Infrastructure/OverlayStore.cs"] =
            "FromSqlInterpolated: SELECT … FOR UPDATE on the entity's overlay head, a lock, not a write",
        ["src/Modules/Metadata/ErpCore.Modules.Metadata/Infrastructure/RecordStore.cs"] =
            "FromSqlRaw: the record list query (build/key/offset only through parameters), a read",
        ["src/Modules/Inventory/ErpCore.Modules.Inventory/Infrastructure/InventoryService.cs"] =
            "FromSql: SELECT … FOR UPDATE on the stock count being posted and on a warehouse being deactivated, locks, not writes",
        ["src/Modules/Inventory/ErpCore.Modules.Inventory/Infrastructure/CharacteristicPostingLock.cs"] =
            "ExecuteSql: transaction-scoped advisory lock on the company's characteristics, a lock, not a write",
        ["src/Modules/Inventory/ErpCore.Modules.Inventory/Infrastructure/StockDocumentService.cs"] =
            "FromSql: SELECT … FOR UPDATE on the opening document being cancelled or the transfer being received, a lock, not a write; the header change is saved through EF",
        ["src/Modules/Inventory/ErpCore.Modules.Inventory/Infrastructure/StockDocumentService.Drafts.cs"] =
            "FromSql: SELECT … FOR UPDATE on the draft being saved, marked or posted, a lock, not a write; the draft is saved through EF",
        ["src/Modules/Inventory/ErpCore.Modules.Inventory/Infrastructure/StockPostingService.ReceiptCancel.cs"] =
            "ExecuteSql: transaction-scoped advisory lock on the supplier's debt, a lock, not a write; the cancel's movements and balances are saved through EF",
        ["src/Modules/Inventory/ErpCore.Modules.Inventory/Infrastructure/StockPostingService.cs"] =
            "ExecuteSql/FromSql: zero-row placeholder and row lock; the balance change itself is saved through EF",
        ["src/Modules/Sales/ErpCore.Modules.Sales/Infrastructure/SalesService.cs"] =
            "FromSql/ExecuteSql: SELECT … FOR UPDATE on a document being posted or edited and the advisory lock on the invoice a credit note corrects, locks, not writes",
        ["src/Modules/Ledger/ErpCore.Modules.Ledger/Infrastructure/LedgerDbContext.cs"] =
            "ExecuteSql: transaction-scoped advisory lock on the company's chart, a lock, not a write",
        ["src/Modules/Ledger/ErpCore.Modules.Ledger/Infrastructure/JournalWriter.cs"] =
            "NpgsqlBatch: adds the entries it has just saved through EF to the day totals; the totals are sums of the journal, nobody's own change",
        ["src/Modules/Payments/ErpCore.Modules.Payments/Infrastructure/PaymentsService.cs"] =
            "ExecuteSql: transaction-scoped advisory lock on the invoice being paid, a lock, not a write",
        ["src/Modules/Payments/ErpCore.Modules.Payments/Infrastructure/PaymentRecording.cs"] =
            "ExecuteSql: transaction-scoped advisory lock on the invoice being posted and paid, a lock, not a write; the payment is added through EF",
        ["src/Modules/Payments/ErpCore.Modules.Payments/Infrastructure/AdvanceService.cs"] =
            "ExecuteSql: transaction-scoped advisory locks on the customer order the money belongs to and on the invoice it is taken back from, a lock, not a write",
        ["src/Modules/Payments/ErpCore.Modules.Payments/Infrastructure/OpeningAdvanceMoney.cs"] =
            "ExecuteSql: transaction-scoped advisory lock on the old advances of a customer, a lock, not a write",
        ["src/Modules/Payments/ErpCore.Modules.Payments/Infrastructure/OpeningAdvanceUses.cs"] =
            "ExecuteSql: transaction-scoped advisory lock on the invoice an old advance pays, a lock, not a write",
        ["src/Modules/Payments/ErpCore.Modules.Payments/Infrastructure/InvoiceCash.cs"] =
            "ExecuteSql: transaction-scoped advisory lock on the customer orders whose money the invoice used, a lock, not a write",
        ["src/Modules/Payments/ErpCore.Modules.Payments/Infrastructure/ExpenseService.cs"] =
            "ExecuteSql: transaction-scoped advisory lock on the expense being undone, a lock, not a write",
        ["src/Modules/Payments/ErpCore.Modules.Payments/Infrastructure/MoneyMoveService.cs"] =
            "ExecuteSql: transaction-scoped advisory lock on the transfer or the owner's money being undone, a lock, not a write",
        ["src/Modules/Payments/ErpCore.Modules.Payments/Infrastructure/CustomerDebtService.cs"] =
            "ExecuteSql: transaction-scoped advisory locks on the invoices and old debts being paid, locks, not writes",
        ["src/Modules/Payments/ErpCore.Modules.Payments/Infrastructure/TillCountService.cs"] =
            "ExecuteSql: transaction-scoped advisory lock on the count whose reason is given, a lock, not a write",
        ["src/Modules/Payments/ErpCore.Modules.Payments/Infrastructure/TillCover.cs"] =
            "ExecuteSql: transaction-scoped advisory lock on the till cash is paid from, a lock, not a write",
        ["src/Modules/Payments/ErpCore.Modules.Payments/Infrastructure/SupplierDebts.cs"] =
            "ExecuteSql: transaction-scoped advisory lock on the supplier's account, a lock, not a write",
        ["src/Modules/Payments/ErpCore.Modules.Payments/Infrastructure/ExpenseArticleService.cs"] =
            "ExecuteSql: transaction-scoped advisory lock on the company's expense articles, a lock, not a write",
        ["src/Modules/Sales/ErpCore.Modules.Sales/Infrastructure/VatStatusService.cs"] =
            "ExecuteSql: transaction-scoped advisory lock on the company's VAT status, a lock, not a write; the row is added through EF",
        ["src/Modules/Sales/ErpCore.Modules.Sales/Infrastructure/InvoiceDocuments.cs"] =
            "ExecuteSql: transaction-scoped advisory lock on the invoice's first render, a lock, not a write",
        ["src/Modules/Sales/ErpCore.Modules.Sales/Infrastructure/InvoiceSender.cs"] =
            "ExecuteSql/SqlQuery: transaction-scoped advisory lock on the company's sends and the instance-wide count, neither a write",
        ["src/Modules/Catalog/ErpCore.Modules.Catalog/Infrastructure/VatRateSettingsService.cs"] =
            "ExecuteSql: transaction-scoped advisory lock on the company's VAT rate settings, a lock, not a write",
        ["src/Modules/Catalog/ErpCore.Modules.Catalog/Infrastructure/StandardPriceTypes.cs"] =
            "ExecuteSql: transaction-scoped advisory lock on the company's standard price types, a lock, not a write",
        ["src/Modules/Catalog/ErpCore.Modules.Catalog/Infrastructure/ProductGroupService.cs"] =
            "ExecuteSql: transaction-scoped advisory lock on the company's product tree, a lock, not a write",
        ["src/Modules/Catalog/ErpCore.Modules.Catalog/Infrastructure/CharacteristicMarkLock.cs"] =
            "ExecuteSql: transaction-scoped advisory lock on the company's characteristics, a lock, not a write",
        ["src/Modules/Catalog/ErpCore.Modules.Catalog/Infrastructure/PriceLock.cs"] =
            "ExecuteSql: transaction-scoped advisory lock on the company's prices, a lock, not a write",
        ["src/Modules/Catalog/ErpCore.Modules.Catalog/Infrastructure/ProductArticles.cs"] =
            "ExecuteSql: transaction-scoped advisory lock on the company's article switch, a lock, not a write; the switch is saved through EF",
        ["src/Modules/Catalog/ErpCore.Modules.Catalog/Infrastructure/PriceSettingService.cs"] =
            "FromSql: SELECT ... FOR UPDATE on the price document's header row, a lock, not a write",
        ["src/Modules/Parties/ErpCore.Modules.Parties/Infrastructure/PartyGroupService.cs"] =
            "ExecuteSql: transaction-scoped advisory lock on the company's counterparty tree, a lock, not a write",
    };

    [Fact]
    public void Only_the_listed_places_write_without_the_change_tracker()
    {
        var violations = new List<string>();
        var scanned = 0;

        foreach (var file in Directory.EnumerateFiles(Path.Combine(Repo.Root, "src", "Modules"), "*.cs", SearchOption.AllDirectories))
        {
            var relative = Path.GetRelativePath(Repo.Root, file).Replace('\\', '/');
            if (relative.Contains("/Migrations/", StringComparison.Ordinal) || relative.Contains("/obj/", StringComparison.Ordinal))
            {
                continue;
            }

            var code = File.ReadAllText(file);
            if (!BulkCall().IsMatch(code))
            {
                continue;
            }

            scanned++;
            if (!Allowed.ContainsKey(relative))
            {
                violations.Add($"{relative}: uses ExecuteUpdate/ExecuteDelete/ExecuteSql/FromSql, which the audit interceptor cannot see");
            }
        }

        Assert.True(scanned > 0, "the scan found no change-tracker bypass at all, so the allow-list proves nothing");
        Assert.Empty(violations);
    }

    // FromSql on a DbSet, and the Execute* family that returns rows affected without an entity change.
    [GeneratedRegex(@"\.(ExecuteUpdate|ExecuteUpdateAsync|ExecuteDelete|ExecuteDeleteAsync|ExecuteSql|ExecuteSqlAsync|ExecuteSqlRaw|ExecuteSqlRawAsync|FromSql|FromSqlRaw|FromSqlInterpolated)\s*\(")]
    private static partial Regex BulkCall();
}
