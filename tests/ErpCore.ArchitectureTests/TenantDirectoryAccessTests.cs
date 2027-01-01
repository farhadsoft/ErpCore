namespace ErpCore.ArchitectureTests;

/// <summary>
/// <c>ITenantDirectory</c> answers the id of every company of the installation (GH #775). It exists for work the app does on its own
/// over all companies, at start or in the background; a request that used it would reach past its own company. So its users are named here, and a new one is a deliberate edit.
/// </summary>
public sealed class TenantDirectoryAccessTests
{
    private static readonly string[] Allowed =
    [
        "src/Modules/Catalog/ErpCore.Modules.Catalog/Infrastructure/StandardPriceTypesRunner.cs",
        "src/Modules/Identity/ErpCore.Modules.Identity.Contracts/Queries/ITenantDirectory.cs",
        "src/Modules/Identity/ErpCore.Modules.Identity/IdentityModule.cs",
        "src/Modules/Identity/ErpCore.Modules.Identity/Infrastructure/TenantDirectory.cs",
        "src/Modules/Inventory/ErpCore.Modules.Inventory/Infrastructure/StockBalancesCheck.cs",
        "src/Modules/Ledger/ErpCore.Modules.Ledger/Infrastructure/JournalTotalsCheck.cs",
        "src/Modules/Ledger/ErpCore.Modules.Ledger/Infrastructure/UnpostedCheck.cs",
        "src/Modules/Reporting/ErpCore.Modules.Reporting/Infrastructure/StockBooksCheck.cs",
    ];

    [Fact]
    public void Only_the_named_background_work_lists_every_company()
    {
        var files = Directory.EnumerateFiles(Path.Combine(Repo.Root, "src"), "*.cs", SearchOption.AllDirectories)
            .Select(file => (Path: file, Relative: Path.GetRelativePath(Repo.Root, file).Replace('\\', '/')))
            .Where(file => !file.Relative.Contains("/obj/", StringComparison.Ordinal) && !file.Relative.Contains("/bin/", StringComparison.Ordinal))
            .ToList();
        Assert.True(files.Count > 100, $"Expected the source tree under {Repo.Root}/src, found {files.Count} files.");

        var users = files
            .Where(file => File.ReadAllText(file.Path).Contains("ITenantDirectory", StringComparison.Ordinal))
            .Select(file => file.Relative)
            .Order(StringComparer.Ordinal)
            .ToList();

        Assert.Equal(Allowed, users);
    }
}
