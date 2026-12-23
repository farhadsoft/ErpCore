using System.Text.RegularExpressions;

namespace ErpCore.ArchitectureTests;

/// <summary>
/// A migration that changes role permissions goes through <c>PermissionMigrations</c>, which records the change in the audit trail
/// (GH #125). A statement written by hand leaves none.
/// </summary>
public sealed partial class PermissionGrantAuditTests
{
    /// <summary>They had run before the helper existed; editing them would record nothing. This list does not grow.</summary>
    private static readonly string[] WrittenBeforeTheHelper =
    [
        "20261126174612_RenameMetadataReadPermission",
        "20261126183854_GrantAccountantRecordsWrite",
        "20261127101025_GrantPartiesPermissions",
        "20261127111820_GrantCatalogPermissions",
        "20261127121417_GrantInventoryPermissions",
        "20261128080429_GrantSalesPermissions",
        "20261128105003_GrantLedgerPermissions",
        "20261128173000_GrantPaymentsPermissions",
        "20261128192631_GrantSalesSendPermission",
        "20261128212538_GrantSalesCreditPermission",
        "20261129190000_GrantReportingPermissions",
    ];

    [Fact]
    public void No_new_migration_writes_role_permissions_by_hand()
    {
        var writers = Directory.EnumerateFiles(Path.Combine(Repo.Root, "src"), "*.cs", SearchOption.AllDirectories)
            .Where(file => file.Replace('\\', '/').Contains("/Migrations/", StringComparison.Ordinal))
            .Where(file => DirectWrite().IsMatch(File.ReadAllText(file)))
            .Select(file => Path.GetFileNameWithoutExtension(file))
            .Order(StringComparer.Ordinal)
            .ToArray();

        Assert.Equal(WrittenBeforeTheHelper, writers);
    }

    [GeneratedRegex(
        """(INSERT\s+INTO|UPDATE|DELETE\s+FROM|MERGE\s+INTO|TRUNCATE(\s+TABLE)?|COPY)\s+(ONLY\s+)?("?identity"?\s*\.\s*)?"?tenant_role_permissions\b|\b(InsertData|UpdateData|DeleteData)\s*\([^;]*tenant_role_permissions""",
        RegexOptions.IgnoreCase)]
    private static partial Regex DirectWrite();
}
