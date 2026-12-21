using ArchUnitNET.xUnitV3;
using static ArchUnitNET.Fluent.ArchRuleDefinition;

namespace ErpCore.ArchitectureTests;

/// <summary>Rule 3: modules talk through contracts, so no module code reaches into another module's implementation.</summary>
public sealed class ImplementationLeakTests
{
    [Fact]
    public void Contracts_assemblies_reference_only_the_shared_kernel()
    {
        var violations = Solution.Modules
            .SelectMany(module => Solution.ErpCoreReferences(module.Contracts)
                .Where(name => name != "ErpCore.SharedKernel")
                .Select(name => $"{module.Name}.Contracts references {name}"))
            .ToList();

        Assert.Empty(violations);
    }

    [Fact]
    public void No_module_depends_on_another_modules_infrastructure_namespace()
    {
        foreach (var module in Solution.Modules)
        {
            var otherInfrastructure = Types().That()
                .ResideInNamespaceMatching($@"^ErpCore\.Modules\.(?!{module.Name}\.)\w+\.Infrastructure");

            Types().That().ResideInAssembly(module.Implementation, module.Contracts)
                .Should().NotDependOnAny(otherInfrastructure)
                .Check(Solution.Architecture);
        }
    }
}
