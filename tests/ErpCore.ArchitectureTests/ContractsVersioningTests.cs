using System.Text.RegularExpressions;

namespace ErpCore.ArchitectureTests;

/// <summary>Rule 10: ErpCore.Contracts is versioned; a breaking change needs a new ErpCore.Contracts.V{n} namespace.</summary>
public sealed partial class ContractsVersioningTests
{
    [GeneratedRegex(@"^ErpCore\.Contracts\.V\d+(\.|$)")]
    private static partial Regex VersionedNamespace();

    [Fact]
    public void Public_plugin_contract_types_live_in_a_versioned_namespace()
    {
        var violations = Solution.PluginContracts.GetExportedTypes()
            .Where(type => type.Namespace is null || !VersionedNamespace().IsMatch(type.Namespace))
            .Select(type => type.FullName)
            .ToList();

        Assert.Empty(violations);
    }
}
