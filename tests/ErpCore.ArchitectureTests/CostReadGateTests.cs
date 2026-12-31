using System.Text.RegularExpressions;

namespace ErpCore.ArchitectureTests;

/// <summary>
/// Two contract reads answer with a cost and check no permission themselves: <c>ISalesCostQuery</c> (what sold goods cost) and
/// <c>ICostPriceListQuery</c> (the cost list). So one class in Reporting uses them, and one in Inventory the cost list
/// (ERPCO-959), and every method of both asks <c>ICostAccess</c> before it reads (ERPCO-601). A new user of either read is a deliberate edit of this list, and needs the same check.
/// </summary>
public sealed partial class CostReadGateTests
{
    private const string Gate = "src/Modules/Reporting/ErpCore.Modules.Reporting/Infrastructure/CostReads.cs";

    private const string OpeningGate = "src/Modules/Inventory/ErpCore.Modules.Inventory/Infrastructure/OpeningCostPrices.cs";

    /// <summary>The declarations, the implementations and their registrations, and the gate.</summary>
    private static readonly string[] Allowed =
    [
        "src/Modules/Catalog/ErpCore.Modules.Catalog.Contracts/Queries/IPriceListQuery.cs",
        "src/Modules/Catalog/ErpCore.Modules.Catalog/CatalogModule.cs",
        "src/Modules/Catalog/ErpCore.Modules.Catalog/Infrastructure/CostPriceListQuery.cs",
        "src/Modules/Inventory/ErpCore.Modules.Inventory.Contracts/Queries/ISalesCostQuery.cs",
        "src/Modules/Inventory/ErpCore.Modules.Inventory/Infrastructure/SalesCostQuery.cs",
        "src/Modules/Inventory/ErpCore.Modules.Inventory/InventoryModule.cs",
        Gate,
        OpeningGate,
    ];

    [Fact]
    public void Only_the_gates_use_the_two_cost_reads()
    {
        var files = Directory.EnumerateFiles(Path.Combine(Repo.Root, "src"), "*.cs", SearchOption.AllDirectories)
            .Select(file => (Path: file, Relative: Path.GetRelativePath(Repo.Root, file).Replace('\\', '/')))
            .Where(file => !file.Relative.Contains("/obj/", StringComparison.Ordinal)
                && !file.Relative.Contains("/bin/", StringComparison.Ordinal))
            .ToList();
        Assert.True(files.Count > 100, $"Expected the source tree under {Repo.Root}/src, found {files.Count} files.");

        var users = files
            .Where(file => CostRead().IsMatch(File.ReadAllText(file.Path)))
            .Select(file => file.Relative)
            .Order(StringComparer.Ordinal);

        Assert.Equal(Allowed.Order(StringComparer.Ordinal), users);
    }

    [Fact]
    public void Every_method_of_the_gate_asks_for_the_cost_right_before_it_reads()
    {
        var source = File.ReadAllText(Path.Combine(Repo.Root, Gate));
        var declaration = Declaration().Match(source);
        Assert.True(declaration.Success, "The gate takes ICostAccess and the two reads in its primary constructor.");
        var (access, sales, list) = (declaration.Groups["access"].Value, declaration.Groups["sales"].Value, declaration.Groups["list"].Value);

        // A read is named once in each method and nowhere else: a field, a property or a method of another shape would hand it out unchecked.
        var body = source[(declaration.Index + declaration.Length)..];
        Assert.Equal(3, Regex.Count(body, $@"\b({sales}|{list})\b"));
        var methods = Method().Split(body);
        Assert.DoesNotMatch($@"\b({sales}|{list})\b", methods[0]);
        Assert.Equal(3, methods.Length - 1);

        foreach (var method in methods[1..])
        {
            var check = Regex.Match(
                method,
                $@"\A[^{{}}]*\)\s*\{{\s*if \(!await {access}\.CanReadAsync\(cancellationToken\)\)\s*\{{\s*return Result\.Failure<");
            Assert.True(check.Success, $"A method of the gate does not start with the check:\n{method}");
            Assert.Single(Regex.Matches(method, $@"\b({sales}|{list})\b"));
        }
    }

    [Fact]
    public void The_opening_stock_gate_asks_for_the_cost_right_before_it_reads()
    {
        var source = File.ReadAllText(Path.Combine(Repo.Root, OpeningGate));
        var declaration = Regex.Match(source, @"class OpeningCostPrices\(ICostAccess access, ICostPriceListQuery costList\)");
        Assert.True(declaration.Success, "The gate takes ICostAccess and the cost list in its primary constructor.");

        // One method, whose first words are the check; the list is named in the same condition after it, and once more behind it.
        var methods = Method().Split(source[(declaration.Index + declaration.Length)..]);
        Assert.Equal(2, methods.Length);
        Assert.DoesNotMatch(@"\bcostList\b", methods[0]);
        Assert.Matches(
            @"\A[^{}]*\)\s*\{\s*if \(!await access\.CanReadAsync\(cancellationToken\)\s*\|\| await costList\.FindAsync\([^{}]*\{ \} costs\s*\|\| [^{}|&]*\)\s*\{\s*return new Dictionary<Guid, decimal>\(\);\s*\}",
            methods[1]);
        Assert.Equal(2, Regex.Count(methods[1], @"\bcostList\b"));
    }

    [GeneratedRegex(@"\b(ISalesCostQuery|ICostPriceListQuery)\b")]
    private static partial Regex CostRead();

    [GeneratedRegex(@"class CostReads\(ICostAccess (?<access>\w+), ISalesCostQuery (?<sales>\w+), ICostPriceListQuery (?<list>\w+)\)")]
    private static partial Regex Declaration();

    [GeneratedRegex(@"\b(?:public|internal|private|protected) (?:async )?Task<")]
    private static partial Regex Method();
}
